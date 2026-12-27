using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace GrabbySlappy.Tests;

// 18+ options out of sight (source/AdultOptions.cs): what isn't listed then and what always is, both written out here, against the settings as
// they are; what a pair's request gets; and that nothing sent or taken in goes by it. The built GrabbySlappy.dll, started outside the game.
//   dotnet run             today's Debug build
//   dotnet run -- <dll>    another one
internal static class Program {
    private const string Switch = "ShowNsfwOptions";

    // ---- the two lists. A new 18+ option is marked in SettingsCatalog.cs and written in here.

    private const string HiddenPages = "Undress DPS Toys";
    private const string Hidden = """
        Undress/PartialUndress Undress/Layers
        DPS/AutoAlign DPS/DpsAutoOpen DPS/DpsRestHands DPS/Setup
        DPS/dps.0 DPS/dps.3 DPS/dps.4 DPS/dps.5 DPS/dps.6 DPS/dps.7 DPS/dps.8 DPS/dps.10 DPS/dps.11 DPS/dps.12 DPS/dps.13 DPS/dps.14 DPS/dps.15 DPS/dps.16 DPS/dps.17 DPS/dps.18
        Toys/Devices
        Keybinds/UndressKey Keybinds/ClimaxKey Keybinds/CumKey Keybinds/CumAimKey Keybinds/MilkKey Keybinds/ToyMotionKey
        Sound/SoundDps Sound/SoundDpsOthers Sound/Effects
        """;
    /// <summary>What you allow and refuse, DPS on or off, the way to stop, and the switch itself.</summary>
    private const string Never = """
        General/DpsOn Interface/ShowNsfwOptions Interface/ShowAdultStatuses
        Consent/ConsentNotifications Consent/Hands Consent/Leash Consent/Carry Consent/Kiss Consent/Undress Consent/DPS Consent/PairEmotes Consent/AnimSync Consent/Touch Consent/Throws Consent/Fluids
        Keybinds/ToysStopKey Keybinds/LetGoKey
        """;

    private static int failed;

    private static void Check(string what, bool good, object? saw = null) {
        if(!good) failed++;
        Console.WriteLine($"{(good ? "ok  " : "FAIL")} {what}{(good || saw == null ? "" : $": {saw}")}");
    }

    private static void Same(string what, IEnumerable<string> got, IEnumerable<string> wanted) {
        var (more, less) = (got.Except(wanted).ToArray(), wanted.Except(got).ToArray());
        Check(what, more.Length + less.Length == 0, $"too many [{string.Join(' ', more)}], missing [{string.Join(' ', less)}]");
    }

    private static string[] Words(string text) => text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    private static int Main(string[] args) {
        Headless.Load(args.Length > 0 ? args[0] : Path.Combine(Headless.Meta("Here"), "..", "..", "source", "bin", "Debug", "GrabbySlappy.dll"));
        Catalogue();
        Browser();
        MainWindow();
        Menus();
        Titles();
        Requests();
        LiveRequests();
        Allowed();
        SaidAndHeard();
        WhoAsks();
        Console.WriteLine(failed == 0 ? "all of it as meant" : $"{failed} failed");
        return failed == 0 ? 0 : 1;
    }

    // ---- the settings

    private static Type Options => Headless.Kind("OptionsWindow")!;
    private static object? Of(object it, string property) => it.GetType().GetProperty(property, Headless.Any)!.GetValue(it);
    private static string Name(object option) => $"{Of(option, "Page")}/{Of(option, "Id")}";
    private static bool Marked(object option) => Of(option, "Nsfw") is true;
    private static object[] All => ((Array)Headless.Field(Options, "Catalog")!.GetValue(null)!).Cast<object>().ToArray();
    private static object Page(string name) => Enum.Parse(Options.GetNestedType("Page", Headless.Any)!, name);
    private static bool NsfwPage(object page) => Options.GetMethod("NsfwPage", Headless.Any)!.Invoke(null, [page]) is true;

    /// <summary>On an 18+ page, and nobody has said that it's 18+.</summary>
    private static string[] Unmarked(IEnumerable<object> options) => options.Where(o => NsfwPage(Of(o, "Page")!) && !Marked(o)).Select(Name).ToArray();

