using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.Gui.NamePlate;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using InteropGenerator.Runtime;
using Character = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;

namespace GrabbySlappy.Tests;

// Statuses and titles over names. First the parts without the game, then the built GrabbySlappy.dll on made-up name plates and Honorific.
//   dotnet run            today's Debug build
//   dotnet run -- <dll>   another one
internal static class Program {
    private static int failed;

    internal static void Check(string what, bool right, object? saw = null) {
        Console.WriteLine($"{(right ? "ok  " : "FAIL")} {what}{(right || saw == null ? "" : $": {saw}")}");
        if(!right) failed++;
    }

    private static int Main(string[] args) {
        Lines();
        Titles.Plain();
        Headless.Load(args.Length > 0 ? args[0] : Path.Combine(Headless.Meta("Here"), "..", "..", "source", "bin", "Debug", "GrabbySlappy.dll"));
        Built.Run();
        Titles.Honorific();
        Console.WriteLine(failed == 0 ? "all right" : $"{failed} failed");
        return failed;
    }

    // ---- by itself

    /// <summary>As it was first given out. New ones go at the end of both - nothing in here is ever changed: pairs are sent the place.</summary>
    private static readonly string[] Order = [
        "", "AFK", "Chilling", "Yapper", "Want some cuddles", "Coffee Enjoyer", "Tea Enjoyer", "Energy Drink Enjoyer", "18+ Wanna share a Cigarette?", "18+ Looking for Drinking Buddies",
        "18+ Looking for Action", "18+ Looking for a Sub", "18+ Looking for a Dom", "18+ Free Use", "18+ DTF",
    ];

    private static void Lines() {
        var now = StatusLine.All.Select(s => (s.Adult ? "18+ " : "") + s.Name).ToArray();
        Check("the list's order, and which are 18+", now.SequenceEqual(Order), string.Join(", ", now));
        var right = true;
        foreach(var text in new[] { "", "Testa Probe", "\u0002\u0048\u0002\u0003Gefärbt", "AFK", "AFK Probe" }) {
            var plain = Encoding.UTF8.GetBytes(text);
            for(var id = 0; id < StatusLine.All.Length; id++) {
                var with = StatusLine.With(id, plain);
                right &= with[^1] == 0 && StatusLine.Without(with.AsSpan(0, with.Length - 1)).SequenceEqual(plain);
                right &= StatusLine.With(id, with.AsSpan(0, with.Length - 1)).SequenceEqual(with);   // (once more: not twice)
                for(var other = 0; other < StatusLine.All.Length; other++) right &= StatusLine.With(other, with.AsSpan(0, with.Length - 1)).SequenceEqual(StatusLine.With(other, plain));
            }
        }
        Check("put before a text and taken off again: the text as it was - put on twice or changed: there once", right);
        Check("a name that begins like a status isn't one", StatusLine.Without("AFK Probe"u8).Length == 9);
        Check("one only a newer version has: none", StatusLine.Known(StatusLine.All.Length) == 0 && StatusLine.Known(-1) == 0 && StatusLine.Known(StatusLine.All.Length - 1) == StatusLine.All.Length - 1);
    }

}

/// <summary>The built one. (A class of its own: made once Dalamud's libraries can be found.)</summary>
internal static class Built {
    private const string PalUid = "TESTAPAL22";
    private static readonly IPlayerCharacter Me = Headless.Someone("Testa Probe", 0, new Vector3(100, 5, 80)), Pal = Headless.Someone("Proba Secunda", 2, new Vector3(101, 5, 80)),
        Stranger = Headless.Someone("Tertia Probe", 4, new Vector3(99, 5, 81));
    private static readonly List<INamePlateGui.OnPlateUpdateDelegate> writers = new();
    private static readonly List<string> said = new();
    private static int redraws;

    private static void Check(string what, bool right, object? saw = null) => Program.Check(what, right, saw);

    public static void Run() {
        Yours();
        Theirs();
        Told();
        Lalafell();
        Broken();
        Unloaded();
    }

    private static Headless Start() {
        writers.Clear();
        said.Clear();
        Headless.Around(Me, Pal, Stranger);
        Headless.Answer("INamePlateGui.OnNamePlateUpdate", args => { writers.Add((INamePlateGui.OnPlateUpdateDelegate)args[0]!); return null; });
        Headless.Answer("INamePlateGui.remove_OnNamePlateUpdate", args => { writers.Remove((INamePlateGui.OnPlateUpdateDelegate)args[0]!); return null; });
        Headless.Answer("INamePlateGui.RequestRedraw", _ => { redraws++; return null; });
        Headless.Answer("IChatGui.Print", args => { said.Add(string.Join(" ", args)); return null; });
        LoggedInAs(7);
        var h = Headless.Start();
        h.Errors.Clear();   // (starting says some: there's no game to hook)
        redraws = 0;
        return h;
    }

