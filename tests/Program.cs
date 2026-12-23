using Imnita.CastingPlaybackReporting;
using System.Text.Json;

static void Check(bool condition, string test)
{
    if (!condition) throw new Exception(test);
    Console.WriteLine("PASS " + test);
}

var clock = new TestClock();
using var c = new Capture(clock);
string Status() => JsonSerializer.Serialize(c.Command("status", "", 1));
Check(c.Active == 0, "off by default");
Check(c.Command("start", "sensitive free text", 1) == null, "reject free text");
Check(c.Command("start", "cast", 16) == null, "limit duration");
c.Command("start", "cast", 1);
var first = c.Active;
Check(c.Command("start", "native", 1) == null, "no concurrent capture");
void Record(long id) => c.Record(id, (ms, hash) => new(ms, "hls", User: hash("user", "private-value")));
Record(first);
Record(first);
c.Command("stop", "", 1);
var json = Status();
var events = JsonDocument.Parse(json).RootElement.GetProperty("Events");
var pseudonym = events[0].GetProperty("User").GetString()!;
Check(!json.Contains("private-value") && pseudonym == events[1].GetProperty("User").GetString(), "pseudonymous correlation");
c.Command("start", "native", 1);
Record(first);
Check(Status().Contains("\"Count\":0"), "late callbacks stay isolated");
for (int i = 0; i < 2050; i++) Record(c.Active);
clock.Now = 61000;
json = Status();
Check(c.Active == 0 && json.Contains("\"Dropped\":2") && !json.Contains(pseudonym), "bounded capture, auto-stop and key rotation");
clock.Now = 661000;
Check(Status().Contains("\"Count\":0"), "purge expired events");

var ledger = new CastLedger(clock);
var sender = new Sender(Guid.NewGuid(), "phone", "session", Guid.NewGuid());
var play = Guid.NewGuid();
void Deliver(Guid id, int seq) => ledger.Delivered(id, sender.User, sender.Item, sender.Device, "source", seq);
ledger.Negotiate(play, sender, ["source"]);
Deliver(play, 0);
Deliver(play, 0);
Check(!ledger.Retry(sender), "no instant retry");
clock.Now += 10000;
Check(ledger.Snapshot().Length == 0 && !ledger.Retry(sender with { Device = "other" }), "no label for stalled stream or cross-device retry");
Check(ledger.Retry(sender) && !ledger.Retry(sender), "one retry per stalled negotiation");
ledger.Delivered(play, Guid.NewGuid(), sender.Item, sender.Device, "source", 1);
ledger.Delivered(play, sender.User, sender.Item, sender.Device, "other", 2);
Deliver(Guid.NewGuid(), 3);
Check(ledger.Snapshot().Length == 0, "ignore wrong user, source or play ID");
Deliver(play, 1);
Deliver(play, 2);
Check(ledger.Snapshot().Single() == sender, "sustained delivery");
var second = Guid.NewGuid();
ledger.Negotiate(second, sender, ["source"]);
Deliver(second, 0);
Deliver(second, 1);
Check(ledger.Snapshot().Length == 0, "suppress concurrent candidates on one sender");
clock.Now += 75000;
Check(ledger.Snapshot().Length == 0, "expire labels");
Deliver(play, 150);
Deliver(play, 151);
clock.Now += 4000;
Deliver(play, 152);
Check(ledger.Snapshot().Length == 0, "wait for native reporting");
clock.Now += 6000;
Check(ledger.Snapshot().Single() == sender, "reacquire after long pause");
clock.Now += 75000;
Check(ledger.Snapshot().Length == 0, "clear after 75 seconds without advancing segments");

bool WouldRetry(int[] initial, int gap, int[] later, int delay)
{
    ledger.Reset();
    ledger.Negotiate(play, sender, ["source"]);
    foreach (var n in initial) Deliver(play, n);
    clock.Now += gap;
    foreach (var n in later) Deliver(play, n);
    clock.Now += delay;
    return ledger.Retry(sender);
}
Check(!WouldRetry([0,1,2,5], 1000, [0], 9000), "seek to zero cannot trigger recovery");
Check(!WouldRetry([0,1], 76000, [0], 9000), "pause cannot reset startup history");
Check(!WouldRetry([0], 119000, [0], 9000), "duplicate segment cannot extend retry window");
Check(!WouldRetry([0], 0, [], 7999) && WouldRetry([0], 0, [], 8000), "lower retry boundary");
Check(WouldRetry([0], 0, [], 120000) && !WouldRetry([0], 0, [], 120001), "upper retry boundary");
Check(!WouldRetry([3,0], 0, [], 9000), "nonzero startup cannot trigger recovery");
ledger.Reset();
ledger.Negotiate(play, sender, ["source"]);
Deliver(play, 0);
clock.Now += 9000;
var wins = 0;
Parallel.For(0, 64, _ => { if (ledger.Retry(sender)) Interlocked.Increment(ref wins); });
Check(wins == 1, "simultaneous retries consume a single hint");

sealed class TestClock : TimeProvider
{
    public long Now;
    public override long TimestampFrequency => 1000;
    public override long GetTimestamp() => Now;
}
