using System;
using Dalamud.Interface;
using static GrabbySlappy.HonorificPage;

namespace GrabbySlappy;

internal sealed partial class OptionsWindow {
    private enum Page { Favorites, General, Interface, Notifications, Keybinds, Honorific, Grab, Walking, Consent, Undress, DPS, Toys, Sound, Stats, Dependencies, Diagnostics }
    private static readonly (Page Page, string Chapter, string Label, FontAwesomeIcon Icon)[] Pages = {
        (Page.Favorites, "", "Favorites", FontAwesomeIcon.Star),
        (Page.General, "General", "General", FontAwesomeIcon.Cog),
        (Page.Interface, "General", "Interface", FontAwesomeIcon.Desktop),
        (Page.Notifications, "General", "Notifications", FontAwesomeIcon.Bell),
        (Page.Keybinds, "General", "Keybinds", FontAwesomeIcon.Keyboard),
        (Page.Honorific, "General", "Honorific", FontAwesomeIcon.IdBadge),
        (Page.Grab, "Interactions", "Grab", FontAwesomeIcon.HandPointer),
        (Page.Walking, "Interactions", "Walking", FontAwesomeIcon.Walking),
        (Page.Consent, "Interactions", "Consent", FontAwesomeIcon.UserShield),
        (Page.Undress, "Interactions", "Undress", FontAwesomeIcon.Tshirt),
        (Page.DPS, "Advanced", "DPS (18+)", FontAwesomeIcon.Fire),
        (Page.Toys, "Advanced", "Devices", FontAwesomeIcon.Plug),
        (Page.Sound, "System", "Sound", FontAwesomeIcon.VolumeUp),
        (Page.Stats, "System", "Statistics", FontAwesomeIcon.ChartBar),
        (Page.Dependencies, "System", "Dependencies", FontAwesomeIcon.PuzzlePiece),
        (Page.Diagnostics, "System", "Diagnostics", FontAwesomeIcon.Bug),
    };

    // (18+: these pages whole. The options are marked one by one, those on them too: tests/AdultOptions has both lists, what's marked and what
    // never may be. Permissions, DPS on or off and "Stop all toys" stay in sight)
    private static bool NsfwPage(Page page) => page is Page.Undress or Page.DPS or Page.Toys;

    private enum Control { Toggle, Jobs, Huds, Slider, Permission, Touch, Display, Binding, Editor, Colour, Choice }
    private sealed record Option(Page Page, string Group, string Id, string Title, string Description, string Keywords,
        Func<Settings, float>? Read = null, Action<Settings, float>? Write = null, Control Kind = Control.Toggle,
        float Min = 0, float Max = 1, string Format = "", string Tip = "", string Warning = "",
        Func<Settings, string?>? Requires = null, int Detail = -1, KeyList.Row? Key = null, Tint? Colour = null, string[]? Choices = null, Func<Settings, bool>? Shown = null, bool Nsfw = false) {
        internal string Index { get; } = $"{Page} {Group} {Title} {Description} {Keywords} {Tip} {Warning}";
        internal string Heading { get; } = $"{Page}  /  {Group}";
    }

    private delegate ref bool Flag(Settings settings);
    private delegate ref System.Numerics.Vector3 Tint(Settings settings);

    private static Option Binding(KeyList.Row key, string group, string label, string description) =>
        new(Page.Keybinds,group,key.Id,label,description,"keyboard hotkey shortcut mouse",
            c=>key.Field(c),(c,v)=>key.Field(c)=(int)v,Control.Binding,Key:key);

    private static Option Toggle(Page page, string group, string id, string label, string description, string tags, Flag field,
        string tip = "", string warning = "", Func<Settings, string?>? requires = null) =>
        new(page, group, id, label, description, tags, c => field(c) ? 1 : 0, (c,v) => field(c) = v != 0,
            Control.Toggle, Tip: tip, Warning: warning, Requires: requires);

    private static Option PreviewColour(string id, string label, string description, Tint field) =>
        new(Page.Grab, "Preview", id, label, description, "hand preview ghost color hue red blue", Kind: Control.Colour,
            Requires: c => !c.DrawInPicture ? PictureNeeded : c.ShowHandPreview || c.ShowPosePreview ? null : "Enable a hand preview.", Colour: field);

