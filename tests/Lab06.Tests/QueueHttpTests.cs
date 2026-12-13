using System.Net;
using System.Net.Http.Json;
using System.Threading.Channels;
using Lab05.Student;
using Lab06.History;
using Lab06.Queue;
using Lab06.Teachers;
using Microsoft.AspNetCore.Builder;
using NATS.Client.Core;
using NATS.Client.JetStream;
using SharpLabs.Core;

namespace Lab06.Tests;

public class QueueHttpTests
{
    private const string Listen = "http://127.0.0.1:0";
    private readonly List<WebApplication> servers = [];
    private HttpClient client = null!;

    [SetUp]
    public void SetUp() => client = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };

    [TearDown]
    public async Task TearDown()
    {
        client.Dispose();
        await StopServers();
    }

    [Test]
    public async Task StudentSendsItsAttendanceDecisionForEverySubject()
    {
        var addresses = new Dictionary<Subject, Uri>();
        var seen = new System.Collections.Concurrent.ConcurrentDictionary<Subject, bool>();
        var queue = new ManualQueue();
        var history = await StartHistory(queue);
        foreach (var subject in Enum.GetValues<Subject>())
        {
            var server = TeacherApi.Build(["--urls", Listen, "--Subject", subject.ToString(), "--HistoryUrl", history],
                queue, new ScriptedRandom([(int)QuestionRule.Copy, 0, 0]));
            server.Use(async (context, next) =>
            {
                seen[subject] = bool.Parse(context.Request.Query["attended"].ToString());
                await next(context);
            });
            addresses[subject] = new Uri(await Start(server));
        }

        var teachers = new HttpTeachers(client, addresses);
        bool[] attendance = [true, false, false, true, true, false];
        Assert.That(teachers.AskToday(attendance), Is.All.False);
        Assert.That(queue.Pending, Is.EqualTo(Subjects.Names.Count));
        foreach (var subject in Enum.GetValues<Subject>())
            Assert.That(seen[subject], Is.EqualTo(attendance[(int)subject]));
    }

    [Test]
    public async Task SkippedLessonReturnsBeforeDeliveryAndRetryKeepsTheSameAnswer()
    {
        var queue = new ManualQueue();
        var history = await StartHistory(queue);
        var teacher = await StartTeacher(history, queue, QuestionRule.Random, 0);
        var semester = Guid.NewGuid();
        var lesson = $"{teacher}/lessons/{semester}/1/Physics?attended=false";
        using var first = await client.PostAsync(lesson, null);
        using var retry = await client.PostAsync(lesson, null);
        Assert.That(await first.Content.ReadFromJsonAsync<bool>(), Is.True);
        Assert.That(await retry.Content.ReadFromJsonAsync<bool>(), Is.True);
        var expected = new LessonResult(semester, 1, Subject.Physics, true);
        Assert.That(await queue.TakeAsync(), Is.EqualTo(expected));
        Assert.That(await queue.TakeAsync(), Is.EqualTo(expected));

        using var status = await client.GetAsync($"{history}/history/{semester}/1/ready");
        Assert.That(status.StatusCode, Is.EqualTo(HttpStatusCode.GatewayTimeout));
        using var directWrite = await client.PutAsJsonAsync($"{history}/history/{semester}/1/Physics", true);
        Assert.That(directWrite.IsSuccessStatusCode, Is.False);
    }

    [TestCase(QuestionRule.Copy, true)]
    [TestCase(QuestionRule.ExclusiveOr, false)]
    public async Task TeacherNeverTreatsIncompleteHistoryAsFalse(QuestionRule rule, bool expected)
    {
        var queue = new ManualQueue();
        var history = await StartHistory(queue);
        var teacher = await StartTeacher(history, queue, rule);
        var semester = Guid.NewGuid();
        Assert.That(await client.GetFromJsonAsync<bool>($"{history}/history/{semester}/1/Calculus/yesterday"), Is.False);

        // Оба входа правила уже пришли, но английский ещё в очереди.
        foreach (var subject in Enum.GetValues<Subject>().Where(s => s != Subject.English))
            await queue.DeliverAsync(new LessonResult(semester, 1, subject, true));
        var lesson = $"{teacher}/lessons/{semester}/2/Physics?attended=true";
        using var early = await client.PostAsync(lesson, null);
        Assert.That(early.StatusCode, Is.EqualTo(HttpStatusCode.GatewayTimeout));
        Assert.That(queue.Pending, Is.Zero);

        await queue.DeliverAsync(new LessonResult(semester, 1, Subject.English, false));
        using var ready = await client.GetAsync($"{history}/history/{semester}/1/ready");
        Assert.That(ready.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        using var retry = await client.PostAsync(lesson, null);
        Assert.That(await retry.Content.ReadFromJsonAsync<bool>(), Is.EqualTo(expected));
        Assert.That(await queue.TakeAsync(), Is.EqualTo(new LessonResult(semester, 2, Subject.Physics, expected)));
    }

    [Test]
    public async Task JetStreamBuffersMessagesBeforeHistoryStarts()
    {
        string? url = Environment.GetEnvironmentVariable("SHARPLABS_NATS_URL");
        if (string.IsNullOrEmpty(url))
            Assert.Ignore("Для проверки JetStream запустите run-lab06.ps1 -Test.");

        string stream = $"TEST_{Guid.NewGuid():N}";
        await using var producer = new LessonQueue(url, stream);
        await using var consumer = new LessonQueue(url, stream);
        var semester = Guid.NewGuid();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        try
        {
            foreach (var subject in Enum.GetValues<Subject>().Reverse())
                await producer.PublishAsync(new LessonResult(semester, 1, subject, subject == Subject.Calculus), deadline.Token);
            await producer.PublishAsync(new LessonResult(semester, 1, Subject.Calculus, true), deadline.Token);

            var history = await StartHistory(consumer, 5);
            using var ready = await client.GetAsync($"{history}/history/{semester}/1/ready");
            Assert.That(ready.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
            var teacher = await StartTeacher(history, producer, QuestionRule.ExclusiveOr);
            using var response = await client.PostAsync($"{teacher}/lessons/{semester}/2/Physics?attended=true", null);
            Assert.That(await response.Content.ReadFromJsonAsync<bool>(), Is.True);
            foreach (var subject in Enum.GetValues<Subject>().Where(s => s != Subject.Physics))
                await producer.PublishAsync(new LessonResult(semester, 2, subject, false), deadline.Token);
            Assert.That(await client.GetFromJsonAsync<bool>($"{history}/history/{semester}/3/Physics/yesterday"), Is.True);
        }
        finally
        {
            await StopServers();
            await using var connection = new NatsConnection(NatsOpts.Default with { Url = url });
            await new NatsJSContext(connection).DeleteStreamAsync(stream);
        }
    }

    private Task<string> StartHistory(ILessonQueue queue, int waitSeconds = 0) =>
        Start(HistoryApi.Build(["--urls", Listen, "--WaitSeconds", waitSeconds.ToString()], queue));

    private Task<string> StartTeacher(string history, ILessonQueue queue, QuestionRule rule, params int[] tosses) =>
        Start(TeacherApi.Build(["--urls", Listen, "--Subject", "Physics", "--HistoryUrl", history],
            queue, new ScriptedRandom([(int)rule, 0, 0, .. tosses])));

    private async Task<string> Start(WebApplication server)
    {
        servers.Add(server);
        await server.StartAsync();
        return server.Urls.Single();
    }

    private async Task StopServers()
    {
        foreach (var app in servers)
        {
            await app.StopAsync();
            await app.DisposeAsync();
        }
        servers.Clear();
    }

    private sealed class ScriptedRandom(int[] values) : Random(0)
    {
        private int index;
        public override int Next(int maxValue) => values[index++];
    }

    // Тест сам определяет момент доставки, без задержек по таймеру.
    private sealed class ManualQueue : ILessonQueue
    {
        private readonly Channel<LessonResult> published = Channel.CreateUnbounded<LessonResult>();
        private readonly TaskCompletionSource<Action<LessonResult>> handler =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Pending => published.Reader.Count;
        public Task PublishAsync(LessonResult result, CancellationToken token) =>
            published.Writer.WriteAsync(result, token).AsTask();
        public Task<LessonResult> TakeAsync() => published.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(2));
        public async Task DeliverAsync(LessonResult result) => (await handler.Task.WaitAsync(TimeSpan.FromSeconds(2)))(result);

        public Task ConsumeAsync(Action<LessonResult> record, CancellationToken token)
        {
            handler.SetResult(record);
            return Task.Delay(Timeout.Infinite, token);
        }
    }
}
