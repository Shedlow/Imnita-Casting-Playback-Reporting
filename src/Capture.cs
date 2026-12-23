using System.Security.Cryptography;
using System.Text;

namespace Imnita.CastingPlaybackReporting;

public sealed record Sample(long Ms, string Action, string? Request = null, int? Status = null,
    string? User = null, string? Item = null, string? Device = null, string? Play = null,
    string? Source = null, int? Segment = null, string? Range = null, string? Hint = null);

public sealed class Capture(TimeProvider clock) : IDisposable
{
    private readonly object gate = new();
    private readonly List<Sample> events = [];
    private byte[]? key;
    private long started;
    private long generation;
    private int duration;
    private string name = "";
    private int dropped, step;
    private ITimer? timer;
    private long Elapsed => (long)clock.GetElapsedTime(started).TotalMilliseconds;
    internal long Active => Volatile.Read(ref key) == null ? 0 : Interlocked.Read(ref generation);

    private void Stop()
    {
        if (key != null) CryptographicOperations.ZeroMemory(key);
        key = null;
    }

    private void Clear()
    {
        Stop();
        events.Clear();
        dropped = step = 0;
        name = "";
        timer?.Dispose();
        timer = null;
    }

    private void Expire()
    {
        if (Elapsed >= duration + 600000) Clear();
        else if (Elapsed >= duration) Stop();
    }

    public object? Command(string op, string label, int minutes)
    {
        lock (gate)
        {
            Expire();
            switch (op)
            {
                case "start" when key == null && minutes is >= 1 and <= 15 &&
                    label is "cast" or "native" or "download" or "concurrent":
                    Clear();
                    generation++;
                    started = clock.GetTimestamp();
                    duration = minutes * 60000;
                    name = label;
                    key = RandomNumberGenerator.GetBytes(32);
                    timer = clock.CreateTimer(_ => { lock (gate) Expire(); }, null,
                        TimeSpan.FromMinutes(minutes), TimeSpan.FromMinutes(1));
                    break;
                case "mark" when key != null && label is "play" or "pause" or "seek" or "lock" or "close" or "next" or "stop" or "resume":
                    Add(new(Elapsed, label)); step++;
                    break;
                case "stop": Stop(); break;
                case "clear": Clear(); break;
                case "status": break;
                default: return null;
            }
            return new { Name = name, Step = step, Active = key != null, Count = events.Count, Dropped = dropped,
                Events = key == null ? events.ToArray() : null };
        }
    }

    private void Add(Sample sample)
    {
        if (events.Count < 2048) events.Add(sample);
        else dropped++;
    }

    internal void Record(long id, Func<long, Func<string, string, string?>, Sample> create)
    {
        lock (gate)
        {
            Expire();
            if (key == null || generation != id) return;
            string? Hash(string kind, string value) => value.Length is 0 or > 512 ? null :
                Convert.ToHexString(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(kind + ":" + value)), 0, 12);
            Add(create(Elapsed, Hash));
        }
    }

    public void Dispose() { lock (gate) Clear(); }
}
