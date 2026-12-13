using Microsoft.EntityFrameworkCore;
using Npgsql;
using SharpLabs.Core;

namespace Lab04.Tests;

public class SemesterSessionTests
{
    private static readonly SimulationSettings Settings = new()
    {
        DayCount = 100, SkipPleasure = 1, PiePleasure = 1, Seed = 1
    };

    private DbContextOptions<SimulationDbContext>? options;

    [OneTimeSetUp]
    public async Task CreateDatabase()
    {
        string? connection = Environment.GetEnvironmentVariable("SHARPLABS_TEST_CONNECTION");
        if (string.IsNullOrWhiteSpace(connection))
            Assert.Ignore("Для тестов PostgreSQL задайте SHARPLABS_TEST_CONNECTION.");

        // Даже если передана строка подключения приложения, тесты работают в отдельной БД.
        var builder = new NpgsqlConnectionStringBuilder(connection)
        {
            Database = $"sharplabs_test_{Guid.NewGuid():N}"
        };
        options = new DbContextOptionsBuilder<SimulationDbContext>().UseNpgsql(builder.ConnectionString).Options;
        await using var db = OpenDatabase();
        await db.Database.MigrateAsync();
    }

    [OneTimeTearDown]
    public async Task DropDatabase()
    {
        if (options == null)
            return;

        await using var db = OpenDatabase();
        await db.Database.EnsureDeletedAsync();
    }

    private SimulationDbContext OpenDatabase() => new(options!);

    [TestCase(0)]
    [TestCase(1)]
    [TestCase(37)]
    [TestCase(99)]
    public async Task NewContextRestoresSettingsRulesAndEveryDay(int day)
    {
        var settings = Settings with { SkipPleasure = 2, PiePleasure = 3 };
        Semester saved;
        await using (var db = OpenDatabase())
        {
            var session = await SemesterSession.StartAsync(db, settings);
            for (int i = 0; i < day; i++)
                await session.NextDayAsync();
            saved = session.Semester;
        }

        await using var fresh = OpenDatabase();
        var resumed = await SemesterSession.ResumeAsync(fresh, saved.Id);
        Semester restored = resumed.Semester;
        Assert.That(restored.Id, Is.EqualTo(saved.Id));
        Assert.That(restored.ToSettings(), Is.EqualTo(settings));
        Assert.That(restored.QuestionSeed, Is.EqualTo(saved.QuestionSeed));
        Assert.That(restored.Rules, Has.Count.EqualTo(Subjects.Names.Count));
        Assert.That(restored.Rules.Select(r => (r.Subject, r.Rule, r.SubjectA, r.SubjectB)),
            Is.EquivalentTo(saved.Rules.Select(r => (r.Subject, r.Rule, r.SubjectA, r.SubjectB))));
        Assert.That(restored.Days, Has.Count.EqualTo(day));
        for (int i = 0; i < day; i++)
            AssertSameDay(restored.Days[i], saved.Days[i]);

        Assert.That((await resumed.NextDayAsync()).Day, Is.EqualTo(day + 1));
    }

    [Test]
    public async Task ResumeAfterSkippedLessonsMatchesUninterruptedSemester()
    {
        await using var controlDb = OpenDatabase();
        var control = await SemesterSession.StartAsync(controlDb, Settings);
        int id;
        await using (var db = OpenDatabase())
        {
            var session = await SemesterSession.StartAsync(db, Settings);
            id = session.Semester.Id;
            for (int day = 1; day <= 12; day++)
            {
                await control.NextDayAsync();
                await session.NextDayAsync();
            }
            Assert.That(session.Semester.Days[^1].Attendance, Does.Contain(false));
        }

        await using var fresh = OpenDatabase();
        var resumed = await SemesterSession.ResumeAsync(fresh, id);
        for (int day = 13; day <= Settings.DayCount; day++)
        {
            await control.NextDayAsync();
            await resumed.NextDayAsync();
            AssertSameDay(resumed.Semester.Days[^1], control.Semester.Days[^1]);
        }
        Assert.That(resumed.IsFinished, Is.True);
        Assert.ThrowsAsync<InvalidOperationException>(() => resumed.NextDayAsync());
        await using var check = OpenDatabase();
        Assert.ThrowsAsync<InvalidOperationException>(() => SemesterSession.ResumeAsync(check, id));
    }

    [Test]
    public async Task ExpulsionIsSavedWithZeroPleasureAndCannotBeResumed()
    {
        // При этом seed первый опасный прогул приходится на 17-й день.
        int id;
        await using (var db = OpenDatabase())
        {
            var session = await SemesterSession.StartAsync(db, Settings with { Seed = 63 });
            id = session.Semester.Id;
            for (int day = 1; day <= 16; day++)
                await session.NextDayAsync();
            Assert.That(session.Semester.Days[^1].TotalPleasure, Is.Positive);
        }

        await using (var fresh = OpenDatabase())
        {
            var resumed = await SemesterSession.ResumeAsync(fresh, id);
            DayResult last = await resumed.NextDayAsync();
            Assert.That(last.IsExpelled, Is.True);
            Assert.That(resumed.IsFinished, Is.True);
            Assert.ThrowsAsync<InvalidOperationException>(() => resumed.NextDayAsync());
        }

        await using var check = OpenDatabase();
        var days = check.Days.Where(d => d.SemesterId == id);
        Assert.That(await days.CountAsync(), Is.EqualTo(17));
        var expelled = await days.SingleAsync(d => d.IsExpelled);
        Assert.That(expelled.Day, Is.EqualTo(17));
        Assert.That(expelled.TotalPleasure, Is.Zero);
        Assert.That(expelled.ExpelledSubject, Is.EqualTo(Subject.LinearAlgebra));
        Assert.That(expelled.Attendance[(int)Subject.LinearAlgebra], Is.False);
        Assert.That(expelled.Asked[(int)Subject.LinearAlgebra], Is.True);
        Assert.ThrowsAsync<InvalidOperationException>(() => SemesterSession.ResumeAsync(check, id));
    }

    [Test]
    public async Task ResumeWithoutIdFindsLatestUnfinishedSemester()
    {
        await using var db = OpenDatabase();
        var first = await SemesterSession.StartAsync(db, Settings);
        var second = await SemesterSession.StartAsync(db, Settings);
        var last = await SemesterSession.StartAsync(db, Settings with { DayCount = 1 });
        await last.NextDayAsync();

        await using var fresh = OpenDatabase();
        Assert.That((await SemesterSession.ResumeAsync(fresh)).Semester.Id, Is.EqualTo(second.Semester.Id));
        Assert.That((await SemesterSession.ResumeAsync(fresh, first.Semester.Id)).Semester.Id, Is.EqualTo(first.Semester.Id));
        Assert.ThrowsAsync<InvalidOperationException>(() => SemesterSession.ResumeAsync(fresh, int.MaxValue));
    }

    private static void AssertSameDay(SemesterDay actual, SemesterDay expected)
    {
        Assert.That(actual.ToResult(), Is.EqualTo(expected.ToResult()));
        Assert.That(actual.IsExpelled, Is.EqualTo(expected.IsExpelled));
        Assert.That(actual.Attendance, Is.EqualTo(expected.Attendance), $"Посещения в день {expected.Day}");
        Assert.That(actual.Asked, Is.EqualTo(expected.Asked), $"Опросы в день {expected.Day}");
    }
}
