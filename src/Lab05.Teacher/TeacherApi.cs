using System.Collections.Concurrent;
using SharpLabs.Core;

namespace Lab05.Teachers;

public static class TeacherApi
{
    public static Task Main(string[] args) => Build(args).RunAsync();

    public static WebApplication Build(string[] args, Random? random = null)
    {
        var builder = WebApplication.CreateBuilder(args);
        builder.Logging.ClearProviders().AddConsole().SetMinimumLevel(LogLevel.Warning);
        if (!Enum.TryParse(builder.Configuration["Subject"], out Subject ownSubject) || !Enum.IsDefined(ownSubject))
            throw new ArgumentException("Укажите предмет преподавателя, например --Subject Calculus.");
        if (!Uri.TryCreate(builder.Configuration["HistoryUrl"], UriKind.Absolute, out Uri? historyUrl)
            || historyUrl.Scheme is not ("http" or "https"))
            throw new ArgumentException("Укажите адрес сервиса истории в --HistoryUrl.");

        builder.Services.AddSingleton(_ => new HttpClient
        {
            BaseAddress = historyUrl,
            Timeout = TimeSpan.FromSeconds(5)
        });
        var app = builder.Build();
        var rules = new ConcurrentDictionary<Guid, Teacher>();
        random ??= Random.Shared;

        app.MapGet("/health", () => Results.Ok(ownSubject.ToString()));
        app.MapPost("/lessons/{semester:guid}/{day:int}/{subject}",
            async (Guid semester, int day, Subject subject, HttpClient history, CancellationToken token) =>
        {
            if (semester == Guid.Empty || day < 1 || subject != ownSubject)
                return Results.BadRequest();

            Teacher teacher = rules.GetOrAdd(semester, _ => Teacher.CreateRandom(random));
            string path = $"/history/{semester}/{day}";
            var yesterday = new bool[Subjects.Names.Count];
            try
            {
                if (teacher.Rule != QuestionRule.Random)
                    yesterday[(int)teacher.SubjectA] = await history.GetFromJsonAsync<bool>(
                        $"{path}/{teacher.SubjectA}/yesterday", token);
                if (teacher.Rule == QuestionRule.ExclusiveOr)
                    yesterday[(int)teacher.SubjectB] = await history.GetFromJsonAsync<bool>(
                        $"{path}/{teacher.SubjectB}/yesterday", token);

                bool asked = teacher.WillAsk(yesterday, random);
                using var response = await history.PutAsJsonAsync($"{path}/{ownSubject}", asked, token);
                response.EnsureSuccessStatusCode();
                return Results.Ok(await response.Content.ReadFromJsonAsync<bool>(token));
            }
            catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.Conflict)
            {
                return Results.Conflict("Предыдущий день ещё не завершён.");
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                return Results.Problem("Сервис истории недоступен.", statusCode: StatusCodes.Status503ServiceUnavailable);
            }
        });

        return app;
    }
}
