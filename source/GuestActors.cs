using System;
using System.Collections.Generic;

namespace GrabbySlappy;

/// <summary>Characters another plugin made on your screen only, that take part out here as actors of your own do for as long as it says so.</summary>
// (Plappy's partners. They're that plugin's: made, dressed, placed and taken away by it. Never a real player: only the places plugins' characters are
// made in count. In GPose everybody there takes part anyway)
/// <param name="changed">Told there and then: by the next frame a new one may be at the address of one that went.</param>
internal sealed class GuestActors(Scene scene, Action changed) {
    private const int FirstPlace = 200, LastPlace = 239;
    private const long HereFor = 5000;   // (not told again for that long: the plugin's gone)

    private readonly List<(int Index, nint Address)> guests = new();
    private long toldAt;

    /// <summary>All of them, by their object table index - told again while they're there. None: they're only its own again.</summary>
    internal void Take(int[] indexes) {
        toldAt = Environment.TickCount64;
        var before = guests.Count;
        // (told again each frame, and hardly ever others)
        var same = indexes.Length == before;
        for(var i = 0; same && i < before; i++) same = guests[i] == (indexes[i], At(indexes[i]));
        if(same) return;
        guests.Clear();
        foreach(var index in indexes) if(At(index) is var who and not 0) guests.Add((index, who));
        Publish();
    }

    /// <summary>(Every frame, UI) whoever has gone, or whose plugin has, is left out: somebody else can be at that address next.</summary>
    internal void Update() {
        if(guests.Count == 0) return;
        var gone = Environment.TickCount64 - toldAt >= HereFor ? guests.RemoveAll(_ => true) : guests.RemoveAll(g => At(g.Index) != g.Address);
        if(gone > 0) Publish();
    }

    internal void Forget() {
        guests.Clear();
        Publish();
    }

    /// <summary>One of them, and not in GPose.</summary>
    internal bool Is(nint who) => !Client.IsGPosing && Has(who) && TakesPart(who);

    /// <summary>Whether a DPS between these two can be posed out here: between one of them and you, or two of them. (Posed: nobody is asked, so never with anyone else.)</summary>
    internal bool Offered(nint one, nint other) => (Is(one) || Is(other)) && TakesPart(one) && TakesPart(other);

    /// <summary>Those who can be in a DPS, by their names.</summary>
    internal void AddTo(List<(nint Address, string Name)> list) {
        foreach(var (index, who) in guests)
            if(TakesPart(who)) list.Add((who, Objects[index]?.Name.TextValue is { Length: > 0 } name ? name : $"Actor {index}"));
    }

    private bool TakesPart(nint who) => (Has(who) || who == (SelfActor()?.Address ?? 0)) && ObjectAlive(who) && !DrawnLalafell(who);

    private bool Has(nint who) {
        if(who != 0) foreach(var guest in guests) if(guest.Address == who) return true;
        return false;
    }

    private static nint At(int index) => index is >= FirstPlace and <= LastPlace ? IpcObjects.IpcCharacterAt(index) : 0;

    private void Publish() {
        var addresses = new nint[guests.Count];
        for(var i = 0; i < addresses.Length; i++) addresses[i] = guests[i].Address;
        scene.PublishGuests(addresses);
        changed();
    }
}
