namespace VComDriver.Core.Engine;

/// <summary>One chunk of data forwarded by a route, from one port to one or more destinations.</summary>
public sealed record TrafficEvent(
    DateTime Timestamp,
    Guid RouteId,
    string RouteName,
    string From,
    string To,
    byte[] Data);

/// <summary>Fan-out point for traffic events (monitor view, file logger).
/// Handlers are called on engine threads and must be quick.</summary>
public sealed class TrafficHub
{
    public event Action<TrafficEvent>? Published;

    public void Publish(TrafficEvent e) => Published?.Invoke(e);
}