    private static void Catalogue() {
        var all = All;
        Same("the 18+ pages", Enum.GetNames(Options.GetNestedType("Page", Headless.Any)!).Where(p => NsfwPage(Page(p))), Words(HiddenPages));
        Same("the options marked 18+: those written here, no more and no less", all.Where(Marked).Select(Name), Words(Hidden));
        Check("each option on an 18+ page is marked", Unmarked(all).Length == 0, string.Join(' ', Unmarked(all)));
        // (one that isn't: a copy of the first there, its mark forgotten)
        var forgotten = all.First(o => NsfwPage(Of(o, "Page")!));
        forgotten = forgotten.GetType().GetMethod("<Clone>$", Headless.Any)!.Invoke(forgotten, null)!;
        Headless.Set(forgotten, "Nsfw", false);
        Check("...a new one without its mark is found", Unmarked([.. all, forgotten]) is [_], string.Join(' ', Unmarked([.. all, forgotten])));
        var names = all.ToDictionary(Name);
        Same("what never goes out of sight is there", Words(Never).Where(names.ContainsKey), Words(Never));
        Check("...and none of it is marked", Words(Never).All(n => names.TryGetValue(n, out var o) && !Marked(o)));
        var consent = all.Where(o => Of(o, "Page")!.ToString() == "Consent").Select(Name).ToArray();
        Same("...every permission is among it", consent.Intersect(Words(Never)), consent);
    }

    private static string[] Visible(Headless h, string page, string search = "", bool modified = false) {
        var window = h.Its("optionsWindow");
        Headless.Set(window, "search", search);
        Headless.Set(window, "modified", modified);
        h.Call("optionsWindow.FindSettings", search);
        h.Call("optionsWindow.FindVisible", Page(page), h.Settings);
        return ((IEnumerable)h.Get("optionsWindow.visible")!).Cast<object>().Select(Name).ToArray();
    }

    private static void Browser() {
        var h = Wire.Start();
        var hidden = Words(Hidden);
        Check("shown as it comes", Headless.Field(Headless.SettingsType, Switch)!.GetValue(h.Settings) is true);
        foreach(var shown in new[] { true, false }) {
            h[Switch] = shown;
            string Named(string what) => $"{(shown ? "shown " : "hidden")}: {what}";
            var pages = Enum.GetNames(Options.GetNestedType("Page", Headless.Any)!);
            Same(Named("the pages, one by one"), pages.Where(p => p != "Favorites").SelectMany(p => Visible(h, p)).Intersect(hidden), shown ? hidden : []);
            // (Undress's own are only found by its name)
            Same(Named("a search"), new[] { "dps", "undress", "cum", "toy", "layers", "climax" }.SelectMany(w => Visible(h, "General", w)).Distinct().Intersect(hidden),
                shown ? hidden : []);
            Check(Named("a search finds the permission, DPS on or off, the switch and the way to stop"),
                Visible(h, "General", "dps").Intersect(["Consent/DPS", "General/DpsOn", "Interface/ShowNsfwOptions"]).Count() == 3 && Visible(h, "General", "stop all toys").Contains("Keybinds/ToysStopKey"));
            h.Put("FavoriteSettings|optionsWindow.mainConfig.FavoriteSettings", "AutoAlign", "Hands", "DPS");
            Same(Named("favorites"), Visible(h, "Favorites"), shown ? ["DPS/AutoAlign", "Consent/Hands", "Consent/DPS"] : ["Consent/Hands", "Consent/DPS"]);
            (h["AutoAlign"], h["DefDpsOk"], h["DefHandsOk"]) = (!Default<bool>("AutoAlign"), !Default<bool>("DefDpsOk"), !Default<bool>("DefHandsOk"));
            Same(Named("what's been changed"), Visible(h, "General", modified: true).Intersect(["DPS/AutoAlign", "Consent/DPS", "Consent/Hands"]),
                shown ? ["DPS/AutoAlign", "Consent/DPS", "Consent/Hands"] : ["Consent/DPS", "Consent/Hands"]);

            h["SettingsPage"] = "DPS (18+)";
            Check(Named("the page it was left on"), h.Call("optionsWindow.get_Current")!.ToString() == (shown ? "DPS" : "General"), h.Call("optionsWindow.get_Current"));
            Check(Named("...is still kept"), Setting(h, "SettingsPage") is "DPS (18+)");

            (h["ClimaxKey"], h["HugKey"], h["SoundDps"], h["SoundKiss"]) = (77, 78, !Default<bool>("SoundDps"), !Default<bool>("SoundKiss"));
            h.Call("optionsWindow.ResetPage", Page("Keybinds"), h.Settings);
            h.Call("optionsWindow.ResetPage", Page("Sound"), h.Settings);
            Check(Named("reset section: what's listed is put back"), Setting(h, "HugKey") is 0 && Equals(Setting(h, "SoundKiss"), Default<bool>("SoundKiss")));
            Check(Named("...what isn't stays as it was"), Setting(h, "ClimaxKey") is int key && key == (shown ? 0 : 77) && Equals(Setting(h, "SoundDps"), Default<bool>("SoundDps")) == shown);
        }
    }

