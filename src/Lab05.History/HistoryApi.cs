using System.Collections.Concurrent;
using Microsoft.AspNetCore.Mvc;
using SharpLabs.Core;

namespace Lab05.History;

public static class HistoryApi
{
    public static Task Main(string[] args) => Build(args).RunAsync();

    public static WebApplication Build(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        builder.Logging.ClearProviders().AddConsole().SetMinimumLevel(LogLevel.Warning);
        var app = builder.Build();
        var results = new ConcurrentDictionary<(Guid Semester, int Day, Subject Subject), bool>();
        const string lesson = "/history/{semester:guid}/{day:int}/{subject}";

        app.MapGet("/health", () => Results.Ok());
        app.MapGet(lesson + "/yesterday", (Guid semester, int day, Subject subject) =>
        {
            if (semester == Guid.Empty || day < 1 || !Enum.IsDefined(subject))
                return Results.BadRequest();
            if (day == 1)
                return Results.Ok(false);

            return results.TryGetValue((semester, day - 1, subject), out bool asked)
                ? Results.Ok(asked)
                : Results.Conflict("Нет результата за предыдущий день.");
        });

        app.MapPut(lesson, (Guid semester, int day, Subject subject, [FromBody] bool asked) =>
        {
            if (semester == Guid.Empty || day < 1 || !Enum.IsDefined(subject))
                return Results.BadRequest();

            // Не начинаем новый день, пока не записаны все пары предыдущего.
            if (day > 1)
            {
                for (int i = 0; i < Subjects.Names.Count; i++)
                    if (!results.ContainsKey((semester, day - 1, (Subject)i)))
                        return Results.Conflict("Предыдущий день ещё не завершён.");
            }

            // Повторная доставка запроса не меняет уже состоявшийся опрос.
            return Results.Ok(results.GetOrAdd((semester, day, subject), asked));
        });

        return app;
    }
}
