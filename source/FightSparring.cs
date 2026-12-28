using System;
using System.Collections.Generic;

namespace GrabbySlappy;

/// <summary>The one of your own you fight: an actor, which takes your hits and does nothing back - beaten, it's out of the fight, lies there a
/// moment and gets up - or (dev) your test copy, which swings back and gets up to fight on. One at a time, on your screen only: nothing of it is
/// sent. No game in here: who's in reach is asked by the fight (Fight.cs), which tells it when its actor's gone, too. Tests: tests/Sparring.</summary>
internal sealed class FightSparring {
    private const double CopyLies = 7;

    private readonly List<(int Kind, double At)> coming = new();   // (your swings on their way to it)
    private double staggerUntil, nextAt, upAt;

    public readonly FightRules.FightSide Side = new();
    public bool HitsBack = true;   // (the copy, if set)

    /// <summary>Who it is - still while it lies there beaten, and after, till it's another or gone. 0: nobody.</summary>
    public nint Who { get; private set; }
    public bool IsCopy { get; private set; }
    public bool Fighting => Side.In;
    public bool Down => Side.Down;
    /// <summary>Fighting, lying there, or on its way up: posed.</summary>
    public bool Busy(double now) => Who != 0 && (Side.In || Side.Down || now - Side.UpAt < FightRules.FightUpTime);

    /// <summary>Into the fight, fresh. (Still lying there from the last one: up off the floor, not snapped up.)</summary>
    public void Start(nint who, bool copy, double now) {
        if(who != Who) { Side.UpAt = Side.HeadAt = -100; Side.BlockWeight = 0; }
        else if(Side.Down) Side.UpAt = now;
        (Who, IsCopy) = (who, copy);
        Side.In = true;
        Side.Hp = FightRules.FightMaxHp;
        Side.Down = Side.Block = Side.Stagger = false;
        Side.AttackAt = Side.FlinchAt = -100;
        Side.AttackCount = 0;
        staggerUntil = 0;
        nextAt = now + 2;
        coming.Clear();
    }

    /// <summary>The fight's over: the copy's up at once. An actor beaten has left it already, and lies there till it gets up by itself.</summary>
    public void Leave(double now) {
        if(Side.In && Side.Down) { Side.Down = false; Side.UpAt = now; }
        Side.In = Side.Block = Side.Stagger = false;
        coming.Clear();
    }

    /// <summary>It isn't there any more: nothing of it is left for whoever is at its address next.</summary>
    public void Gone() {
        (Who, IsCopy) = (0, false);
        Side.In = Side.Down = Side.Block = Side.Stagger = false;
        Side.UpAt = -100;
        coming.Clear();
    }

    /// <summary>A swing of yours on its way, there at <paramref name="at"/>.</summary>
    public void Swing(int kind, double at) { if(Side.In && coming.Count < 16) coming.Add((kind, at)); }

    /// <summary>The next of your swings that's got there by now.</summary>
    public bool Lands(double now, out int kind) {
        for(var i = coming.Count - 1; i >= 0; i--) {
            if(now < coming[i].At) continue;
            kind = coming[i].Kind;
            coming.RemoveAt(i);
            return true;
        }
        kind = -1;
        return false;
    }

    public readonly record struct Hit(int Taken, bool Crit, bool Blocked, bool Staggers, bool Beaten);

    /// <summary>One of them hit it.</summary>
    public Hit Take(int kind, double now, Random random) {
        var move = FightRules.FightMoves[kind];
        var crit = random.NextDouble() < FightRules.FightCritChance;
        var blocked = Side.Block;
        float damage = move.Damage;
        if(crit) damage *= FightRules.FightCritTimes;
        if(blocked) damage *= FightRules.FightBlockTimes;
        var taken = Math.Max(1, (int)MathF.Round(damage));
        Side.Hp = Math.Max(0, Side.Hp - taken);
        Side.FlinchAt = now;
        Side.FlinchSize = blocked ? 0.35f : kind >= 2 ? 1.8f : 1f;
        if(Side.Hp > 0) {
            var staggers = !blocked && move.Stagger > 0 && random.NextDouble() < move.Stagger;
            if(staggers) staggerUntil = now + FightRules.FightStaggerTime;
            return new(taken, crit, blocked, staggers, false);
        }
        Side.Down = true;
        Side.DownAt = now;
        Side.DownPose = random.Next(FightData.Deaths.Length);
        Side.DownMirror = random.Next(2) == 0;
        Side.Block = false;
        upAt = now + (IsCopy ? CopyLies : FightRules.FightReviveWait);
        if(!IsCopy) {
            Side.In = Side.Stagger = false;
            coming.Clear();
        }
        return new(taken, crit, blocked, false, true);
    }

    /// <summary>Every frame, after your swings: up again once it's lain there long enough, in the fight or not. The copy swings back now and
    /// then, and blocks for a moment in between: the move it just started (-1: none).</summary>
    /// <param name="spared">You're down, or on your way out: it leaves you be.</param>
    public int Tick(double now, bool spared, Random random) {
        Side.Stagger = Side.In && now < staggerUntil;
        if(Side.Down) {
            if(now >= upAt) { Side.Down = false; Side.UpAt = now; Side.Hp = FightRules.FightMaxHp; nextAt = now + 2.5; }
            return -1;
        }
        if(!Side.In || !IsCopy || !HitsBack || Side.Stagger || spared) { Side.Block = false; return -1; }
        if(now < nextAt) return -1;
        var roll = random.NextDouble();
        if(roll < 0.2) { Side.Block = true; nextAt = now + 1.2; return -1; }
        Side.Block = false;
        var kind = roll < 0.6 ? 0 : roll < 0.8 ? 1 : roll < 0.9 ? 2 : 3;
        Side.AttackKind = kind;
        Side.AttackAt = now;
        Side.AttackCount++;
        nextAt = now + 0.9 + random.NextDouble() * 1.6;
        return kind;
    }
}