    private static object? Setting(Headless h, string name) => Headless.Field(Headless.SettingsType, name)!.GetValue(h.Settings);
    private static readonly Lazy<object> fresh = new(() => Activator.CreateInstance(Headless.SettingsType)!);
    private static T Default<T>(string name) => (T)Headless.Field(Headless.SettingsType, name)!.GetValue(fresh.Value)!;

    // ---- the main window

    private static void MainWindow() {
        var layout = Headless.Kind("MainLayout")!;
        var section = Headless.Kind("MainSection")!;
        var dps = Enum.Parse(section, "Dps");
        Array Without(Array order) => (Array)layout.GetMethod("Without", Headless.Any)!.Invoke(null, [order, dps])!;
        MethodInfo Move(Type by) => layout.GetMethod("Move", Headless.Any, [section.MakeArrayType(), by, by])!;
        string Text(Array order) => string.Join(' ', order.Cast<object>());
        var wrong = new List<string>();
        var count = 0;
        foreach(var order in Orders(Enum.GetValues(section).Cast<object>().ToArray()))
            for(var from = 0; from < order.Length - 1; from++)
                for(var to = 0; to < order.Length - 1; to++) {
                    var whole = Array.CreateInstance(section, order.Length);
                    order.CopyTo(whole, 0);
                    var seen = Without(whole);
                    var wanted = (Array)seen.Clone();
                    Move(typeof(int)).Invoke(null, [wanted, from, to]);
                    Move(section).Invoke(null, [whole, seen.GetValue(from), seen.GetValue(to)]);
                    count++;
                    if(Text(Without(whole)) != Text(wanted) || layout.GetMethod("Valid", Headless.Any)!.Invoke(null, [whole]) is not true) wrong.Add($"{Text(whole)}, wanted {Text(wanted)}");
                }
        Check($"a section moved with DPS out of sight lands where it was put, and DPS is still in the order ({count})", wrong.Count == 0 && count > 0, wrong.FirstOrDefault());

        var h = Wire.Start();
        var panel = h.Get("settingsWindow.panel")!;
        panel = panel.GetType().GetProperty("Value")!.GetValue(panel)!;
        bool Listed() => (bool)panel.GetType().GetProperty("DpsListed", Headless.Any)!.GetValue(panel)!;
        var before = Text((Array)Setting(h, "SectionOrder")!);
        Check("the DPS row is there as it comes", Listed());
        h[Switch] = false;
        Check("...hidden: gone", !Listed());
        var me = ((Dalamud.Game.ClientState.Objects.Types.IGameObject)h.Call("SelfActor")!).Address;
        var pal = (nint)Headless.PairValue(Pair(h), "Owner")!;
        foreach(var (what, from, on) in new[] { ("yours in a pair", me, pal), ("a pair's in you", pal, me) }) {
            h.Going("Dps", "dpsNow", [new object[] { from, on, 0, Headless.New("DpsHole") }]);
            Check($"...hidden, {what}: there, to be stopped", Listed());
        }
        h.Going("Dps", "dpsNow", [new object[] { pal, (nint)Headless.PairValue(Pair(h, Wire.OtherUid), "Owner")!, 0, Headless.New("DpsHole") }]);
        Check("...hidden, only between two others: gone", !Listed());
        var (listed, there) = QuickDps(h);
        Check("the Quick Bar, hidden: no DPS group, no DPS tile", !listed && !there);
        h.Going("Dps", "dpsNow", [new object[] { me, pal, 0, Headless.New("DpsHole") }]);
        Check("...hidden, one going: both there, to stop it", QuickDps(h) == (true, true));
        h.Going("Dps", "dpsNow");
        Check("...over again: gone", !Listed() && QuickDps(h) == (false, false));
        h[Switch] = true;
        Check("...shown: there", Listed() && QuickDps(h) == (true, true));
        Check("the kept order isn't touched", Text((Array)Setting(h, "SectionOrder")!) == before);
    }