    private const string PictureNeeded = "Enable Draw in the game's picture.";

    private static Option Note(string id, string label, string description, Settings.NoteWays way) =>
        new(Page.Notifications, "Keybind status", id, label, description, "mirror hands hand lock status notes",
            c => (c.StatusNoteWays & way) != 0 ? 1 : 0,
            (c,v) => c.StatusNoteWays = v != 0 ? c.StatusNoteWays | way : c.StatusNoteWays & ~way);

    private const string PermissionTags = "sync pair auto accept allow ask deny block";
    private const string AutoPairsFollow = " For an auto-pair, what's set the same as here isn't kept as a choice of its own: it changes with this.";

    private static Option Permission(string id, string label, string description, Flag allow, Flag deny) =>
        new(Page.Consent, "Default permissions", id, label, description, PermissionTags,
            c => allow(c) ? 0 : deny(c) ? 2 : 1,
            (c,v) => { allow(c) = v == 0; deny(c) = v == 2; },
            Control.Permission,
            Tip: "Allow skips the prompt. Ask shows a request. Deny declines requests automatically. Existing pair permissions still apply." + AutoPairsFollow);

    /// <summary>One nobody's asked about: allowed or not.</summary>
    private static Option Unasked(string id, string label, string description, string tags, Func<Settings, bool> allowed, Action<Settings, bool> allow) =>
        new(Page.Consent, "Default permissions", id, label, description, PermissionTags + " " + tags,
            c => allowed(c) ? 0 : 2, (c,v) => allow(c, v == 0), Control.Touch,
            Tip: description + " There is no request prompt for this." + AutoPairsFollow);

    private static Option Detail(int id, string name, string tags, string warning = "") =>
        new(Page.DPS, "Interaction settings", "dps." + id, name, "",
            DpsSectionResets.TryGetValue(id, out var fields) ? tags + " " + string.Join(" ",fields) : tags,
            Kind: Control.Editor, Detail: id, Warning: warning, Nsfw: true);

    private static string? HeadRequired(Settings c) => c.PovHead ? null : "Enable Hide head in first person.";
    private static string? SoundRequired(Settings c) => c.SoundDps ? null : "Enable DPS sounds.";

    private void FindSettings(string query) {
        matches.Clear();
        if(query.Length == 0) return;
        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        foreach(var option in Catalog)
            if(Matches(option.Index, words)) matches.Add(option);
    }

    private static bool Matches(string index, string[] words) {
        foreach(var word in words)
            if(!index.Contains(word, StringComparison.OrdinalIgnoreCase)) return false;
        return true;
    }

    private static readonly Option EmoteOption = new(Page.Consent, "Default permissions", "PairEmotes", "Pair Emotes",
        "Respond to incoming pair emote invitations.", "signs gestures auto join invite allow ask deny block",
        c => (int)c.PairEmotes, (c,v) => c.PairEmotes = (Settings.EmotePolicy)(int)v, Control.Permission,
        Tip: "Allow joins automatically when your hands are free. Ask shows a request. Deny declines silently. Individual permissions take priority.");

    private static readonly Option AnimOption = new(Page.Consent, "Default permissions", "AnimSync", "Animation Sync",
        "Respond to partner animations others start with you through Plappy.", "plappy pair animation emote dance pose allow ask deny block",
        c => (int)c.AnimSync, (c,v) => c.AnimSync = (Settings.EmotePolicy)(int)v, Control.Permission,
        Tip: "Allow joins automatically, but still asks if that would end an animation you're already in. Ask shows a request. Deny declines silently. Needs the Plappy plugin on both sides. Individual permissions take priority.");

