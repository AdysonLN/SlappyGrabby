using System;
using System.Numerics;

namespace GrabbySlappy;

// Hugging your target (/slappy hug, the Hug tile): from wherever you stand, both your hands go round them - onto their
// back from in front or the side, round their waist from behind. It's two hands resting on their skin (as clicking
// does), so the arms wrap round them, you lean / crouch in to reach and pairs see it through sync as any touch.
// One-sided: they hug you back with their own /slappy hug. Again (or another target): let go.
public sealed partial class Plugin {
    private const float HugWithin = 1.1f;   // (metres between the two of you, at size 1)
    internal nint hugOn;                    // (who's hugged - 0: nobody)
    private nint hugPending;                // (their skin still being read: the hands go once it is)
    private DateTime hugPendingUntil;
    private readonly HandHold?[] hugHands = new HandHold?[2];

    /// <summary>(Sent) who you hug: their character's hash - for their stats. ("hgi": "hg" is the holes' gapes too - sent
    /// after this whenever DPS is on, it was the one read)</summary>
    private string HugState() => hugOn != 0 && IdentOf(hugOn) is { Length: > 0 } ident ? $",\"hgi\":\"{ident}\"" : string.Empty;

    /// <summary>(A pair's state:) a hug on you, newly: counted.</summary>
    private void ReceiveHug(RemotePlayer remote, System.Text.Json.JsonElement d) {
        // (an older version sends it as "hg" - a string there, the gapes are an array)
        var onMe = (d.TryGetProperty("hgi", out var hg) || d.TryGetProperty("hg", out hg)) && hg.ValueKind == System.Text.Json.JsonValueKind.String && hg.GetString() == MyIdent();
        // (only from right by you - and not over and over. Their first state: not found here yet - on already, not a new one)
        var now = DateTime.UtcNow;
        if(onMe && !remote.HuggingMe && (now - remote.HugCountedAt).TotalSeconds > 5 && remote.Owner != 0 && ObjectAlive(remote.Owner) && SelfActor() is { } me &&
           Root(me.Address, out var meAt, out _, out _) && Root(remote.Owner, out var theyAt, out _, out _) && Vector3.Distance(meAt, theyAt) < 3) {
            remote.HugCountedAt = now;
            Count(ref config.StatHugsTaken);
        }
        remote.HuggingMe = onMe;
    }

