using Lab06.Queue;
using SharpLabs.Core;

namespace Lab06.History;

public sealed class HistoryConsumer(ILessonQueue queue, DayHistory history) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        queue.ConsumeAsync(history.Record, stoppingToken);
}

public static class HistoryApi
{
    public static Task Main(string[] args) => Build(args).RunAsync();

    public static WebApplication Build(string[] args, ILessonQueue? queue = null)
    {
        var builder = WebApplication.CreateBuilder(args);
        builder.Logging.ClearProviders().AddConsole().SetMinimumLevel(LogLevel.Warning);
        var timeout = TimeSpan.FromSeconds(builder.Configuration.GetValue("WaitSeconds", 10));
        builder.Services.AddSingleton<ILessonQueue>(_ => queue ??
            new LessonQueue(builder.Configuration["NatsUrl"] ?? "nats://127.0.0.1:4222"));
        builder.Services.AddSingleton<DayHistory>();
        builder.Services.AddHostedService<HistoryConsumer>();
        var app = builder.Build();
        var history = app.Services.GetRequiredService<DayHistory>();

        app.MapGet("/health", () => Results.Ok());
        app.MapGet("/history/{semester:guid}/{day:int}/ready", (Guid semester, int day, CancellationToken token) =>
            ReadDay(semester, day, null, token));
        app.MapGet("/history/{semester:guid}/{day:int}/{subject}/yesterday",
            (Guid semester, int day, Subject subject, CancellationToken token) =>
            {
                if (semester == Guid.Empty || day < 1 || !Enum.IsDefined(subject))
                    return Task.FromResult(Results.BadRequest());
                if (day == 1)
                    return Task.FromResult(Results.Ok(false));
                return ReadDay(semester, day - 1, subject, token);
            });
        return app;

        async Task<IResult> ReadDay(Guid semester, int day, Subject? subject, CancellationToken token)
        {
            if (semester == Guid.Empty || day < 1)
                return Results.BadRequest();
            try
            {
                var answers = await history.WaitAsync(semester, day, timeout, token);
                return subject.HasValue ? Results.Ok(answers[(int)subject.Value]) : Results.NoContent();
            }
            catch (TimeoutException)
            {
                return Results.Problem($"За день {day} получены не все результаты.", statusCode: 504);
            }
        }
    }
}