    /// <summary>Whether the Quick Bar's picker has the DPS group, and whether a tile of it on the bar is one it knows.</summary>
    private static (bool Listed, bool There) QuickDps(Headless h) {
        var bar = h.Its("quickBar");
        var catalog = bar.GetType().GetFields(Headless.Any).First(f => f.FieldType.Name == "QuickCatalog").GetValue(bar)!;
        var group = ((Array)Of(catalog, "Sources")!).Cast<object>().Single(s => Of(s, "Name") is "DPS");
        var any = ((IEnumerable)((Delegate)Of(group, "Actions")!).DynamicInvoke()!).Cast<object>().Any();
        var found = ((Delegate)Of(group, "Find")!).DynamicInvoke("dps:top:0") != null;
        return (((Func<bool>)Of(group, "Listed")!)(), any && found);
    }

    private static IEnumerable<object[]> Orders(object[] of) => of.Length <= 1 ? [of] :
        of.SelectMany((first, i) => Orders(of.Where((_, n) => n != i).ToArray()).Select(rest => (object[])[first, .. rest]));

    // ---- the menus: carries, leashes, signs

    private static void Menus() {
        var h = Wire.Start();
        var data = Headless.Kind("CarryData")!;
        var upsideDown = (int)data.GetField("UpsideDown", Headless.Any)!.GetRawConstantValue()!;
        var order = (int[])Headless.Field(data, "Order")!.GetValue(null)!;
        var pal = (nint)Headless.PairValue(Pair(h), "Owner")!;
        var one = Headless.New("CarryOne", ("Target", pal), ("Name", "Proba"), ("Kind", 0));
        SortedSet<int> Round(int from) {
            Headless.Set(one, "Kind", from);
            var seen = new SortedSet<int>();
            for(var i = 0; i < order.Length + 2; i++) {
                h.Call("carrying.CarryNext", one);
                seen.Add((int)Headless.Field(one.GetType(), "Kind")!.GetValue(one)!);
            }
            return seen;
        }
        Check("carrying, shown: every way in turn", Round(0).SetEquals(order), string.Join(' ', Round(0)));
        h[Switch] = false;
        Check("...hidden: all but upside down, from upside down too", Round(0).SetEquals(order.Where(k => k != upsideDown)) && Round(upsideDown).SetEquals(order.Where(k => k != upsideDown)));
        Check("...a pair's still is a way of carrying", (bool)(Headless.Kind("CarryPoser")!.GetMethod("CarryKindOk", Headless.Any)!.Invoke(null, [upsideDown, pal, pal]) ?? false));

        var types = ((Array)Headless.Field(Headless.Kind("LookKeys")!, "LeashTypes")!.GetValue(null)!).Cast<ITuple>().Select(t => (string)t[0]!).ToArray();
        string[] Offered(string picked) => types.Where(t => Headless.Kind("AdultOptions")!.GetMethod("LeashTypeOffered", Headless.Any)!.Invoke(null, [h.Settings, t, picked]) is true).ToArray();
        string[] lewd = ["nipple", "plug", "cockring"];
        Same("leashes, hidden: all but the three 18+ ones, the handcuffs too", Offered("thin"), types.Except(lewd));
        Same("...and the one that's picked", Offered("plug"), types.Except(lewd).Append("plug"));
        h[Switch] = true;
        Same("...shown: all", Offered("thin"), types);

        var gestures = Headless.Kind("Gesture")!;
        string[] Signs(string by) => Enum.GetValues(gestures).Cast<object>().Where(g => h.Call("signSelection." + by, g) is true).Select(g => g.ToString()!).ToArray();
        var known = Signs("SignKnown");
        Same("signs, shown: every one", Signs("SignShown"), known);
        h[Switch] = false;
        var gone = known.Except(Signs("SignShown")).ToArray();
        Check("...hidden: without the four 18+ ones", gone.Length == 4 && gone.All(g => Headless.Kind("SignTables")!.GetMethod("SuggestiveSign", Headless.Any)!.Invoke(null, [Enum.Parse(gestures, g)]) is true),
            string.Join(' ', gone));
        Same("...a command knows them all the same", Signs("SignKnown"), known);
    }