    private static unsafe void Answers(Type of, string what, nint answer) => ((Address)of.GetNestedType("Addresses", Headless.Any)!.GetField(what, Headless.Any)!.GetValue(null)!).Value = answer;
    private static readonly unsafe PlayerState* You = (PlayerState*)NativeMemory.AllocZeroed(0x20000);
    private static unsafe void LoggedInAs(ulong character) {
        You->IsLoaded = true;
        You->ContentId = character;
        loggedIn = true;
    }
    private static bool loggedIn;

    private static object Status(Headless h) => h.Get("characterStatus")!;
    private static int Mine(Headless h) => (int)Status(h).GetType().GetProperty("Mine", Headless.Any)!.GetValue(Status(h))!;
    private static void Pick(Headless h, int id) => Status(h).GetType().GetMethod("Pick", Headless.Any)!.Invoke(Status(h), [id]);
    private static unsafe void Tick(Headless h) {
        // (starting points it at nothing but zeros: nobody logged in)
        if(loggedIn) Answers(typeof(PlayerState), "Instance", (nint)You);
        Status(h).GetType().GetMethod("Tick", Headless.Any)!.Invoke(Status(h), null);
    }
    /// <summary>A frame, and the plates written if they're to be.</summary>
    private static bool Frame(Headless h, params Plate[] plates) {
        var before = redraws;
        Tick(h);
        if(redraws == before) return false;
        Write(plates);
        return true;
    }
    private static void Write(params Plate[] plates) { foreach(var w in writers.ToArray()) w(StandIn.Make<INamePlateUpdateContext>(), plates); }
    private static string Said(Headless h) => h.Call("stateOut.Write", 0)!.ToString()!;

    private static void Hear(Headless h, string state) {
        using var message = JsonDocument.Parse($"{{\"t\":\"state\",\"d\":{state}}}");
        h.Call("ReceiveState", PalUid, (nint)0, message.RootElement);
        var remote = ((IDictionary)h.Get("remotes")!)[PalUid]!;
        Headless.Set(remote, "Owner", Pal.Address);
    }

    private static int Id(string name) => Array.FindIndex(StatusLine.All, s => s.Name == name);

    private static void Yours() {
        var h = Start();
        Plate me = new(Me, "Testa Probe"), left = new(Stranger, "Tertia Probe");
        // (as a version before us left it, taken off without cleaning up)
        left.SetField(NamePlateStringField.Name, StatusLine.With(1, "Tertia Probe"u8));
        Check("loaded: drawn once, and a line left on a plate is taken off", Frame(h, me, left) && left.All == "//Tertia Probe" && me.Writes == 0, left.All);
        Check("...then left alone", !Frame(h) && !Frame(h));
        Check("nobody has one: no plate's owner is looked for", me.Asked == 0 && left.Asked == 0);
        Check("none picked: nothing said", !Said(h).Contains("\"stl\""));

        Pick(h, 1);
        Check("picked: drawn over your name", Frame(h, me, left) && me.All == "//AFK|Testa Probe" && left.All == "//Tertia Probe", $"{me.All} {left.All}");
        Check("...once, not every frame", !Frame(h));
        Write(me);
        Check("...written again: still one line", me.All == "//AFK|Testa Probe", me.All);
        Check("pairs are told its place", Said(h).Contains(",\"stl\":1"), Said(h));
        using(var d = JsonDocument.Parse(Said(h))) Check("...in a state that can be read", d.RootElement.GetProperty("stl").GetInt32() == 1);

        Plate titled = new(Me, "Testa Probe", "«Invented»"), below = new(Me, "Testa Probe", "«Invented»", over: false), icon = new(Me, "Testa Probe", prefix: "*");
        Write(titled, below, icon);
        Check("a title over the name: the status over that", titled.All == "AFK|«Invented»//Testa Probe", titled.All);
        Check("a title under it: over the name", below.All == "«Invented»//AFK|Testa Probe", below.All);
        Check("an online status icon: before that", icon.All == "/AFK|*/Testa Probe", icon.All);
        icon.SetField(NamePlateStringField.StatusPrefix, "\0"u8);
        icon.SetField(NamePlateStringField.Name, "Testa Probe\0"u8);
        titled.DisplayTitle = false;
        Write(titled, icon);
        Check("the title not shown any more: moved, not there twice", titled.All == "«Invented»//AFK|Testa Probe" && icon.All == "//AFK|Testa Probe", titled.All);
        var nameless = new Plate(Me, "");
        Write(nameless);
        Check("a plate without a name: nothing on it", nameless.All == "//", nameless.All);

        h["Enabled"] = false;
        Check("the plugin off: taken off, and nothing said", Frame(h, me) && me.All == "//Testa Probe" && !Said(h).Contains("\"stl\""), me.All);
        h["Enabled"] = true;
        Check("on again: there again", Frame(h, me) && me.All == "//AFK|Testa Probe");
        h["ShowStatuses"] = false;
        Check("others' statuses not wanted: yours is there all the same", !Frame(h) && me.All == "//AFK|Testa Probe" && Said(h).Contains("\"stl\":1"));
        LoggedInAs(8);
        Check("another character: none", Frame(h, me) && Mine(h) == 0 && me.All == "//Testa Probe", me.All);

        void Named(string name, int wanted, string what) {
            Pick(h, 2);
            said.Clear();
            h.Call("slashCommands.OnCommand", "status " + name);
            Check($"/slappy status {name}: {what}", Mine(h) == wanted && said.Count == 1, $"{Mine(h)}, {string.Join(" / ", said)}");
        }
        Named("afk", 1, "that one");
        Named("yap", 3, "by how it begins");
        Named("looking for a dom", Id("Looking for a Dom"), "that one");
        Named("looking", 2, "more than one, none taken");
        Named("nonsense", 2, "there's none, as it was");
        Named("ya", 2, "too short to go by");
        Named("off", 0, "taken off");
        Check("nothing of it is saved", !Headless.TextOf(h.Settings).Contains("Chilling"));
    }

