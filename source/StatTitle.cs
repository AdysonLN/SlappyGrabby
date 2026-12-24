using System;
using System.Globalization;
using System.Numerics;

namespace GrabbySlappy;

// The title for Honorific, made of what you typed for a stat: {count} in it is its number. (No game in here.)
internal static class StatTitle {
    internal const int Longest = 32;   // (Honorific shows none longer)
    internal const string Count = "{count}";

    /// <summary>The title - or what's wrong with it, and no title.</summary>
    internal static (string Text, string Problem) Made(string typed, int number) {
        var title = typed.Replace(Count, number.ToString(CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase).Trim();
        if(title.Length == 0) return (string.Empty, "Type a message.");
        foreach(var c in title) if(char.IsControl(c)) return (string.Empty, "It has a character Honorific doesn't take.");
        // (not cut to fit: a number cut short would be another number)
        return title.Length > Longest ? (string.Empty, $"{title.Length} characters. Honorific takes up to {Longest}.") : (title, string.Empty);
    }

    // ---- Honorific's gradients: in its own order (it's told the place). The colours only for our preview - roughly its own

    internal static readonly (string Name, uint[] Colours)[] Gradients = {
        ("Pride Rainbow", new uint[] { 0xE50000, 0xFF8D00, 0xFFEE00, 0x028121, 0x004CFF, 0x770088 }),
        ("Transgender", new uint[] { 0x5BCFFB, 0xF5ABB9, 0xFFFFFF, 0xF5ABB9 }),
        ("Lesbian", new uint[] { 0xD62800, 0xFF9B56, 0xFFFFFF, 0xD462A6, 0xA40062 }),
        ("Bisexual", new uint[] { 0xD60270, 0x9B4F96, 0x0038A8, 0x9B4F96 }),
        ("Black & White", new uint[] { 0xFFFFFF, 0x000000 }),
        ("Black & Red", new uint[] { 0xFF0000, 0x000000 }),
        ("Black & Blue", new uint[] { 0x0000FF, 0x000000 }),
        ("Black & Yellow", new uint[] { 0xFFFF00, 0x000000 }),
        ("Black & Green", new uint[] { 0x00FF00, 0x000000 }),
        ("Black & Pink", new uint[] { 0xFF00FF, 0x000000 }),
        ("Black & Cyan", new uint[] { 0x00FFFF, 0x000000 }),
        ("Cherry Blossom", new uint[] { 0xF0D0FF, 0xE088D0, 0xFF66F8, 0xD05888, 0xF0A0B0, 0xFFC8C8 }),
        ("Golden", new uint[] { 0xFF9000, 0xFFC050, 0xFFF090, 0xFFC050 }),
        ("Pastel Rainbow", new uint[] { 0xFFBCBC, 0xFFFFBC, 0xBCFFBC, 0xBCFFFF, 0xBCBCFF, 0xFFBCFF }),
        ("Dark Rainbow", new uint[] { 0x320000, 0x323200, 0x003200, 0x003232, 0x000032, 0x320032 }),
        ("Non-binary", new uint[] { 0xFFF433, 0xFFFFFF, 0x9B59D0, 0x000000 }),
    };
    internal static readonly string[] GradientNames = ["Two colours", .. Array.ConvertAll(Gradients, g => g.Name)];
    internal static readonly string[] Motions = { "Pulse", "Wave", "Static" };   // (its own order too)

    /// <summary>A gradient's colour so far along it - round and round. (which: -1 the two colours)</summary>
    internal static Vector3 GradientAt(int which, float along, Vector3 first, Vector3 second) {
        var colours = which >= 0 && which < Gradients.Length ? Gradients[which].Colours : null;
        var count = colours?.Length ?? 2;
        var at = (along - MathF.Floor(along)) * count;
        var i = Math.Min((int)at, count - 1);
        return Vector3.Lerp(One(i), One((i + 1) % count), at - i);
        Vector3 One(int n) => colours == null ? n == 0 ? first : second : new Vector3(colours[n] >> 16 & 255, colours[n] >> 8 & 255, colours[n] & 255) / 255f;
    }
}

/// <summary>Whose turn the title is (-1: nobody's) - always someone's, one after another; or only of what just went up. ready: those that can be.</summary>
internal sealed class TitleTurns {
    private int[]? seen;
    private bool[] risen = [];
    private long[] shownAt = [];
    private int current = -1;
    private long pickedAt, roseAt;

    internal void Forget() => (seen, current, roseAt) = (null, -1, 0);
    /// <summary>This one now, whoever's turn it is.</summary>
    internal void Show(int which, long now) => (current, pickedAt, roseAt) = (which, now, now);

    /// <summary>One after another, each this long. start: the one to begin with.</summary>
    internal int Always(bool[] ready, int start, long now, long each) {
        (seen, roseAt) = (null, 0);
        if(current < 0) (current, pickedAt) = (start, now);
        var fine = current >= 0 && current < ready.Length && ready[current];
        if(fine && now - pickedAt < each) return current;
        for(var i = 1; i <= ready.Length; i++) {
            var next = (Math.Max(current, -1) + i) % ready.Length;
            if(!ready[next]) continue;
            (current, pickedAt) = (next, now);
            return next;
        }
        return -1;
    }

    /// <summary>What just went up, this long from then. Several: in turn, the one not shown the longest first.</summary>
    internal int Risen(int[] counts, bool[] ready, long now, long each) {
        if(seen == null || seen.Length != counts.Length) (seen, risen, shownAt) = ((int[])counts.Clone(), new bool[counts.Length], new long[counts.Length]);
        for(var i = 0; i < counts.Length; i++) {
            risen[i] = ready[i] && (risen[i] || counts[i] > seen[i]);
            seen[i] = counts[i];
        }
        var on = current >= 0 && current < ready.Length && ready[current] && now - roseAt < each;
        if(on) {
            shownAt[current] = now;
            if(risen[current]) (risen[current], roseAt) = (false, now);   // (again: that long from now)
            if(now - pickedAt < each) return current;
        }
        var next = -1;
        for(var i = 0; i < risen.Length; i++) if(risen[i] && (next < 0 || shownAt[i] < shownAt[next])) next = i;
        if(next < 0) return on ? current : -1;
        Show(next, now);
        (risen[next], shownAt[next]) = (false, now);
        return next;
    }
}