    // ---- the title's stats

    private static void Titles() {
        var h = Wire.Start();
        var kept = (IDictionary)Setting(h, "HonorificStats")!;
        void Keep() {
            kept.Clear();
            foreach(var (key, on) in new[] { ("Kissed", true), ("Climaxes", true), ("Undressed", false) }) kept[key] = Headless.New("HonorificStat", ("On", on), ("Text", "{count}"));
        }
        bool Listed(string key) => Headless.Kind("HonorificPage")!.GetMethod("StatListed", Headless.Any)!.Invoke(null, [h.Settings, key]) is true;
        Keep();
        Check("a title's 18+ stats, shown: listed", Listed("Undressed") && Listed("Climaxes"));
        h[Switch] = false;
        Check("...hidden: only the one that's on, to turn it off", !Listed("Undressed") && Listed("Climaxes") && Listed("Kissed"));
        h.Call("optionsWindow.ResetPage", Page("Honorific"), h.Settings);
        Same("...reset section leaves the one that isn't listed", kept.Keys.Cast<string>(), ["Undressed"]);
        h[Switch] = true;
        Keep();
        h.Call("optionsWindow.ResetPage", Page("Honorific"), h.Settings);
        Check("...shown: all put back", kept.Count == 0);
    }

    // ---- what a pair's request gets

    private static object Pair(Headless h, string uid = Wire.PalUid) => ((IDictionary)h.Get("remotes")!)[uid]!;
    private static object Kind(string name) => Enum.Parse(Headless.Kind("ConsentKind")!, name);

    private static readonly (string What, string Question, string Denied, Action<Headless, string> Ask)[] Requested = [
        ("hands", "hands", "handsDenied", (h, uid) => h.Call("DrawHandsPrompt", uid)),
        ("leash", "leash", "leashDenied", (h, uid) => Leash(h, uid, "chain")),
        ("18+ leash", "leash", "leashDenied", (h, uid) => Leash(h, uid, "plug")),
        ("carry", "carry", "carryDenied", (h, uid) => h.Call("DrawCarryPrompt", uid, Kind("Carry"))),
        ("tail", "carry", "carryDenied", (h, uid) => h.Call("DrawCarryPrompt", uid, Kind("TailDrag"))),
        ("upside down", "carry", "lewdDenied", (h, uid) => h.Call("DrawCarryPrompt", uid, Kind("Lewd"))),
        ("kiss", "kiss", "kissDenied", (h, uid) => { h["kissAsking"] = uid; h.Call("DrawKissPrompt"); }),
        ("undress", "undress", "undressDenied", (h, uid) => {
            Headless.Set(Pair(h, uid), "UndressWanted", 4);
            Headless.Set(Pair(h, uid), "UndressAskedAt", DateTime.UtcNow);
            h.Call("undressControls.DrawUndressPrompt", (uid, 4));
        }),
        ("DPS", "dps", "dpsDenied", (h, uid) => h.Call("dpsFrame.DrawDpsPrompt", uid, 0, false)),
        ("toy", "toy", "dpsDenied", (h, uid) => h.Call("toybox.DrawToyAskPrompt", uid)),
        ("toy remote", "remotetoy", "remoteToyDenied", (h, uid) => h.Call("remoteToyWindow.DrawRemoteToyPrompt", uid)),
    ];

    private static void Leash(Headless h, string uid, string type) {
        Headless.Set(Pair(h, uid), "WantedLeashes", new[] { Headless.New("WantedLeash", ("To", "me"), ("Skin", type + "/gold/")) });
        h["leashAsking"] = uid;
        h.Call("DrawLeashPrompt", "me");
    }