    private static void Theirs() {
        var h = Start();
        Plate pal = new(Pal, "Proba Secunda"), other = new(Stranger, "Tertia Probe");
        Frame(h, pal, other);
        string Now(string state) { Hear(h, state); Frame(h, pal, other); return pal.All; }
        Check("two switches: statuses on, 18+ ones off", Headless.Field(Headless.SettingsType, "ShowStatuses")!.GetValue(h.Settings) is true && Headless.Field(Headless.SettingsType, "ShowAdultStatuses")!.GetValue(h.Settings) is false);
        Check("a pair's is over their name, nobody else's", Now("{\"v\":1,\"h\":[],\"stl\":5}") == "//Coffee Enjoyer|Proba Secunda" && other.All == "//Tertia Probe", pal.All);
        Check("their next one", Now("{\"v\":1,\"h\":[],\"stl\":6}") == "//Tea Enjoyer|Proba Secunda", pal.All);
        Check("an older version's, which has no such word: none", Now("{\"v\":1,\"h\":[]}") == "//Proba Secunda", pal.All);
        foreach(var bad in new[] { "15", "-1", "1e30", "null", "\"AFK\"", "[1]", "{}", "1.5", "true" }) {
            Now("{\"v\":1,\"h\":[],\"stl\":6}");
            Check($"\"stl\":{bad}: none", Now($"{{\"v\":1,\"h\":[],\"stl\":{bad}}}") == "//Proba Secunda", pal.All);
        }

        var use = Id("Free Use");
        Check("an 18+ one: not there", Now($"{{\"v\":1,\"h\":[],\"stl\":{use}}}") == "//Proba Secunda", pal.All);
        h["ShowAdultStatuses"] = true;
        Check("...switched on: there", Frame(h, pal) && pal.All == "//Free Use|Proba Secunda", pal.All);
        h["ShowStatuses"] = false;
        Check("no statuses wanted: none, the other switch or not", Frame(h, pal) && pal.All == "//Proba Secunda", pal.All);
        h["ShowStatuses"] = true;
        Frame(h, pal);
        // (their copy walks with you: the real one's plate is empty)
        h.Put("npcClones|companions.npcClones", Headless.New("NpcClone", ("Original", Pal.Address), ("Clone", Stranger.Address), ("Pair", true), ("Swapped", true)));
        Check("their copy there instead: over the copy's name, not the hidden one's", Frame(h, pal, other) && pal.All == "//Proba Secunda" && other.All == "//Free Use|Tertia Probe", $"{pal.All} {other.All}");
        h.Put("npcClones|companions.npcClones");
        Check("...and back", Frame(h, pal, other) && pal.All == "//Free Use|Proba Secunda" && other.All == "//Tertia Probe", $"{pal.All} {other.All}");
        Headless.Around(Me, Stranger);
        Check("gone: drawn again without", Frame(h) && !Frame(h));
        Headless.Around(Me, Pal, Stranger);
    }

    /// <summary>It allows nobody anything: what's said besides is the same.</summary>
    private static void Told() {
        var h = Start();
        Tick(h);
        var without = Said(h);
        Pick(h, Id("Free Use"));
        var with = Said(h);
        Check("an 18+ one of yours: said whatever your switches are, and nothing else is", with.Replace($",\"stl\":{Id("Free Use")}", "") == without && with != without, with);
        var before = Headless.TextOf(h.Settings);
        Frame(h, new Plate(Me, "Testa Probe"));
        Hear(h, $"{{\"v\":1,\"h\":[],\"stl\":{Id("Free Use")}}}");
        Check("no setting or permission is another for it", Headless.TextOf(h.Settings) == before);
    }

