using System;
using System.Linq;
using IndustrialHeim.Bifrost;

static void Check(bool success, string name)
{
    if (!success) throw new Exception(name);
    Console.WriteLine("PASS " + name);
}

static Sender Ore(string id, int n) => new Sender(id, new Stack(0, id, n, 100));
static Shipment Pick(Sender[] sources, bool full = false, string last = null) =>
    Dispatch.Select(sources, last, Array.Empty<Stack>(), 1, 10, full);

var partial = new[] { Ore("a", 2), Ore("b", 8), Ore("c", 6) };
Check(Pick(partial).Source == "b", "largest partial first");
Check(Pick(partial, true) == null, "never combine senders");
var all = new[] { Ore("c", 80), Ore("a", 10), Ore("b", 30) };
string cursor = null;
string history = "";
for (int i = 0; i < 6; i++)
{
    cursor = Pick(all, true, cursor).Source;
    history += cursor;
}
Check(history == "abcabc", "rotate ties after capping");
Check(Pick(all, true, "bb").Source == "c", "missing previous sender");
var room = new[] { new Stack(0, "a", 97, 100), new Stack(1, "b", 92, 100) };
Check(Dispatch.Select(all, null, room, 0, 10, false).Source == "b", "actual fit");
Check(Dispatch.Select(all, null, room, 0, 10, true) == null, "no full load fits");
var split = new Sender("x", new Stack(0, "a", 2, 100), new Stack(1, "c", 4, 100),
    new Stack(2, "c", 5, 100), new Stack(3, "d", 8, 100));
var load = Dispatch.Select(new[] { split }, null, room, 1, 11, true);
Check(load.Count == 11 && load.UnitsBySlot[2] == 5 && !load.UnitsBySlot.ContainsKey(3),
    "combine split stacks and use existing space first");
int stock = 0, trips = 0;
for (int i = 0; i < 240; i++)
{
    stock += 2;
    var plan = Pick(new[] { Ore("farm", stock) }, true);
    if (plan == null) continue;
    stock -= plan.Count;
    trips++;
}
Check(stock == 0 && trips == 48, "slow farm, one hour");
Check(Pick(Array.Empty<Sender>()) == null, "idle network");

// Independent oracle: enumerate possible transfers into two partially filled
// stacks and up to two free slots instead of repeating the greedy algorithm.
int cases = 0;
for (int a = 1; a <= 6; a++)
for (int b = 1; b <= 6; b++)
for (int x = 0; x < 6; x++)
for (int y = 0; y < 6; y++)
for (int slots = 0; slots <= 2; slots++)
{
    int expected = 0;
    for (int i = 0; i <= a; i++)
    for (int j = 0; j <= b; j++)
        if ((i > x ? 1 : 0) + (j > y ? 1 : 0) <= slots && i + j <= 7)
            expected = Math.Max(expected, i + j);
    var stockpile = new[] { new Stack(0, "a", 6 - x, 6), new Stack(1, "b", 6 - y, 6) };
    var source = new Sender("mine", new Stack(0, "a", a, 6), new Stack(1, "b", b, 6));
    var actual = Dispatch.Select(new[] { source }, null, stockpile, slots, 7, false);
    if ((actual?.Count ?? 0) != expected)
        throw new Exception($"Packing failed at {a}, {b}, {x}, {y}, {slots}");
    cases++;
}
Console.WriteLine($"PASS {cases} packing cases");