    /// <summary>What each of them gets: a question - or a no, and then no question.</summary>
    private static Dictionary<string, string> Answers(Headless h) {
        var got = new Dictionary<string, string>();
        var toasts = (IDictionary)h.Get("consentToasts")!;
        foreach(var (what, question, denied, ask) in Requested) {
            foreach(var row in Requested) h.Put(row.Denied);
            h.Call("CloseConsentToasts", true);
            h.Put("consentLine");
            ask(h, Wire.PalUid);
            var (asked, no) = (toasts.Contains(question), ((IDictionary)h.Get(denied)!).Contains(Wire.PalUid));
            got[what] = (asked, no) switch { (true, false) => "asked", (false, true) => "no", (false, false) => "nothing", _ => "both" };
        }
        h.Call("CloseConsentToasts", true);
        return got;
    }

    private static void Requests() {
        string[] declined = ["undress", "DPS", "toy", "toy remote", "18+ leash", "upside down"];
        string[] permissions = ["Hands", "Leash", "Carry", "Kiss", "Undress", "Dps"];
        foreach(var deny in permissions.Prepend(string.Empty)) {
            var h = Wire.Start();
            if(deny.Length > 0) h["AutoDeny" + deny] = true;
            var shown = Answers(h);
            var settings = Headless.TextOf(h.Settings);
            h[Switch] = false;
            var hidden = Answers(h);
            var with = deny.Length > 0 ? $"Auto deny {deny}" : "everything asked";
            Check($"{with}, shown: as before", Requested.All(r => shown[r.What] == (deny switch {
                "Hands" => r.What == "hands", "Leash" => r.What is "leash" or "18+ leash", "Carry" => r.What is "carry" or "tail" or "upside down", "Kiss" => r.What == "kiss",
                "Undress" => r.What == "undress", "Dps" => r.What is "DPS" or "toy" or "toy remote" or "upside down" or "18+ leash", _ => false } ? r.What == "upside down" && deny == "Carry" ? "nothing" : "no" : "asked")),
                string.Join(", ", shown.Select(s => $"{s.Key} {s.Value}")));
            Check($"{with}, hidden: DPS, undress, toys and the 18+ ways of a leash and a carry get a no, the rest as when shown", Requested.All(r => hidden[r.What] == (declined.Contains(r.What) && shown[r.What] != "nothing" ? "no" : shown[r.What])),
                string.Join(", ", hidden.Select(s => $"{s.Key} {s.Value}")));
            h[Switch] = true;
            Check($"{with}: no other setting has been written, and shown again they're answered as before",
                Headless.TextOf(h.Settings) == settings && Answers(h).All(a => a.Value == shown[a.Key]));
        }
    }

    private static void LiveRequests() {
        var h = Wire.Start();
        var start = h.Ipc["GrabbySlappy.Dps.Live.Start"].Answers!;
        var asks = (IList)h.Get("dpsLiveAsks")!;
        Headless.Answer("IFramework.IsInFrameworkUpdateThread", _ => true);
        try {
            string Start(int spot) => (string)start.DynamicInvoke(2, spot, true, true)!;
            Check("another plugin asks for DPS, shown: you're asked", Start(0).Length == 0 && asks.Count == 1, asks.Count);
            h[Switch] = false;
            Check("...hidden meanwhile: that one gets a no, without a question", h.Call("TakeLiveDps", false) == null && asks.Count == 0 && !((IDictionary)h.Get("consentToasts")!).Contains("dpslive"));
            var said = Start(1);
            Check("...hidden: a no at once", said.Contains("don't allow") && asks.Count == 0, said);
        } finally { StandIn.Answers.TryRemove("IFramework.IsInFrameworkUpdateThread", out _); }
    }

    /// <summary>Who's been allowed it stays allowed: that's a permission, and it's in sight.</summary>
    private static void Allowed() {
        foreach(var way in new[] { "the pair's own", "by default" }) {
            var h = Wire.Start();
            if(way == "by default") (h["DefDpsOk"], h["DefUndressOk"]) = (true, true);
            else h["SyncPairs"] = new[] { Headless.New("SyncPair", ("Uid", Wire.PalUid), ("DpsOk", true), ("UndressOk", true)) };
            bool[] May() => [h.Call("DpsAcceptedFor", Pair(h), 0, false) is true, h.Call("ToyOkFrom", Pair(h)) is true, h.Call("RemoteToyAccepted", Wire.PalUid) is true, h.Call("UndressWhitelisted", Wire.PalUid) is true];
            var shown = May();
            h[Switch] = false;
            Check($"allowed for always, {way}: shown and hidden alike", shown.All(m => m) && May().All(m => m), string.Join(' ', May()));
        }
    }