    private static readonly Option[] Catalog = {
        Toggle(Page.General, "Plugin", "Enabled", "Enable plugin", "Turning this off ends interactions and disconnects Sync.", "on off pause", c => ref c.Enabled,
            "Interactions are always disabled in combat and PvP."),
        Toggle(Page.General, "Plugin", "InGpose", "Allow in GPose", "Grab and slap while using Group Pose.", "camera photo", c => ref c.InGpose),
        Toggle(Page.General, "Plugin", "InDuty", "Allow in duties", "Grab and slap outside combat.", "dungeon instance", c => ref c.InDuty,
            "Following by hand or leash is unavailable in duties and PvP."),
        Toggle(Page.General, "Features", "DpsOn", "Dynamic penetration system (18+)", "Enable DPS interactions and display them for pairs.", "dps", c => ref c.DpsOn),
        Toggle(Page.Interface, "Game interface", "ServerInfoBar", "Server info bar", "Show nearby pairs in the game’s server bar.", "dtr online count sync", c => ref c.ServerInfoBar,
            "Click the entry to open or close the main window."),
        Toggle(Page.Interface, "Statuses", "ShowStatuses", "Show pairs' statuses", "Show the status a pair picked over their name.", "nameplate name plate afk status line", c => ref c.ShowStatuses,
            "Your own is always shown. Pick one with the main window's Status button."),
        Toggle(Page.Interface, "Statuses", "ShowAdultStatuses", "Show 18+ statuses", "Show pairs' 18+ statuses too.", "nameplate name plate adult nsfw status line", c => ref c.ShowAdultStatuses,
            "A status is not consent: it changes no permission.", requires: c => c.ShowStatuses ? null : "Enable Show pairs' statuses."),
        Toggle(Page.Interface, "18+ options", "ShowNsfwOptions", "Show 18+ options", "DPS, undressing and toys in the windows and menus.", "adult nsfw sfw hide dps undress toys", c => ref c.ShowNsfwOptions,
            "Off: requests for DPS, undressing, toys, 18+ leashes and being carried upside down are declined too, unless you allow them for that pair. Permissions, questions and stop buttons stay. Others look the same."),
        new(Page.Interface, "Game interface", "RpGameKeyboard", "Minigame keyboard layout",
            "Auto follows Windows. Choose QWERTY (WASD) or AZERTY (ZQSD) to fix the race controls and hints.",
            "keyboard layout minigames kart race keys fight movement qwerty azerty wasd zqsd",
            c => c.RpGameKeyboard is 1 or 2 ? c.RpGameKeyboard : 0, (c,v) => c.RpGameKeyboard = (int)v,
            Control.Choice, Choices: new[] { "Auto", "QWERTY", "AZERTY" }),
        Toggle(Page.Interface, "Game interface", "RpGameHidesHud", "Hide the game's bars while playing", "Health, targets and hot bars are out of the way while you race or sit at a table. Never the chat.", "games hud ui race kart pool poker chess minigame", c => ref c.RpGameHidesHud),
        Toggle(Page.Interface, "First person", "PovHead", "Hide head in first person", "Hide your own head, hair and hat locally.", "pov+ camera", c => ref c.PovHead,
            "Shrinks and lowers the head on your screen only.", "Parts of your head may still be visible with POV+."),
        new(Page.Interface, "First person", "PovHeadSink", "Head offset", "Move the head down in first person.", "camera pov", c=>c.PovHeadSink,(c,v)=>c.PovHeadSink=v,
            Control.Slider,-50,100,"%.0f cm", Requires:HeadRequired),
        new(Page.Interface, "First person", "PovHeadSize", "Head size", "", "camera pov", c=>c.PovHeadSize,(c,v)=>c.PovHeadSize=v,
            Control.Slider,1,100,"%.0f%%", Requires:HeadRequired),
        Toggle(Page.Interface, "RP Props", "RpBubble", "Prop bubble", "A small bubble for whatever you're holding. Click to use it, hover for more, drag to move it, scroll to size it.", "rp drink smoke cigarette button heart", c=>ref c.RpBubble),
        Toggle(Page.Interface, "RP Props", "RpLoose", "Light models", "Props, phone, toys, leashes and liquids. Room for more at once. Turn off if they don't show.", "rp prop model weapon character slot invisible toy leash phone liquid", c=>ref c.RpLoose),
        new(Page.Interface, "RP Props", "RpBubbleScale", "Bubble size", "Or scroll with the mouse on it.", "rp prop", c=>c.RpBubbleScale,(c,v)=>c.RpBubbleScale=v,
            Control.Slider,BubbleLeast,BubbleMost,"%.2fx", Requires:c=>c.RpBubble ? null : "Enable Prop bubble."),
        new(Page.Interface, "RP Props", "RpBubbleOpacity", "Bubble opacity", "", "rp prop transparent", c=>c.RpBubbleOpacity,(c,v)=>c.RpBubbleOpacity=v,
            Control.Slider,.1f,1,"%.2f", Requires:c=>c.RpBubble ? null : "Enable Prop bubble."),
        Toggle(Page.Notifications, "Chat", "ChatMuted", "Mute chat messages", "Hide plugin messages except command help.", "quiet silence", c=>ref c.ChatMuted),
        Note("NotesScreen","On-screen notes","Show Hand Lock and Mirror Hands over the game.",Settings.NoteWays.OnScreen),
        Toggle(Page.Notifications,"Keybind status","NotesLocked","Lock position","Keep notes in place.", "move drag",c=>ref c.NotesLocked,
            requires:c=>(c.StatusNoteWays & Settings.NoteWays.OnScreen)!=0 ? null : "Enable on-screen notes."),
        Note("NotesToast","Dalamud toast","Show active modes in notifications.",Settings.NoteWays.Toast),
        Note("NotesBar","Server info bar","Click the L or M icon to toggle that mode.",Settings.NoteWays.InfoBar),
        Toggle(Page.Notifications,"Keybind status","HideLockNote","Hide Hand Lock status","", "keybind note",c=>ref c.HideLockNote),
        Toggle(Page.Notifications,"Keybind status","HideMirrorNote","Hide Mirror Hands status","", "keybind note",c=>ref c.HideMirrorNote),
        new(Page.Keybinds,"Availability","Keys","Jobs","Choose which jobs can use shortcuts.", "hotkeys jobs conditions", Kind:Control.Jobs),
        new(Page.Keybinds,"Availability","KeybindHuds","HUD layouts","No selection allows every layout.", "hotkeys conditions hud", c=>c.KeybindHuds,(c,v)=>c.KeybindHuds=(int)v,Control.Huds),
        Toggle(Page.Keybinds,"Availability","KeybindNoWeapon","Require a sheathed weapon","Disable shortcuts when your weapon is drawn.","hotkeys",c=>ref c.KeybindNoWeapon),
        Toggle(Page.Keybinds,"Availability","OverrideGameKeybinds","Override game keybinds","Keep assigned keys from triggering game actions.","modifier conflict shortcuts",c=>ref c.OverrideGameKeybinds,KeyConditions.OverrideGameKeybindsTip),
        Binding(KeyList.LeftHand,"Hands","Left hand","Use with the grab key."),
        Binding(KeyList.RightHand,"Hands","Right hand","Use with the grab key."),
        Binding(KeyList.Slide,"Hands","Slide","Move your hand or mouth along the skin."),
        Binding(KeyList.Grab,"Hands","Grab or slap","Hold and click to slap. Keep holding to grab."),
        Binding(KeyList.Group,"Hands","Group grab","Grab both sides at once."),
        Binding(KeyList.HandLock,"Hands","Hand lock","Keep holding after releasing the mouse."),
        Binding(KeyList.UpDownMirror,"Hands","Mirror hands","Move both hands in opposite directions."),
        Binding(KeyList.LetGo,"Hands","Let go of all","Release all holds."),
        Binding(KeyList.Kiss,"Body","Kiss","Use with the left hand button."),
        Toggle(Page.Keybinds,"Body","KissToggle","Toggle kiss","Press again to stop instead of holding the key.","",c=>ref c.KissToggle),
        Binding(KeyList.LipKiss,"Body","Target lip kiss","Kiss your target or the nearest player."),
        Toggle(Page.Keybinds,"Body","LipKissToggle","Toggle lip kiss","Press again to stop instead of holding the key.","",c=>ref c.LipKissToggle),
        Binding(KeyList.Hug,"Body","Hug","Hug your target."),
        Binding(KeyList.Crouch,"Body","Crouch","Use with the scroll wheel."),
        Binding(KeyList.Undress,"Body","Undress","Use while grabbing clothing.") with { Nsfw = true },
        Binding(KeyList.HoldHands,"Together","Hold hands","Hold with your target or a nearby allowed pair."),
        Binding(KeyList.Carry,"Together","Carry","Pick up or put down your target."),
        Binding(KeyList.TailDrag,"Together","Drag by tail","Use with a target."),
        Binding(KeyList.Leash,"Together","Leash","Open the leash menu."),
        Binding(KeyList.Climax,"DPS","Climax","") with { Nsfw = true },
        Binding(KeyList.Cum,"DPS","Cum","") with { Nsfw = true },
        Binding(KeyList.CumAim,"DPS","Aimed cum","") with { Nsfw = true },
        Binding(KeyList.Milk,"DPS","Milk","Requires milk to be enabled in Liquids.") with { Nsfw = true },
        Binding(KeyList.ToyMotion,"DPS","Toy motion","Move a held toy in and out of the nearest spot.") with { Nsfw = true },
        Binding(KeyList.PhoneAim,"Other","Aim selfie camera","Hold to aim. Tap to face yourself."),
        Binding(KeyList.ToysStop,"Other","Stop all devices","Stops all toys and devices and disconnects them."),
        Toggle(Page.Grab,"Preview","DrawInPicture","Draw in the game's picture","Hand previews, smoke, pours and the drunk or high screen. Turn it off if the game crashes with them.", "overlay gpu graphics card crash ghost smoke pour drunk high directx",c=>ref c.DrawInPicture,
            tip:"Off, or with both previews off: hands on objects and props you put down go by the game's collision, which is less exact."),
        Toggle(Page.Grab,"Preview","ShowHandPreview","Hand preview for grabs","Shows where your hand would land while you aim a grab or slap.", "ghost hover slap gpu graphics card",c=>ref c.ShowHandPreview,
            warning:"Higher performance cost. Still in development.",requires:c=>!c.DrawInPicture ? PictureNeeded : c.UseHands ? null : "Enable Grab with hands."),
        Toggle(Page.Grab,"Preview","ShowPosePreview","Hand preview for pose adjust","Highlights a sign or toy hand on hover so you can drag it. When off, shows a circle instead.", "ghost hover sign toy hand handle circle edit pose gpu",c=>ref c.ShowPosePreview,
            warning:"Still in development.",requires:c=>c.DrawInPicture ? null : PictureNeeded),
        PreviewColour("HandPreviewColor","Preview color","",c=>ref c.HandPreviewColor),
        PreviewColour("HandPreviewFarColor","Out of reach color","The preview pulses in this color.",c=>ref c.HandPreviewFarColor),
        Toggle(Page.Grab,"Movement","GrabCrouchOn","Crouch to reach","Crouch or kneel when a grab is out of reach.", "kneel",c=>ref c.GrabCrouchOn,warning:"Experimental. Your character may step closer."),
        Toggle(Page.Grab,"Movement","KissCrouch","Crouch to kiss","Adjust your height to reach a kiss.", "kneel",c=>ref c.KissCrouch),
        Toggle(Page.Grab,"Movement","GrabObjects","Hands on objects","Grab walls, tables and other things around you. Crouch key + scroll wheel: bend over it. Hover your feet or knees there to pose your legs.", "surface wall table furniture lean touch rail",c=>ref c.GrabObjects),
        Toggle(Page.Grab,"Movement","GrabApproach","Walk into reach","Move closer to a target you cannot reach.", "approach",c=>ref c.GrabApproach),
        Toggle(Page.Grab,"Movement","GrabTwist","Turn toward target","Face the point you are grabbing.", "rotation twist",c=>ref c.GrabTwist),
        Toggle(Page.Grab,"Body fit","MeasuredSpots","Fit to each body","Adjusts grabs, clamps, and DPS positions to match each character's modded body shape.", "measured spots dps pussy butthole anus breasts butt shaft tail ears ape",c=>ref c.MeasuredSpots,
            "Custom DPS spot positions are kept. Default positions are used until a body is measured."),
        Toggle(Page.Grab,"Hair","HairOff","Prevent hair pulling","Redirect grabs to your head.", "ignore hair",c=>ref c.HairOff),
        Toggle(Page.Walking,"Hand holding","DelayedFollowing","Delay following","Start, turn and stop slightly after your partner.", "random walking",c=>ref c.DelayedFollowing,
            "The delay varies slightly. Only your character is affected.", "Experimental. Works with hand holding only, not leashes."),
        new(Page.Walking,"Hand holding","DelayedFollowSeconds","Follow delay","", "late",c=>c.DelayedFollowSeconds,(c,v)=>c.DelayedFollowSeconds=v,
            Control.Slider,0.05f,1,"%.2f s", Requires:c=>c.DelayedFollowing ? null : "Enable Delay following."),
        new(Page.Consent,"Requests","ConsentNotifications","Permission requests","Closing a toast declines the request.", "notifications toast centered window popup",
            c=>(int)c.ConsentNotifications,(c,v)=>c.ConsentNotifications=(Settings.ConsentDisplay)(int)v,Control.Display),
        Permission("Hands","Hands","Hold hands and walk together.",c=>ref c.DefHandsOk,c=>ref c.AutoDenyHands),
        Permission("Leash","Leash","Follow another player on a leash.",c=>ref c.DefLeashOk,c=>ref c.AutoDenyLeash),
        Permission("Carry","Carry","Be carried or dragged by the tail.",c=>ref c.DefCarryOk,c=>ref c.AutoDenyCarry),
        Permission("Kiss","Kiss","Receive kisses.",c=>ref c.DefKissOk,c=>ref c.AutoDenyKiss),
        Permission("Undress","Undress","Remove clothing through Glamourer.",c=>ref c.DefUndressOk,c=>ref c.AutoDenyUndress),
        Permission("DPS","DPS","Start a DPS interaction.",c=>ref c.DefDpsOk,c=>ref c.AutoDenyDps),
        EmoteOption,
        AnimOption,
        Unasked("Touch","Touch","Receive grabs and slaps.","hands",c=>c.DefTouchOk,(c,v)=>c.DefTouchOk=v),
        Unasked("Throws","Thrown items","Get hit by things others throw.","props throw knock back",c=>c.DefThrows,(c,v)=>c.DefThrows=v),
        Unasked("Fluids","18+ fluids","Others' fluids can land on you.","nsfw adult cum effects vfx",c=>c.DefFluids,(c,v)=>c.DefFluids=v),
        Toggle(Page.Undress,"Clothing","PartialUndress","Partial undressing","Hide just the part under the hand.", "glamourer mod",c=>ref c.PartialUndress,
            warning:"Requires a matching option in your clothing mod.") with { Nsfw = true },
        new(Page.Undress,"Layers","Layers","Clothing layers","","underwear naked layer item dye glamourer",Kind:Control.Editor,Nsfw:true),
        Toggle(Page.DPS,"Behavior","AutoAlign","Auto align","Align partners when giving or receiving.", "simpleheels",c=>ref c.AutoAlign,
            "Uses SimpleHeels and restarts the animations together.") with { Nsfw = true },
        Toggle(Page.DPS,"Behavior","DpsAutoOpen","Open DPS automatically","Show the DPS window when an interaction starts.", "window",c=>ref c.DpsAutoOpen) with { Nsfw = true },
        new(Page.DPS,"Behavior","DpsRestHands","Rest hands on partner","Where your free hands go during DPS.","hips thighs butt breasts hold arms",
            c=>Math.Clamp(c.DpsRestHands,0,RestingHands.DpsRestNames.Length-1),(c,v)=>c.DpsRestHands=(int)v,Control.Choice,
            Tip:"Each hand rests on its nearest side. Manually removing a hand keeps it off until DPS ends.",Warning:"Experimental.",
            Requires:c=>c.MeasuredSpots ? null : "Enable Fit to each body under Grab.",Choices:RestingHands.DpsRestNames,Nsfw:true),
        new(Page.DPS,"Setup","Setup","DPS configurations","Adjust positions and test alignment.","presets gpose give receive poses group spots",Kind:Control.Editor,Nsfw:true),
        Detail(0,"Hands","stroke finger tapping motion speed offset thumb grip thickness left right"),
        Detail(3,"Jiggle","physics reactions strength"),
        Detail(4,"Bulge","belly depth"),
        Detail(5,"Blowjob","oral jaw mouth throat"),
        Detail(16,"Titjob","chest breasts"),
        Detail(15,"Licking","rimjob"),
        Detail(6,"Anus","opening gape"),
        Detail(7,"Pussy","opening gape"),
        Detail(8,"Facial expressions","face reactions"),
        Detail(10,"Knot","lock","Experimental. Behavior may change."),
        Detail(14,"Climax","heart sequence"),
        Detail(18,"Liquids","milk squirt"),
        Detail(12,"Cum","drip test"),
        Detail(13,"Penis","shaft cage chastity soft customize+ spacing"),
        Detail(11,"Dangling limbs","dangle"),
        Detail(17,"Sounds","audio volume moan echo impact slap gag distance range pitch voice mute"),
        new(Page.Toys,"Devices","Devices","Device connection and routing","Requires Intiface Central running locally.", "toys vibrator intiface address server connect remote maximum intensity vibration strength depth slaps impact",Kind:Control.Editor,Nsfw:true),
        Toggle(Page.Sound,"Effects","SoundLeash","Leash and chain","", "audio mute",c=>ref c.SoundLeash),
        Toggle(Page.Sound,"Effects","SoundSlaps","Slaps","", "audio mute",c=>ref c.SoundSlaps),
        Toggle(Page.Sound,"Effects","RpSounds","RP Props","Lighters, bottles opened, drinks poured, bites, balls and darts.", "smoke lighter cigarette bottle can pour bite vape straw dart ball glass rp audio mute",c=>ref c.RpSounds),
        Toggle(Page.Sound,"Effects","SoundKiss","Kisses","", "audio mute",c=>ref c.SoundKiss),
        Toggle(Page.Sound,"Effects","SoundDps","DPS sounds","Play interaction sounds.", "audio mute moan impacts",c=>ref c.SoundDps) with { Nsfw = true },
        Toggle(Page.Sound,"Effects","SoundDpsOthers","Other pairs","Hear nearby DPS interactions outside your own scene.", "audio mute",c=>ref c.SoundDpsOthers,requires:SoundRequired) with { Nsfw = true },
        new(Page.Sound,"Playback","SoundVolume","Volume","Relative to the game’s sound effects volume.", "audio mute",c=>c.SoundVolume*100,(c,v)=>c.SoundVolume=v/100,
            Control.Slider,0,200,"%.0f%%",Tip:"When the game mutes background audio, the plugin does too."),
        new(Page.Sound,"Playback","SoundDistance","Hearing distance","Sounds fade with distance from the camera.", "audio range",c=>c.SoundDistance,(c,v)=>c.SoundDistance=v,
            Control.Slider,5,35,"%.0f m"),
        new(Page.Sound,"DPS","Effects","DPS sound settings","","audio volume moan impact echo mouth",Kind:Control.Editor,Requires:SoundRequired,Nsfw:true),
        Toggle(Page.Stats,"Tracking","StatsOn","Track statistics","Keep counts locally on this computer.", "history counters stats",c=>ref c.StatsOn,
            "Turning this off stops counting and keeps your existing statistics."),
        new(Page.Stats,"Activity","Stats","Interaction counts","","history counters reset stats statistics sfw nsfw",Kind:Control.Editor),
        Toggle(Page.Honorific,"Title","HonorificOn","Show stats as your title","Honorific shows the stats you pick on your nameplate.", "honorific nameplate stats statistics counter",c=>ref c.HonorificOn,
            "", "Everyone synced with you can see it, by any sync plugin, even without Slappy & Grabby. It takes the place of your own Honorific title while it shows."),
        new(Page.Honorific,"Title","HonorificAlways","When to show","Always gives each stat 10 seconds in turn.","honorific title trigger always rotate counter",c=>c.HonorificAlways ? 1 : 0,(c,v)=>c.HonorificAlways=v!=0,
            Control.Choice,Requires:TitleRequired,Choices:new[]{"When a count goes up","Always, one after another"}),
        new(Page.Honorific,"Title","HonorificSeconds","Show for","Counted from the last time it went up.","honorific title trigger seconds time duration",c=>c.HonorificSeconds,(c,v)=>c.HonorificSeconds=(int)MathF.Round(v),
            Control.Slider,1,5,"%.0f s",Requires:TitleRequired,Tip:"Very short titles may not reach your pairs in time.",Shown:c=>!c.HonorificAlways),
        new(Page.Honorific,"Title","HonorificStats","Stats and messages","Turn on the ones you want, each with its own message.","honorific nameplate stats statistics counter text",Kind:Control.Editor,Requires:TitleRequired),
        new(Page.Honorific,"Style","HonorificUnder","Position","","honorific title nameplate prefix suffix",c=>c.HonorificUnder ? 1 : 0,(c,v)=>c.HonorificUnder=v!=0,
            Control.Choice,Requires:TitleRequired,Choices:new[]{"Over your name","Under your name"}),
        Toggle(Page.Honorific,"Style","HonorificColourOn","Custom text colour","Off, the title has the game's own colour.", "honorific title nameplate color",c=>ref c.HonorificColourOn,requires:TitleRequired),
        new(Page.Honorific,"Style","HonorificColour","Text colour","","honorific title nameplate color",Kind:Control.Colour,Requires:TitleRequired,Colour:c=>ref c.HonorificColour,
            Shown:c=>c.HonorificColourOn),
        new(Page.Honorific,"Style","HonorificGlowKind","Glow","","honorific title nameplate outline gradient rainbow",c=>c.HonorificGlowKind,(c,v)=>c.HonorificGlowKind=(int)v,
            Control.Choice,Requires:TitleRequired,Choices:new[]{"None","One colour","Gradient"}),
        Toggle(Page.Honorific,"Style","HonorificSupporter","Honorific supporter","Gradients are for those who support Honorific's author on Ko-fi, as in Honorific itself.", "gradient rainbow kofi",c=>ref c.HonorificSupporter,
            requires:TitleRequired) with { Shown = ShowsGradient },
        new(Page.Honorific,"Style","HonorificGradient","Gradient","","honorific title glow rainbow pride two colours",c=>c.HonorificGradient+1,(c,v)=>c.HonorificGradient=(int)v-1,
            Control.Choice,Requires:GradientRequired,Choices:StatTitle.GradientNames,Shown:ShowsGradient),
        new(Page.Honorific,"Style","HonorificMotion","Animation","","honorific title glow gradient wave pulse static",c=>c.HonorificMotion,(c,v)=>c.HonorificMotion=(int)v,
            Control.Choice,Requires:GradientRequired,Choices:StatTitle.Motions,Shown:ShowsGradient),
        new(Page.Honorific,"Style","HonorificGlow","Glow colour","","honorific title nameplate outline color",Kind:Control.Colour,Requires:TitleRequired,Colour:c=>ref c.HonorificGlow,
            Shown:c=>c.HonorificGlowKind==GlowOne || ShowsTwoColours(c)),
        new(Page.Honorific,"Style","HonorificGlow2","Second glow colour","","honorific title nameplate outline color gradient",Kind:Control.Colour,Requires:GradientRequired,Colour:c=>ref c.HonorificGlow2,
            Shown:ShowsTwoColours),
        new(Page.Dependencies,"Other plugins","Dependencies","Plugins Slappy works with","All are optional. Without a plugin, only its features are unavailable.",
            "installed plappy penumbra glamourer customize+ simple heels simpleheels honorific",Kind:Control.Editor),
        new(Page.Diagnostics,"Support","SupportLog","Support log","What Slappy did in your last three sessions, for a bug report.",
            "diagnostics crash bug report error file folder save send debug",Kind:Control.Editor),
    };
}
