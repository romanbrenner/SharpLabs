using System.Collections.Concurrent;
using System.Net;
using Lab06.Queue;
using NATS.Client.Core;
using SharpLabs.Core;

namespace Lab06.Teachers;

public static class TeacherApi
{
    public static Task Main(string[] args) => Build(args).RunAsync();

    public static WebApplication Build(string[] args, ILessonQueue? queue = null, Random? random = null)
    {
        var builder = WebApplication.CreateBuilder(args);
        builder.Logging.ClearProviders().AddConsole().SetMinimumLevel(LogLevel.Warning);
        if (!Enum.TryParse(builder.Configuration["Subject"], out Subject ownSubject) || !Enum.IsDefined(ownSubject))
            throw new ArgumentException("Укажите предмет в --Subject.");
        if (!Uri.TryCreate(builder.Configuration["HistoryUrl"], UriKind.Absolute, out Uri? historyUrl)
            || historyUrl.Scheme is not ("http" or "https"))
            throw new ArgumentException("Укажите адрес сервиса истории в --HistoryUrl.");

        builder.Services.AddSingleton(_ => new HttpClient { BaseAddress = historyUrl, Timeout = TimeSpan.FromSeconds(15) });
        builder.Services.AddSingleton<ILessonQueue>(_ => queue ??
            new LessonQueue(builder.Configuration["NatsUrl"] ?? "nats://127.0.0.1:4222"));
        var app = builder.Build();
        var rules = new ConcurrentDictionary<Guid, Teacher>();
        var answers = new ConcurrentDictionary<(Guid Semester, int Day), bool>();
        random ??= Random.Shared;

        app.MapGet("/health", () => Results.Ok(ownSubject.ToString()));
        app.MapPost("/lessons/{semester:guid}/{day:int}/{subject}", async (Guid semester, int day,
            Subject subject, bool attended, HttpClient history, ILessonQueue messages, CancellationToken token) =>
        {
            if (semester == Guid.Empty || day < 1 || subject != ownSubject)
                return Results.BadRequest();

            // Факт посещения не влияет на правило преподавателя.
            Teacher teacher = rules.GetOrAdd(semester, _ => Teacher.CreateRandom(random));
            try
            {
                if (!answers.TryGetValue((semester, day), out bool asked))
                {
                    var yesterday = new bool[Subjects.Names.Count];
                    if (day > 1 && teacher.Rule != QuestionRule.Random)
                        yesterday[(int)teacher.SubjectA] = await Yesterday(teacher.SubjectA);
                    if (day > 1 && teacher.Rule == QuestionRule.ExclusiveOr)
                        yesterday[(int)teacher.SubjectB] = await Yesterday(teacher.SubjectB);

                    // При повторном POST, в том числе после сбоя публикации, ответ остаётся прежним.
                    asked = answers.GetOrAdd((semester, day), _ => teacher.WillAsk(yesterday, random));
                }

                await messages.PublishAsync(new LessonResult(semester, day, subject, asked), token);
                return Results.Ok(asked);
            }
            catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.GatewayTimeout)
            {
                return Results.Problem("Нет полного набора вчерашних результатов.", statusCode: 504);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or NatsException)
            {
                return Results.Problem("Недоступна история или очередь результатов.", statusCode: 503);
            }

            Task<bool> Yesterday(Subject input) =>
                history.GetFromJsonAsync<bool>($"/history/{semester}/{day}/{input}/yesterday", token);
        });

        return app;
    }
}