    // ---- what's sent, and what's taken in

    private static void SaidAndHeard() {
        var cases = ((IEnumerable)typeof(Wire).GetMethod("Cases", Headless.Any)!.Invoke(null, null)!).Cast<ITuple>().Select(c => ((string)c[0]!, (Action<Headless>)c[1]!));
        var wrong = new List<string>();
        var count = 0;
        foreach(var (name, put) in cases) {
            string Said(bool shown) {
                var h = Wire.Start();
                put(h);
                h[Switch] = shown;
                using var message = JsonDocument.Parse(Wire.Sent(h));
                // (moments, by their clocks: as Wire.Out has them)
                return Regex.Replace(Regex.Replace(message.RootElement.GetProperty("d").GetRawText(), "\"(pht|duoSent|animSent)\":[\\d.]+", "\"$1\":1"), "(\"rpo\":\\[\\d+,\\d+,\\d,)[\\d.]+", "${1}1");
            }
            count++;
            if(Said(true) is var on && Said(false) is var off && on != off) wrong.Add($"{name}: {on} / {off}");
        }
        Check($"what pairs are told is the same, shown and hidden ({count} cases)", wrong.Count == 0 && count > 50, string.Join("\n       ", wrong.Take(3)));

        string Heard(bool shown) {
            var h = Wire.Start();
            h[Switch] = shown;
            var me = Headless.MyIdent();
            Wire.Hear(h, Wire.PalUid, $"{{\"v\":1,\"h\":[],\"dp\":[\"{me}\",0,0],\"dpm\":[[\"{me}\",0,0]],\"cys\":[[\"{me}\",14,0]],\"ks\":[\"{me}\",5],\"rtr\":[\"{me}\",0,1,0.5,0.5,0.5,0.5,0]," +
                $"\"ll\":[{{\"to\":\"{me}\",\"s\":1,\"n\":0,\"lk\":\"plug/gold/\"}}],\"hsg\":\"{Enum.Parse(Headless.Kind("Gesture")!, "LipV"):D}\"}}");
            var leaves = new Dictionary<string, string>();
            foreach(var f in Show.Fields(Pair(h).GetType(), true)) Show.Leaves(Show.Name(f), f.GetValue(Pair(h)), leaves);
            return string.Join('\n', leaves.Where(l => !l.Value.Contains("At")).Select(l => $"{l.Key}={l.Value}").Order(StringComparer.Ordinal));
        }
        var (seen, unseen) = (Heard(true), Heard(false));
        Check("what's taken in of a pair is the same, shown and hidden", seen == unseen && seen.Contains("14"),
            string.Join(" / ", seen.Split('\n').Except(unseen.Split('\n')).Take(3)));
    }

    // ---- who may ask

    /// <summary>Windows, menus and Consents: nobody who poses, sends or receives.</summary>
    private const string MayAsk = "AdultOptions SettingsBrowser OptionsWindow HonorificPage StatsWindow IntroWindow SettingsWindow DpsPanel QuickBarCatalog LeashWindow ToyWindow Carry CharacterSigns ConsentRules DpsLive";
    private const string MayName = "Settings SettingsCatalog SupportSettings AdultOptions";

    private static void WhoAsks() {
        var source = Path.Combine(Headless.Meta("Here"), "..", "..", "source");
        IEnumerable<string> Files(string pattern) => Directory.GetFiles(source, "*.cs").Where(f => Regex.IsMatch(File.ReadAllText(f), pattern)).Select(f => Path.GetFileNameWithoutExtension(f));
        Same("only windows, menus and Consents ask it", Files(@"AdultOptions\.(?!cs)|\bAdultShown\("), Words(MayAsk));
        Same("...and nobody reads the setting past it", Files(@"\bShowNsfwOptions\b"), Words(MayName));
        // (Carry.cs draws and sends too: there it's asked once, for what can be picked)
        Check("...the carry only for what can be picked", Regex.Matches(File.ReadAllText(Path.Combine(source, "Carry.cs")), "AdultShown").Count == 1);
    }
}
