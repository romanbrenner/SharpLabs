using Lab06.History;
using Lab06.Queue;
using SharpLabs.Core;

namespace Lab06.Tests;

public class DayHistoryTests
{
    [Test]
    public async Task OnlySixDistinctSubjectsOfTheSameSemesterAndDayCompleteTheDay()
    {
        var history = new DayHistory();
        Guid semester = Guid.NewGuid();
        var waiting = history.WaitAsync(semester, 3, TimeSpan.FromSeconds(5), CancellationToken.None);
        foreach (var subject in Enum.GetValues<Subject>().Reverse().Where(s => s != Subject.Physics))
            history.Record(new LessonResult(semester, 3, subject, false));

        history.Record(new LessonResult(semester, 3, Subject.English, true));
        history.Record(new LessonResult(Guid.NewGuid(), 3, Subject.Physics, true));
        history.Record(new LessonResult(semester, 2, Subject.Physics, true));
        Assert.That(waiting.IsCompleted, Is.False);

        history.Record(new LessonResult(semester, 3, Subject.Physics, true));
        var answers = await waiting;
        Assert.That(answers[(int)Subject.Physics], Is.True);
        Assert.That(answers[(int)Subject.English], Is.False);
        Assert.That(await history.WaitAsync(semester, 3, TimeSpan.Zero, CancellationToken.None), Is.EqualTo(answers));
    }

    [Test]
    public async Task CancelledReaderDoesNotCancelTheOtherReaders()
    {
        var history = new DayHistory();
        Guid semester = Guid.NewGuid();
        using var cancel = new CancellationTokenSource();
        var timeout = TimeSpan.FromSeconds(5);
        var first = history.WaitAsync(semester, 1, timeout, cancel.Token);
        var second = history.WaitAsync(semester, 1, timeout, CancellationToken.None);
        cancel.Cancel();
        Assert.CatchAsync<OperationCanceledException>(() => first);
        foreach (var subject in Enum.GetValues<Subject>())
            history.Record(new LessonResult(semester, 1, subject, false));
        Assert.That(await second, Is.All.False);
    }
}
