namespace Imnita.CastingPlaybackReporting;

// Only server-issued play IDs from authorized Moonfin negotiations enter this table.
public sealed record Sender(Guid User, string Device, string Session, Guid Item);

public sealed class CastLedger(TimeProvider clock)
{
    private sealed class Entry(Sender sender, string[] sources, long now)
    {
        public readonly Sender Sender = sender;
        public readonly string[] Sources = sources;
        public long Created = now, Last = now, First;
        public int Segment = -1, Advances;
        public string? Selected;
        public bool Retried;
        public long? Startup;
        public bool AdvancedPastZero;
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

    public void Negotiate(Guid play, Sender sender, string[] sources)
    {
        lock (gate)
        {
            var now = Now;
            Prune(now);
            if (play != Guid.Empty && entries.Count < 512 && sources.Length is > 0 and <= 32)
                entries.TryAdd(play, new(sender, sources, now));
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
                e.Advances = 0;
            }
            e.Selected = source;
            if (e.Advances++ == 0) e.First = now;
            e.Segment = segment;
            e.Last = now;
        }
    }

    // Only a second negotiation for the same sender and item can consume this hint.
    public bool Retry(Sender sender)
    {
        lock (gate)
        {
            var now = Now;
            var recent = entries.Values.Where(e => e.Sender == sender && e.Advances > 0 &&
                Age(e.Last, now) <= 120).ToArray();
            if (recent.Length != 1 || recent[0] is not { Startup: long first, AdvancedPastZero: false, Retried: false } stalled ||
                Age(first, now) is < 8 or > 120) return false;
            stalled.Retried = true;
            return true;
        }
    }

    public Sender[] Snapshot()
    {
        lock (gate)
        {
            var now = Now;
            Prune(now);
            return entries.Values.Where(e => e.Advances >= 2 && Age(e.Last, now) < 75)
                .GroupBy(e => (e.Sender.User, e.Sender.Device))
                .Where(g => g.Count() == 1)
                .Select(g => g.Single())
                .Where(e => e.Advances >= 3 && Age(e.First, now) >= 10 && Age(e.First, e.Last) >= 3)
                .Select(e => e.Sender).ToArray();
        }
    }

    public void Reset() { lock (gate) entries.Clear(); }
}
