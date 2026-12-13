using System.Collections.Concurrent;
using Lab06.Queue;
using SharpLabs.Core;

namespace Lab06.History;

public sealed class DayHistory
{
    private readonly ConcurrentDictionary<(Guid Semester, int Day), DayResults> days = new();

    public void Record(LessonResult result) =>
        GetDay(result.Semester, result.Day).Add(result.Subject, result.Asked);

    public Task<IReadOnlyList<bool>> WaitAsync(Guid semester, int day, TimeSpan timeout, CancellationToken token) =>
        GetDay(semester, day).Ready.Task.WaitAsync(timeout, token);

    private DayResults GetDay(Guid semester, int day) =>
        days.GetOrAdd((semester, day), _ => new DayResults());

    private sealed class DayResults
    {
        private readonly bool?[] answers = new bool?[Subjects.Names.Count];
        public TaskCompletionSource<IReadOnlyList<bool>> Ready { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Add(Subject subject, bool asked)
        {
            lock (answers)
            {
                // Повторная доставка не меняет ответ и не приближает завершение дня.
                if (answers[(int)subject].HasValue)
                    return;

                answers[(int)subject] = asked;
                if (answers.All(value => value.HasValue))
                    Ready.SetResult(Array.AsReadOnly(answers.Select(value => value!.Value).ToArray()));
            }
        }
    }
}
