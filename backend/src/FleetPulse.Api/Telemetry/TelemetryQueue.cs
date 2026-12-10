using System.Threading.Channels;

namespace FleetPulse.Api.Telemetry;

/// <summary>
/// Bounded in-process buffer between the HTTP ingestion endpoint and the processor.
/// When it is full, ingestion returns 503 so devices back off (backpressure) instead of the API running out of memory.
/// For multi-node deployments, replace with a broker (RabbitMQ / Kafka / Azure Event Hubs).
/// </summary>
public sealed class TelemetryQueue
{
    private readonly Channel<TelemetryPoint> _channel = Channel.CreateBounded<TelemetryPoint>(
        new BoundedChannelOptions(10_000) { FullMode = BoundedChannelFullMode.Wait, SingleReader = true });

    public bool TryEnqueue(TelemetryPoint point) => _channel.Writer.TryWrite(point);

    public ChannelReader<TelemetryPoint> Reader => _channel.Reader;
}
