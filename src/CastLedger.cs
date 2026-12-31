namespace Imnita.CastingPlaybackReporting;

// Only server-issued play IDs from authorized Moonfin negotiations enter this table.
public sealed record Sender(Guid User, string Device, string Session, Guid Item, int Registration = 0);

public sealed class CastLedger(TimeProvider clock)
{
    private sealed class Entry(Sender sender, string[] sources, long now, bool smartRetry)
    {
        public readonly Sender Sender = sender;
        public readonly string[] Sources = sources;
        public long Created = now, Last = now, First;
        public int Segment = -1, Advances;
        public string? Selected;
        public bool Retried;
        public long? Startup;
        public bool AdvancedPastZero;
        public readonly bool SmartRetry = smartRetry;
        public long? LastRecovery;
    }

    private readonly Dictionary<Guid, Entry> entries = new();
    private readonly object gate = new();
    private long Now => clock.GetTimestamp();
    private double Age(long from, long now) => clock.GetElapsedTime(from, now).TotalSeconds;

    private void Prune(long now)
    {
        foreach (var pair in entries.ToArray())
        {
            var e = pair.Value;
            if (Age(e.Last, now) >= 600 || Age(e.Created, now) >= 43200)
                entries.Remove(pair.Key);
        }
    }

    public void Negotiate(Guid play, Sender sender, string[] sources, bool smartRetry = false)
    {
        lock (gate)
        {
            var now = Now;
            Prune(now);
            if (play != Guid.Empty && entries.Count < 512 && sources.Length is > 0 and <= 32)
                entries.TryAdd(play, new(sender, sources, now, smartRetry));
        }
    }

    public void Delivered(Guid play, Guid user, Guid item, string device, string source, int segment)
    {
        lock (gate)
        {
            if (!entries.TryGetValue(play, out var e) || e.Sender.User != user || e.Sender.Item != item ||
                device != e.Sender.Device || !e.Sources.Contains(source, StringComparer.OrdinalIgnoreCase) ||
                (e.Selected != null && source != e.Selected) || segment < 0) return;
            var now = Now;
            if (Age(e.Last, now) >= 600) { entries.Remove(play); return; }
            // Dashboard progress resets after a pause or seek. Startup evidence never resets.
            if (segment != 0) e.AdvancedPastZero = true;
            else e.Startup ??= now;
            if (Age(e.Last, now) >= 75) { e.Advances = 0; e.Segment = -1; }
            if (segment == e.Segment) return;
            if (segment < e.Segment)
            {
                if (e.Segment - segment < 4) return;
                // A late segment or a rewind must not erase an established cast.
                if (e.Advances < 3) e.Advances = 0;
            }
            e.Selected = source;
            if (e.Advances++ == 0) e.First = now;
            e.Segment = segment;
            e.Last = now;
            // A negotiation alone, an abandoned first segment or a burst of
            // prefetches cannot establish or renew a working fallback.
            if (e.SmartRetry && e.Advances >= 3 && Age(e.First, now) >= 3)
                e.LastRecovery = now;
        }
    }

    // Keep a working smart-display recovery briefly across a phone handoff.
    // Reconnecting can change the session ID. The authenticated registration,
    // user, device and movie must still match. Never infer a receiver model.
    public bool Retry(Sender sender, bool smartDisplay = false)
    {
        lock (gate)
        {
            var now = Now;
            Prune(now);
            if (smartDisplay && sender.Registration > 0 && entries.Values.Any(e =>
                e.LastRecovery is long last && Age(last, now) < 120 &&
                e.Sender.Registration == sender.Registration && e.Sender.Device == sender.Device &&
                e.Sender.User == sender.User && e.Sender.Item == sender.Item))
                return true;

            var recent = entries.Values.Where(e => e.Sender == sender && e.Advances > 0 &&
                Age(e.Last, now) <= 120).ToArray();
            if (recent.Length != 1 || recent[0] is not { Startup: long first, AdvancedPastZero: false, Retried: false } stalled ||
                Age(first, now) is < 8 or > 120) return false;
            stalled.Retried = true;
            return true;
        }
    }

    public sealed record Stream(Sender Sender, Guid Play, string Source);

    public Sender[] Snapshot() => Streams().Select(s => s.Sender).ToArray();

    public Stream[] Streams()
    {
        lock (gate)
        {
            var now = Now;
            Prune(now);
            return entries.Where(p => p.Value.Advances >= 2 && Age(p.Value.Last, now) < 75)
                .GroupBy(p => p.Value.Sender.Device, StringComparer.OrdinalIgnoreCase)
                .Select(g => g.OrderByDescending(p => p.Value.First).ToArray())
                // A quick recast can start before the old stream ages out. Only
                // defer to the new stream when the earlier deliveries ended
                // before it started and all identify the same account and video.
                .Where(g => g.Skip(1).All(p => p.Value.Last < g[0].Value.First &&
                    p.Value.Sender.User == g[0].Value.Sender.User &&
                    p.Value.Sender.Device == g[0].Value.Sender.Device &&
                    p.Value.Sender.Item == g[0].Value.Sender.Item &&
                    p.Value.Selected == g[0].Value.Selected))
                .Select(g => g[0])
                .Where(p => p.Value.Advances >= 3 && Age(p.Value.First, now) >= 10 &&
                    Age(p.Value.First, p.Value.Last) >= 3)
                .Select(p => new Stream(p.Value.Sender, p.Key, p.Value.Selected!)).ToArray();
        }
    }

    // Seconds since this cast began delivering video and since its last segment.
    public sealed record Timed(Stream Stream, double Started, double LastSegment);

    public Timed[] TimedStreams()
    {
        // The lock is re-entrant, so the list and its times come from one moment.
        lock (gate)
        {
            var now = Now;
            return Streams().Select(s => new Timed(s, Age(entries[s.Play].First, now), Age(entries[s.Play].Last, now))).ToArray();
        }
    }

    public void Reset() { lock (gate) entries.Clear(); }

    public void NativePlayback(Guid user, string device)
    {
        lock (gate)
        {
            foreach (var e in entries.Values)
            {
                if (e.Sender.User != user || e.Sender.Device != device) continue;
                e.Retried = true;
                e.Advances = 0;
                e.Segment = -1;
            }
        }
    }
}
