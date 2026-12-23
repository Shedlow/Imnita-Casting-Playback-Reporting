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

sealed class TestClock : TimeProvider
{
    public long Now;
    public override long TimestampFrequency => 1000;
    public override long GetTimestamp() => Now;
}
