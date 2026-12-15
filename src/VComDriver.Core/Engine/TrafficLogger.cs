using System.Text;
using System.Threading.Channels;
using VComDriver.Core.Model;
using VComDriver.Core.Util;

namespace VComDriver.Core.Engine;

/// <summary>Writes traffic of routes with <see cref="RouteDefinition.LogToFile"/> to daily text files.</summary>
public sealed class TrafficLogger : IDisposable
{
    private readonly TrafficHub _hub;
    private readonly Func<Guid, RouteDefinition?> _lookup;
    private readonly Channel<TrafficEvent> _queue = Channel.CreateBounded<TrafficEvent>(
        new BoundedChannelOptions(50_000) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });
    private readonly Task _worker;

    public TrafficLogger(TrafficHub hub, string directory, Func<Guid, RouteDefinition?> lookup)
    {
        _hub = hub;
        _lookup = lookup;
        Directory = directory;
        _hub.Published += OnPublished;
        _worker = Task.Run(WriteLoopAsync);
    }

    public string Directory { get; }

    private void OnPublished(TrafficEvent e)
    {
        if (_lookup(e.RouteId)?.LogToFile == true)
        {
            _queue.Writer.TryWrite(e);
        }
    }

    private async Task WriteLoopAsync()
    {
        var writers = new Dictionary<string, StreamWriter>(StringComparer.OrdinalIgnoreCase);
        try
        {
            while (await _queue.Reader.WaitToReadAsync())
            {
                while (_queue.Reader.TryRead(out var e))
                {
                    try
                    {
                        var path = Path.Combine(Directory, $"{Sanitize(e.RouteName)}_{e.Timestamp:yyyyMMdd}.log");
                        if (!writers.TryGetValue(path, out var writer))
                        {
                            System.IO.Directory.CreateDirectory(Directory);
                            writer = new StreamWriter(path, append: true, Encoding.UTF8);
                            writers[path] = writer;
                        }

                        await writer.WriteLineAsync(
                            $"{e.Timestamp:yyyy-MM-dd HH:mm:ss.fff}  {e.From} -> {e.To}  [{e.Data.Length}]  " +
                            $"{HexFormat.ToHex(e.Data)}  |{HexFormat.ToAscii(e.Data)}|");
                    }
                    catch (IOException)
                    {
                        // Disk full or file locked: drop this line, keep logging.
                    }
                }

                foreach (var writer in writers.Values)
                {
                    await writer.FlushAsync();
                }
            }
        }
        finally
        {
            foreach (var writer in writers.Values)
            {
                await writer.DisposeAsync();
            }
        }
    }

    private static string Sanitize(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        return new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray());
    }

    public void Dispose()
    {
        _hub.Published -= OnPublished;
        _queue.Writer.TryComplete();
        _worker.Wait(TimeSpan.FromSeconds(3));
    }
}