    private static unsafe void Lalafell() {
        var h = Start();
        var you = (Character*)Me.Address;
        you->DrawData.CustomizeData.Race = 3;
        try {
            Tick(h);
            var me = new Plate(Me, "Testa Probe");
            h.Call("slashCommands.OnCommand", "status dtf");
            Check("a Lalafell: no 18+ one by its name", Mine(h) == 0 && said.Any(s => s.Contains("not for Lalafell")), string.Join(" / ", said));
            Pick(h, Id("DTF"));
            Frame(h, me);
            Check("...one picked before they were one: not shown, not said", me.All == "//Testa Probe" && !Said(h).Contains("\"stl\""), me.All);
            Pick(h, 1);
            Check("...the others: yes", Frame(h, me) && me.All == "//AFK|Testa Probe", me.All);
        } finally { you->DrawData.CustomizeData.Race = 0; }
    }

    private static void Broken() {
        var h = Start();
        Tick(h);
        Pick(h, 1);
        Plate broken = new(Me, "Testa Probe") { Breaks = true }, me = new(Me, "Testa Probe");
        Frame(h, broken, me);
        Write(broken, me);
        Check("a plate that can't be written: the others are, and it's said once", me.All == "//AFK|Testa Probe" && h.Errors.Count == 1, string.Join(" / ", h.Errors));
    }

    // ---- unloaded: the texts as the game keeps them

    private const int Texts = 300;
    private static unsafe StringArrayData* plates;
    private static unsafe StringArrayData** arrays;
    [UnmanagedCallersOnly] private static unsafe StringArrayData** Arrays(AtkStage* _) => arrays;
    [UnmanagedCallersOnly] private static unsafe void SetText(StringArrayData* of, int index, CStringPointer value, byte read, byte managed, byte quiet) => of->StringArray[index] = Text(value.AsSpan());
    private static unsafe byte* Text(ReadOnlySpan<byte> text) {
        var made = (byte*)NativeMemory.AllocZeroed((nuint)text.Length + 1);
        text.CopyTo(new Span<byte>(made, text.Length));
        return made;
    }

    private static unsafe void Unloaded() {
        plates = (StringArrayData*)NativeMemory.AllocZeroed((nuint)sizeof(StringArrayData));
        plates->Size = Texts;
        plates->StringArray = (CStringPointer*)NativeMemory.AllocZeroed((nuint)(Texts * sizeof(nint)));
        arrays = (StringArrayData**)NativeMemory.AllocZeroed(200, (nuint)sizeof(nint));
        arrays[(int)StringArrayType.NamePlate] = plates;
        var stage = (nint*)NativeMemory.AllocZeroed((nuint)sizeof(nint));
        *stage = (nint)NativeMemory.AllocZeroed((nuint)sizeof(AtkStage));
        Answers(typeof(AtkStage), "Instance", (nint)stage);
        Answers(typeof(AtkStage), "GetStringArrayData", (nint)(delegate* unmanaged<AtkStage*, StringArrayData**>)&Arrays);
        Answers(typeof(StringArrayData), "SetValue", (nint)(delegate* unmanaged<StringArrayData*, int, CStringPointer, byte, byte, byte, void>)&SetText);
        string At(int i) => Encoding.UTF8.GetString(plates->StringArray[i].AsSpan());

        var h = Start();
        Tick(h);
        Pick(h, 1);
        Frame(h, new Plate(Me, "Testa Probe"));
        void Put(int at, int id, string text) { fixed(byte* bytes = StatusLine.With(id, Encoding.UTF8.GetBytes(text))) plates->StringArray[at] = Text(MemoryMarshal.CreateReadOnlySpanFromNullTerminated(bytes)); }
        Put(3, 1, "Testa Probe");
        Put(4, 0, "Tertia Probe");
        Put(53, 5, "«Invented»");
        Put(199, 14, "*");
        var untouched = (nint)plates->StringArray[4].Value;
        redraws = 0;
        h.Call("Dispose");
        Check("unloaded: every line of ours off, drawn once more", At(3) == "Testa Probe" && At(53) == "«Invented»" && At(199) == "*" && redraws == 1, $"{At(3)}, {At(53)}, {At(199)}, {redraws} times");
        Check("...what has none isn't written", (nint)plates->StringArray[4].Value == untouched);
        Check("...and nothing of ours is called any more", writers.Count == 0, writers.Count);

        h = Start();
        Frame(h, new Plate(Me, "Testa Probe"));
        redraws = 0;
        h.Call("Dispose");
        Check("unloaded, never shown one: the plates are left alone", redraws == 0, redraws);
    }
}
