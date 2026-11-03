using System.Text.Json;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using TeamTrace.Application.Analysis;

namespace TeamTrace.Infrastructure.Messaging.RabbitMq;

// One worker poller owns this broker. Separate confirmed publisher and manual-ack consumer channels.
public sealed class RabbitAnalysisBroker(IOptions<RabbitMqOptions> options) : IAnalysisBroker, IAsyncDisposable
{
    private IConnection? connection;
    private IChannel? publisher;
    private IChannel? consumer;
    private readonly SemaphoreSlim gate = new(1, 1);
    private async Task ConnectAsync(CancellationToken ct)
    {
        if (connection is { IsOpen: true } && publisher is { IsOpen: true } && consumer is { IsOpen: true }) return;
        await CloseAsync();
        var o = options.Value;
        connection = await new ConnectionFactory
        {
            HostName = o.Host,
            Port = o.Port,
            UserName = o.Username,
            Password = o.Password,
            AutomaticRecoveryEnabled = false,
            RequestedConnectionTimeout = TimeSpan.FromSeconds(10)
        }.CreateConnectionAsync(ct);
        publisher = await connection.CreateChannelAsync(new CreateChannelOptions(true, true), ct);
        consumer = await connection.CreateChannelAsync(cancellationToken: ct);
        await publisher.ExchangeDeclareAsync(o.Exchange, ExchangeType.Direct, durable: true, cancellationToken: ct);
        await publisher.ExchangeDeclareAsync(o.DeadLetterExchange, ExchangeType.Fanout, durable: true, cancellationToken: ct);
        await publisher.QueueDeclareAsync(o.DeadLetterQueue, durable: true, exclusive: false, autoDelete: false, cancellationToken: ct);
        await publisher.QueueBindAsync(o.DeadLetterQueue, o.DeadLetterExchange, "", cancellationToken: ct);
        await publisher.QueueDeclareAsync(o.Queue, durable: true, exclusive: false, autoDelete: false,
            arguments: new Dictionary<string, object?> { ["x-dead-letter-exchange"] = o.DeadLetterExchange }, cancellationToken: ct);
        await publisher.QueueBindAsync(o.Queue, o.Exchange, "analysis.requested", cancellationToken: ct);
        await consumer.BasicQosAsync(0, 1, false, ct);
    }
    public async Task PublishAsync(AnalysisEnvelope envelope, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(options.Value.OperationTimeoutSeconds));
        ct = timeout.Token;
        await gate.WaitAsync(ct);
        try
        {
            await ConnectAsync(ct);
            await publisher!.BasicPublishAsync(options.Value.Exchange, "analysis.requested", mandatory: true,
                basicProperties: new BasicProperties { Persistent = true, ContentType = "application/json", MessageId = envelope.MessageId.ToString() },
                body: JsonSerializer.SerializeToUtf8Bytes(envelope, AnalysisContract.Json), cancellationToken: ct);
        }
        finally { gate.Release(); }
    }
    public async Task<BrokerDelivery?> ReceiveAsync(CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(options.Value.OperationTimeoutSeconds));
        ct = timeout.Token;
        await gate.WaitAsync(ct);
        try
        {
            await ConnectAsync(ct);
            var result = await consumer!.BasicGetAsync(options.Value.Queue, false, ct);
            if (result is null) return null;
            if (result.Body.Length > 4096) { await consumer.BasicRejectAsync(result.DeliveryTag, false, ct); return null; }
            return new(result.DeliveryTag, result.Body.ToArray());
        }
        finally { gate.Release(); }
    }
    public async Task SettleAsync(ulong tag, bool quarantine, CancellationToken ct)
    {
        // Never reconnect then ack an old delivery tag: channel closure requeues the delivery.
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(options.Value.OperationTimeoutSeconds));
        ct = timeout.Token;
        await gate.WaitAsync(ct);
        try
        {
            if (consumer is not { IsOpen: true }) throw new IOException("Broker channel closed.");
            if (quarantine) await consumer.BasicRejectAsync(tag, false, ct);
            else await consumer.BasicAckAsync(tag, false, ct);
        }
        finally { gate.Release(); }
    }
    private async Task CloseAsync()
    {
        if (publisher is not null) await publisher.DisposeAsync();
        if (consumer is not null) await consumer.DisposeAsync();
        if (connection is not null) await connection.DisposeAsync();
    }
    public async ValueTask DisposeAsync() { await CloseAsync(); gate.Dispose(); }
}
