using System;
using System.Threading;
using System.Collections;
using System.Numerics;
using System.Text.Json;

namespace GrabbySlappy.Tests;

internal static unsafe partial class Program {
    /// <summary>Somebody else's game of pool: looked on at from close by, it's all there to see; from further off, where the balls end up.</summary>
    private static void PoolLooked() {
        var pool = games.Pool; var item = Up("rp_pooltable", Stood + new Vector3(0, 0, 3)); Frames(5); string key = item.Key; var live = pool.poolLives[key];
        float Off() => (float)Open.Kind("PoolTables").PoolOff(item.P, stands);
        void Away(float metres) { stands = Stood; while(Off() < metres) stands -= new Vector3(0, 0, .05f); Frames(3); }
        // (two who aren't you)
        var g = live.Game.Join("AAAA").Join("BBBB"); pool.PoolPut(live, g); Frames(3);
        void Hits(int way) { var now = live.Game; pool.PoolPut(live, now.Played(((Open)Open.Of(Activator.CreateInstance(Headless.Dll.GetType("SlappyProps.PoolShot") ?? Headless.Dll.GetType("GrabbySlappy.PoolShot", true)!, Headless.Any, null, new object[] { way, 5000, 0, 0 }, null)!)).It!, -400, 0)); }
        Vector3 On(int ball) => ((Vector3[])((Open)live.On).It!)[ball];
        bool Rolls() => live.Run is not null || live.Work is not null;

        Away(3.8f); Check(((string)pool.poolMine).Length == 0, "you're in it yourself"); var lay = On(1); int shots = live.Game.Shots; Hits(0);
        Check(Till(2, () => live.Run is not null), "close by: the shot isn't worked out"); var steps = 0; var far = 0f; var last = On(0);
        Check(Till(30, () => { var at = On(0); if(at.Z > 0 && last.Z > 0) { far = MathF.Max(far, Vector3.Distance(at, last)); if(at != last) steps++; } last = at; return !Rolls(); }), "close by: it never ends");
        Check(steps > 20 && far < .25f, "close by: the white one isn't seen to roll", $"{steps} steps, the longest {far}"); Check((int)live.Game.Shots == shots + 1 && live.Game.Shot is null, "close by: not as after the shot", live.Game.Shots); Check(On(1) != lay, "close by: the break moved nothing");

        // (further off: nothing's worked out; come up to it while it rolls: from there on)
        Away(4.6f); Hits(0); Frames(10); Check(!Rolls(), "far off: worked out all the same"); Till(.8, () => false); Away(3f);
        Check(Till(2, () => live.Run is not null) && (int)live.Knock > 0, "come up to it: not seen from there on", live.Knock); Check(Till(30, () => !Rolls()) && (int)live.Game.Shots == shots + 2, "come up to it: not as after the shot", live.Game.Shots);
        Frames(30); Check(!Rolls(), "worked out once more");
        PoolQuickly(pool, key); Gone(item); Check(Till(8, () => !AnyLeft()), "put away, and something's still on"); stands = Stood; Frames(3);
    }

    /// <summary>How they aim: by whatever came last, and by the state where nothing quick comes.</summary>
    private static void PoolQuickly(dynamic pool, string key) {
        void State(float pull) => Heard(JsonDocument.Parse(FormattableString.Invariant($"{{\"pa\":[\"{key}\",0,1,1,0.5,0.1,0,{pull},0,0]}}")).RootElement);
        float Pull() => (float)pool.Bodies.poolActs[pal].Pull; void Quick(string says) => pool.Near.Hears("TESTAPAL22", says);
        State(.2f); Frames(2); Check(MathF.Abs(Pull() - .2f) < 1e-4f, "the state: not heard", Pull());
        Quick($"pa|{key}|0,1,1,0.5,0.1,0,0.8,0,0"); Frames(2); Check(MathF.Abs(Pull() - .8f) < 1e-4f, "a quick one: not heard", Pull());
        State(.3f); Frames(2); Check(MathF.Abs(Pull() - .8f) < 1e-4f, "a slower state goes before it", Pull()); Till(.8, () => false); Check(MathF.Abs(Pull() - .3f) < 1e-4f, "...and it's kept for ever", Pull());
        foreach(var bad in new[] { "pa|", "pa||", $"pa|{key}|", $"pa|{key}|1,2,3", $"pa|{key}|0,1,1,NaN,0,0,0.9,0,0", $"pa|{key}|0,1,1,x,0,0,0.9,0,0", "pa|another|0,1,1,0.5,0.1,0,0.9,0,0", key + "|b" }) { Quick(bad); Frames(2); Check(MathF.Abs(Pull() - .3f) < 1e-4f, "not what one says, and taken", bad); }
        games.Races.RaceQuick("TESTAPAL22", $"pa|{key}|0,1,1,0.5,0.1,0,0.8,0,0");   // (an older one takes it for a race's)
        // (yours: only to whoever's close, only while it moves; not once it's hit)
        var link = h.Get("serverLink")!; var client = Headless.New("SyncClient"); Headless.Set(client, "Quicker", true); Headless.Set(client, "outbox", new System.Collections.Concurrent.ConcurrentQueue<string>()); Headless.Set(client, "wake", new SemaphoreSlim(0)); Headless.Set(link, "sync", client);
        var sent = (System.Collections.Concurrent.ConcurrentQueue<string>)Headless.Field(client.GetType(), "outbox")!.GetValue(client)!; int Told() { var n = 0; while(sent.TryDequeue(out var one)) if(one.Contains("pa|" + key)) { n++; Check(one.Contains("\"to\":[\"TESTAPAL22\"]") && JsonDocument.Parse(one).RootElement.GetProperty("d").GetString()!.StartsWith("pa|"), "sent wrong", one); } return n; }
        dynamic act = Open.Of(Headless.New("PoolBodies+PoolAct", ("Key", key), ("StruckFor", -1f))); void Step(float pull) { act.Pull = pull; pool.Near.Step(((Open)pool.PoolItem(key)).It!, ((Open)act).It!); }
        Till(.2, () => false); Step(.1f); Check(Told() == 1, "aimed, and not told"); Step(.2f); Check(Told() == 0, "too often"); Till(.2, () => false); Step(.2f); Check(Told() == 1, "the last of it's never told"); Till(.2, () => false); Step(.2f); Check(Told() == 0, "told, and nothing's moved");
        act.StruckFor = 0f; Till(.2, () => false); Step(.4f); Check(Told() == 0, "told after it's hit"); act.StruckFor = -1f; Headless.Set(client, "Quicker", false); Till(.2, () => false); Step(.5f); Check(Told() == 0, "told by a server that doesn't pass it on");
        Headless.Set(link, "sync", null); Heard(JsonDocument.Parse("{}").RootElement); Frames(3); Check((int)pool.Bodies.poolActs.Count == 0, "still at it with a cue", pool.Bodies.poolActs.Count);
    }
}
