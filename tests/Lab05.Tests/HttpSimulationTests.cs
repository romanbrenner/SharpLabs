using System.Net;
using System.Net.Http.Json;
using Lab05.History;
using Lab05.Student;
using Lab05.Teachers;
using Microsoft.AspNetCore.Builder;
using SharpLabs.Core;

namespace Lab05.Tests;

public class HttpSimulationTests
{
    private const string Listen = "http://127.0.0.1:0";
    private readonly List<WebApplication> servers = [];
    private HttpClient client = null!;

    [SetUp]
    public async Task StartHistory()
    {
        var address = await StartAsync(HistoryApi.Build(["--urls", Listen]));
        client = new HttpClient { BaseAddress = address, Timeout = TimeSpan.FromSeconds(10) };
    }

    [TearDown]
    public async Task StopServers()
    {
        client.Dispose();
        foreach (var server in servers)
        {
            await server.StopAsync();
            await server.DisposeAsync();
        }
        servers.Clear();
    }

    [Test]
    public async Task HistoryDistinguishesTheFirstDayMissingDataAndDifferentSemesters()
    {
        var semester = Guid.NewGuid();
        Assert.That(await Yesterday(semester, 1, Subject.Physics), Is.False);
        using var put = await client.PutAsJsonAsync($"/history/{semester}/1/Physics", true);
        put.EnsureSuccessStatusCode();
        Assert.That(await Yesterday(semester, 2, Subject.Physics), Is.True);

        using var missing = await client.GetAsync($"/history/{Guid.NewGuid()}/2/Physics/yesterday");
        Assert.That(missing.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        using var early = await client.PutAsJsonAsync($"/history/{semester}/2/Physics", false);
        Assert.That(early.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        using var invalid = await client.GetAsync($"/history/{semester}/0/Physics/yesterday");
        Assert.That(invalid.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    [Test]
    public async Task TeacherReturnsOnlyTheRecordedAnswerAndRejectsOtherSubjects()
    {
        var address = await StartTeacher(Subject.Physics, QuestionRule.Random, 0, 1);
        var semester = Guid.NewGuid();
        string path = $"{address}lessons/{semester}/1";
        using var other = await client.PostAsync($"{path}/English", null);
        Assert.That(other.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));

        using var first = await client.PostAsync($"{path}/Physics", null);
        using var retry = await client.PostAsync($"{path}/Physics", null);
        Assert.That(await first.Content.ReadAsStringAsync(), Is.EqualTo("true"));
        Assert.That(await retry.Content.ReadAsStringAsync(), Is.EqualTo("true"));
        Assert.That(await Yesterday(semester, 2, Subject.Physics), Is.True);
    }

    [Test]
    public async Task TeacherSelectsANewRuleForEachSemesterAndRejectsMissingHistory()
    {
        // В первом семестре преподаватель спрашивает случайно, во втором повторяет матанализ.
        var address = await StartTeacher(Subject.Physics, QuestionRule.Random, 0, (int)QuestionRule.Copy, 0, 0);
        Guid firstId = Guid.NewGuid(), secondId = Guid.NewGuid();
        using var first = await client.PostAsync($"{address}lessons/{firstId}/1/Physics", null);
        using var second = await client.PostAsync($"{address}lessons/{secondId}/1/Physics", null);
        Assert.That(await first.Content.ReadFromJsonAsync<bool>(), Is.True);
        Assert.That(await second.Content.ReadFromJsonAsync<bool>(), Is.False);

        using var early = await client.PostAsync($"{address}lessons/{secondId}/2/Physics", null);
        Assert.That(early.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
    }

    [Test]
    public async Task SixTeachersUseOnlyYesterdayAndSkippedLessonsStayHiddenFromStrategy()
    {
        var teachers = await StartAllTeachers();
        var history = new StudentHistoryStore();
        var simulation = new DaySimulation(teachers, history, new Skip(Subject.English), Settings);
        // Линейная алгебра повторяет матанализ, дискретная математика берёт XOR этих предметов.
        bool[][] expected =
        [
            [true,  false, false, false, false, false],
            [true,  true,  true,  true,  true,  false],
            [false, true,  false, true,  true,  false],
            [false, false, true,  false, false, false]
        ];

        for (int day = 1; day <= expected.Length; day++)
        {
            var result = simulation.NextDay(out _, out var asked);
            Assert.That(result.Day, Is.EqualTo(day));
            Assert.That(result.TotalPleasure, Is.EqualTo(2 * day));
            Assert.That(asked, Is.EqualTo(expected[day - 1]));
            Assert.That(history.Snapshot().WasAsked(day, Subject.English), Is.Null);
            foreach (Subject subject in Enum.GetValues<Subject>())
                Assert.That(await Yesterday(teachers.Semester, day + 1, subject), Is.EqualTo(asked[(int)subject]));
        }
    }

    [Test]
    public async Task AskedOnSkippedLessonExpelsStudentAndStopsFurtherRequests()
    {
        var teachers = await StartAllTeachers();
        var simulation = new DaySimulation(teachers, new StudentHistoryStore(), new Skip(Subject.Calculus), Settings);
        var result = simulation.NextDay();
        Assert.That(result.ExpelledSubject, Is.EqualTo(Subject.Calculus));
        Assert.That(result.TotalPleasure, Is.Zero);
        Assert.Throws<InvalidOperationException>(() => simulation.NextDay());
        using var missing = await client.GetAsync($"/history/{teachers.Semester}/3/Calculus/yesterday");
        Assert.That(missing.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
    }

    private static SimulationSettings Settings => new() { DayCount = 100, SkipPleasure = 1, PiePleasure = 1 };

    private Task<bool> Yesterday(Guid semester, int day, Subject subject) =>
        client.GetFromJsonAsync<bool>($"/history/{semester}/{day}/{subject}/yesterday");

    private async Task<HttpTeachers> StartAllTeachers()
    {
        var addresses = new Dictionary<Subject, Uri>
        {
            [Subject.Calculus] = await StartTeacher(Subject.Calculus, QuestionRule.Random, 0, 0, 1, 1),
            [Subject.LinearAlgebra] = await StartTeacher(Subject.LinearAlgebra, QuestionRule.Copy),
            [Subject.DiscreteMath] = await StartTeacher(Subject.DiscreteMath, QuestionRule.ExclusiveOr),
            [Subject.Programming] = await StartTeacher(Subject.Programming, QuestionRule.Copy),
            [Subject.Physics] = await StartTeacher(Subject.Physics, QuestionRule.Copy),
            [Subject.English] = await StartTeacher(Subject.English, QuestionRule.Random, 1, 1, 1, 1)
        };
        return new HttpTeachers(client, addresses);
    }

    private Task<Uri> StartTeacher(Subject subject, QuestionRule rule, params int[] tosses)
    {
        // Первые три числа выбирают правило, A = Calculus и Б = LinearAlgebra.
        var random = new ScriptedRandom([(int)rule, 0, 0, .. tosses]);
        return StartAsync(TeacherApi.Build(["--urls", Listen, "--Subject", subject.ToString(),
            "--HistoryUrl", client.BaseAddress!.ToString()], random));
    }

    private async Task<Uri> StartAsync(WebApplication server)
    {
        servers.Add(server);
        await server.StartAsync();
        return new Uri(server.Urls.Single());
    }

    private sealed class ScriptedRandom(int[] values) : Random(0)
    {
        private int index;
        public override int Next(int maxValue) => values[index++];
    }

    private sealed class Skip(Subject skipped) : ISkipStrategy
    {
        public string Name => "Прогул одного предмета";
        public bool[] DecideDay(int day, IReadOnlyStudentHistory history) =>
            Enum.GetValues<Subject>().Select(subject => subject != skipped).ToArray();
    }
}
