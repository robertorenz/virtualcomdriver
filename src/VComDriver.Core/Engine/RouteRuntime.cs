using VComDriver.Core.Model;

namespace VComDriver.Core.Engine;

public enum RouteState
{
    Stopped,
    Running,
    Faulted,
}

/// <summary>Base for the live part of a route: opens ports, moves data, reports state.</summary>
public abstract class RouteRuntime : IDisposable
{
    private readonly TrafficHub _hub;
    private readonly object _sync = new();
    private long _bytes;

    protected RouteRuntime(RouteDefinition definition, TrafficHub hub)
    {
        Definition = definition;
        _hub = hub;
    }

    public RouteDefinition Definition { get; }
    public RouteState State { get; private set; }

    /// <summary>Last error or progress note, shown next to the route.</summary>
    public string? StatusDetail { get; private set; }

    public long BytesForwarded => Interlocked.Read(ref _bytes);

    /// <summary>True when the driver does all the work and there is nothing to start or stop.</summary>
    public virtual bool IsPassive => false;

    public event Action<RouteRuntime>? StateChanged;

    public void Start()
    {
        lock (_sync)
        {
            if (State == RouteState.Running)
            {
                return;
            }

            try
            {
                OnStart();
                State = RouteState.Running;
                StatusDetail = null;
            }
            catch (Exception ex)
            {
                SafeStop();
                State = RouteState.Faulted;
                StatusDetail = Describe(ex);
            }
        }
        StateChanged?.Invoke(this);
    }

    public void Stop()
    {
        lock (_sync)
        {
            if (State == RouteState.Stopped)
            {
                return;
            }
            SafeStop();
            State = RouteState.Stopped;
            StatusDetail = null;
        }
        StateChanged?.Invoke(this);
    }

    protected abstract void OnStart();
    protected abstract void OnStop();

    /// <summary>Records a non-fatal problem or note; the route keeps running.</summary>
    protected void SetDetail(string? detail)
    {
        StatusDetail = detail;
        StateChanged?.Invoke(this);
    }

    protected void Publish(string from, string to, byte[] data)
    {
        Interlocked.Add(ref _bytes, data.Length);
        _hub.Publish(new TrafficEvent(DateTime.Now, Definition.Id, Definition.Name, from, to, data));
    }

    private void SafeStop()
    {
        try
        {
            OnStop();
        }
        catch (Exception)
        {
            // Stopping must always succeed; a port that fails to close is already gone.
        }
    }

    private static string Describe(Exception ex) => ex switch
    {
        UnauthorizedAccessException => "A port is already open in another application, or access was denied.",
        FileNotFoundException => "A port does not exist. Check that the device is connected.",
        _ => ex.Message,
    };

    public void Dispose()
    {
        Stop();
        GC.SuppressFinalize(this);
    }
}

/// <summary>A pair linked inside the driver: always on, no engine work.</summary>
public sealed class PassivePairRuntime : RouteRuntime
{
    public PassivePairRuntime(RouteDefinition definition, TrafficHub hub) : base(definition, hub)
    {
    }

    public override bool IsPassive => true;

    protected override void OnStart()
    {
    }

    protected override void OnStop()
    {
    }
}