    internal void HugCommand() {
        if(hugOn != 0 || hugPending != 0) { HugRelease(); return; }
        if(Objects.LocalPlayer is not { } self) return;
        if(!config.Enabled) { Say("[Slappy & Grabby] the plugin's turned off."); return; }
        if(InPvPMatch || Conditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.InCombat]) return;
        if(Targets.Target is not { } target || target.Address == self.Address) { Say("[Slappy & Grabby] target someone right by you to hug them."); return; }
        if(!Allowed(target) || HiddenForClone(target.Address)) { Say("[Slappy & Grabby] you can't hug them."); return; }
        if(!HugNear(self.Address, target.Address)) { Say("[Slappy & Grabby] get right by them to hug them."); return; }
        RequestSkin(target.Address);
        hugPending = target.Address;
        hugPendingUntil = DateTime.UtcNow.AddSeconds(4);
    }

    private bool HugWaitsFor(nint actor) => actor != 0 && actor == hugPending;

    private bool HugNear(nint self, nint target) {
        if(!Root(self, out var a, out _, out var sa) || !Root(target, out var b, out _, out var sb)) return false;
        var flat = new Vector2(a.X - b.X, a.Z - b.Z).Length();
        return flat <= HugWithin * MathF.Max(1f, (sa.Y + sb.Y) / 2) && MathF.Abs(a.Y - b.Y) < 1.5f;
    }

    /// <summary>Lets go of the hug (both hands).</summary>
    private void HugRelease() {
        for(var s = 0; s < 2; s++) {
            if(hugHands[s] is { } h && hands[s] == h) h.LetGo(HandRelease.HandsParted);
            hugHands[s] = null;
        }
        hugOn = 0;
        hugPending = 0;
    }

    /// <summary>Every frame: the hands go once their skin's read; over if they let go, went or you walked off.</summary>
    private void UpdateHug() {
        if(hugPending != 0) {
            if(!ObjectAlive(hugPending) || DateTime.UtcNow > hugPendingUntil) {
                if(DateTime.UtcNow > hugPendingUntil) Say("[Slappy & Grabby] couldn't hug them (their body couldn't be read).");
                hugPending = 0;
                return;
            }
            if(Skin(hugPending) is { } cloud) {
                var who = hugPending;
                hugPending = 0;
                if(!HugStart(who, cloud)) Say("[Slappy & Grabby] couldn't find where to put your arms round them.");
            }
            return;
        }
        if(hugOn == 0) return;
        var held = false;
        for(var s = 0; s < 2; s++) if(hugHands[s] is { Releasing: false } h && hands[s] == h) held = true;
        if(!held || !ObjectAlive(hugOn) || !config.Enabled || Objects.LocalPlayer is not { } self || !HugNear(self.Address, hugOn)) HugRelease();
    }

    /// <summary>Both hands onto them: the skin on their far side from you, either side of their middle.</summary>
    private bool HugStart(nint who, SkinCloud cloud) {
        if(SelfActor() is not { } self) return false;
        if(!Root(who, out var theirAt, out var theirTurn, out var theirScale) || !Root(self.Address, out var myAt, out var myTurn, out var myScale)) return false;
        var inverse = Quaternion.Inverse(theirTurn);
        var size = MathF.Max(theirScale.Y, 0.01f);
        // you, in their body's own frame (X their left, Y up, Z ahead)
        var toMe = Vector3.Transform(myAt - theirAt, inverse) / size;
        var toMeFlat = new Vector2(toMe.X, toMe.Z);
        if(toMeFlat.LengthSquared() < 1e-4f) toMeFlat = new Vector2(0, 1);
        toMeFlat = Vector2.Normalize(toMeFlat);
        var far = -toMeFlat;   // (where the hands go: round the far side of them)
        var myLeft = Vector3.Transform(Vector3.Transform(Vector3.UnitX, myTurn), inverse);
        var leftFlat = new Vector2(myLeft.X, myLeft.Z);
        leftFlat = leftFlat.LengthSquared() > 1e-6f ? Vector2.Normalize(leftFlat) : new Vector2(1, 0);
        // how high: behind them - round the waist; else round the upper back, or the waist when they're much taller
        var body = BodyFor(who);
        var behind = toMeFlat.Y < -0.35f;
        var theirNeck = ModelPoint(who, body, "j_kubi", out var neck) ? theirAt.Y + neck.Y * theirScale.Y : theirAt.Y + 1.5f * theirScale.Y;
        var myNeck = ModelPoint(self.Address, BodyFor(self.Address), "j_kubi", out var mine) ? myAt.Y + mine.Y * myScale.Y : myAt.Y + 1.5f * myScale.Y;
        var tall = theirNeck - theirAt.Y;
        var waist = behind || theirNeck > myNeck + 0.15f * MathF.Max(tall, 0.5f);
        float Height(string bone, float fallback) => cloud.Rest.TryGetValue(bone, out var b) ? b.At.Y : fallback;
        var h = waist ? Height("j_sebo_a", 1.0f) + 0.02f : Height("j_sebo_c", 1.3f) - 0.04f;
        // their torso's skin round that height, facing away from you (loosened step by step if none fits)
        var picked = new int[] { -1, -1 };
        var torso = 0;
        foreach(var v in cloud.Vertices) if(v.Kind is ZoneKind.Body or ZoneKind.Belly) torso++;
        for(var pass = 0; pass < 3 && (picked[0] < 0 || picked[1] < 0); pass++) {
            bool Fits(SkinVertex v) => pass < 2 ? v.Kind is ZoneKind.Body or ZoneKind.Belly : v.Kind is ZoneKind.Body or ZoneKind.Belly or ZoneKind.Skin;
            var facingMost = pass == 0 ? 0.3f : -0.2f;
            for(var band = 0.04f; band <= 0.2f && (picked[0] < 0 || picked[1] < 0); band += 0.04f) {
                var widest = 0f;
                foreach(var v in cloud.Vertices) {
                    if(!Fits(v) || MathF.Abs(v.Rest.Y - h) > band) continue;
                    widest = MathF.Max(widest, MathF.Abs(Vector2.Dot(new Vector2(v.Rest.X, v.Rest.Z), leftFlat)));
                }
                if(widest <= 0.01f) continue;
                var aside = widest * 0.45f;
                for(var s = 0; s < 2; s++) {
                    var way = s == 0 ? leftFlat : -leftFlat;
                    var best = float.MinValue;
                    picked[s] = -1;
                    foreach(var v in cloud.Vertices) {
                        if(!Fits(v) || MathF.Abs(v.Rest.Y - h) > band) continue;
                        var normal = new Vector2(v.RestNormal.X, v.RestNormal.Z);
                        if(pass == 0 && (normal.LengthSquared() < 1e-4f || Vector2.Dot(Vector2.Normalize(normal), far) < facingMost)) continue;
                        var flat = new Vector2(v.Rest.X, v.Rest.Z);
                        var side = Vector2.Dot(flat, way);
                        if(side < 0.005f) continue;
                        var score = Vector2.Dot(flat, far) - 2f * MathF.Abs(side - aside) - MathF.Abs(v.Rest.Y - h);
                        if(score > best) { best = score; picked[s] = v.Index; }
                    }
                }
            }
        }
        if(LoggingOn) Log.Trace("hug", $"{Who(who)}: {cloud.Vertices.Count} skin points, {torso} torso; height {h:0.00}, far ({far.X:0.00},{far.Y:0.00}), my left ({leftFlat.X:0.00},{leftFlat.Y:0.00}); picked {picked[0]} / {picked[1]}");
        if(picked[0] < 0 || picked[1] < 0) return false;
        var up = Vector3.Normalize(Vector3.Transform(Vector3.UnitY, theirTurn));
        for(var s = 0; s < 2; s++) {
            if(hands[s] is { } before && !before.Releasing) before.LetGo(HandRelease.Replaced);
            var v = cloud.Vertices[picked[s]];
            var at = theirAt + Vector3.Transform(v.Rest * theirScale, theirTurn);
            var outward = v.RestNormal.LengthSquared() > 1e-6f ? Vector3.Normalize(Vector3.Transform(v.RestNormal, theirTurn)) : Vector3.Normalize(at - myAt);
            var hold = new HandHold {
                Side = s, Actor = who, Zone = ZoneDef.SkinZone,
                Part = { SurfaceWorld = at, OutwardWorld = outward, HasTarget = true, UpWorld = up, Size = theirScale.Y },
                Weight = 0, Spot = { ClickedVertex = picked[s], ClickedCloud = cloud },
            };
            StartGrip(hold, at);
            hands.Take(s, hold);
            hugHands[s] = hold;
        }
        hugOn = who;
        Count(ref config.StatHugsGiven);
        Log.Event("hug", $"{Who(who)}: {(behind ? "from behind" : "face on")}, {(waist ? "waist" : "upper back")} - skin {picked[0]} / {picked[1]}");
        return true;
    }
}
