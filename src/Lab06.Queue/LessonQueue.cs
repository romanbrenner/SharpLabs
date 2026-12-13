using System.Text.Json;
using NATS.Client.Core;
using NATS.Client.JetStream;
using NATS.Client.JetStream.Models;
using SharpLabs.Core;

namespace Lab06.Queue;

public sealed record LessonResult(Guid Semester, int Day, Subject Subject, bool Asked);

public interface ILessonQueue
{
    Task PublishAsync(LessonResult result, CancellationToken token);
    Task ConsumeAsync(Action<LessonResult> record, CancellationToken token);
}

public sealed class LessonQueue : ILessonQueue, IAsyncDisposable
{
    // В сообщении обязательны все поля, включая Asked со значением false.
    private static readonly JsonSerializerOptions Json = new() { RespectRequiredConstructorParameters = true };
    private readonly NatsConnection connection;
    private readonly NatsJSContext jetStream;
    private readonly string stream;
    private readonly string topic;
    private readonly Lazy<Task> ready;

    public LessonQueue(string url, string stream = "SHARPLABS_LESSONS")
    {
        this.stream = stream;
        topic = $"{stream}.results";
        connection = new NatsConnection(NatsOpts.Default with { Url = url });
        jetStream = new NatsJSContext(connection);
        ready = new Lazy<Task>(async () =>
        {
            await jetStream.CreateOrUpdateStreamAsync(new StreamConfig(stream, [topic])
            {
                Retention = StreamConfigRetention.Workqueue,
                Storage = StreamConfigStorage.Memory
            });
        });
    }

    public async Task PublishAsync(LessonResult result, CancellationToken token)
    {
        await ready.Value.WaitAsync(token);
        var options = new NatsJSPubOpts { MsgId = $"{result.Semester:N}-{result.Day}-{result.Subject}" };
        var ack = await jetStream.PublishAsync(topic, JsonSerializer.SerializeToUtf8Bytes(result, Json),
            opts: options, cancellationToken: token);
        if (!ack.Duplicate)
            ack.EnsureSuccess();
    }

    public async Task ConsumeAsync(Action<LessonResult> record, CancellationToken token)
    {
        await ready.Value.WaitAsync(token);
        var consumer = await jetStream.CreateOrUpdateConsumerAsync(stream, new ConsumerConfig("history")
        {
            AckPolicy = ConsumerConfigAckPolicy.Explicit
        }, token);
        await foreach (var message in consumer.ConsumeAsync<byte[]>(cancellationToken: token))
        {
            LessonResult? result;
            try
            {
                result = JsonSerializer.Deserialize<LessonResult>(message.Data!, Json);
            }
            catch (JsonException)
            {
                await message.AckTerminateAsync(cancellationToken: token);
                continue;
            }
            if (result == null || result.Semester == Guid.Empty || result.Day < 1 || !Enum.IsDefined(result.Subject))
            {
                await message.AckTerminateAsync(cancellationToken: token);
                continue;
            }

            record(result);
            await message.AckAsync(cancellationToken: token);
        }
    }

    public ValueTask DisposeAsync() => connection.DisposeAsync();
}
