using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;

namespace GrabbySlappy;

internal static class HeartArt {
    // (each picture made ahead at several sizes - the one nearest above what's drawn used: shrunk on the fly a lot, glass
    // highlights turn to grit; and where each picture's drawing sits off its middle - put back in it)
    private static readonly int[] HeartSizes = { 32, 48, 64, 96, 128, 192, 256, 384 };
    private static readonly System.Collections.Generic.Dictionary<string, (int Most, Vector2 Off)> HeartPictures = new() {
        ["heart_base"] = (384, new(0f, -0.01f)), ["heart"] = (384, Vector2.Zero),
        ["cum_base"] = (192, new(0f, -0.007f)), ["cum"] = (192, new(0.012f, -0.01f)),
        ["settings_base"] = (192, new(0f, -0.007f)), ["settings"] = (192, new(0f, -0.007f)),
        ["clean_base"] = (192, new(0f, -0.011f)), ["clean"] = (192, new(0f, -0.004f)),
        ["push_base"] = (192, new(0f, -0.007f)), ["push"] = (192, Vector2.Zero),
        ["pill"] = (256, Vector2.Zero),
    };

    internal static ISharedImmediateTexture HeartTexture(string name, float drawn) {
        var most = HeartPictures.TryGetValue(name, out var p) ? p.Most : 192;
        var pick = most;
        foreach(var size in HeartSizes) if(size >= drawn && size <= most) { pick = size; break; }
        return Textures.GetFromManifestResource(typeof(HeartArt).Assembly, $"GrabbySlappy.Ui.{name}_{pick}.png");
    }

    internal static void Image(ImDrawListPtr draw, string name, Vector2 centre, float size, float alpha) => Image(draw, name, centre, size, alpha, Vector3.One);

    internal static void Image(ImDrawListPtr draw, string name, Vector2 centre, float size, float alpha, Vector3 tint) {
        var picture = HeartTexture(name, size).GetWrapOrEmpty().Handle;
        // (its drawing put in the middle - and on whole pixels: half a pixel off, it blurs)
        var off = HeartPictures.TryGetValue(name, out var p) ? p.Off : Vector2.Zero;
        var min = centre - new Vector2(size / 2) - off * size;
        min = new Vector2(MathF.Round(min.X), MathF.Round(min.Y));
        var px = MathF.Round(size);
        draw.AddImage(picture, min, min + new Vector2(px), Vector2.Zero, Vector2.One, ImGui.GetColorU32(new Vector4(tint.X, tint.Y, tint.Z, alpha)));
    }
}

// The climax heart: a big glass button with a heart in it - the heart grows as you hover it, beats while it's going.
// Click: in a DPS, it's built up to by everyone in it, and you come - each of the others by their own heart (then a 15
// second wait, a ring round it as it passes); stroking yourself, you come. The mouse wheel over it: the DPS speed.
// Hovering it, four little buttons slide out of it - Cum (at once: no
// speeding up, just more of it in your face and voice), Settings (the DPS window), Clean up, Push out; the last two
// greyed till there's something for them - and Clean up out by itself the moment you've cum on you. Their names show
// as you hover each. Drag the heart to move it; its size in the Cum settings.
internal sealed class ClimaxHearts(Settings config, ActorSettings actorSettings, Scene scene, Climaxes climaxes, SharedClimax sharedClimax,
    Shafts shafts, ShaftTips shaftTips, ShaftOpening opening, ShaftTipPick shaftTipPick, StandIns standIns, FloorDebug floorDebug, BodyView bodyView,
    DpsSpeeds dpsSpeeds, DpsCommands dpsCommands, Names names, PenisModes penisModes, HoleSpots holeSpots, ToyPosing toyPosing,
    KeptFluid keptFluid, Shots shots, Drips drips, Jets jets, Flood flood, CumAim cumAim, CumGroup cumGroup, ClimaxHearts.Controls controls) {
    internal sealed record Controls(Func<nint> HandsActor, Func<bool> ActorControlOn, Func<nint, bool> FingeredInWords,
        Func<bool> GrabbingTits, Func<nint> GrabTitsOf, Func<double> GrabTitsHeartT, Func<bool> GrabTitsClimax, Func<nint, bool> GrabbedTitsNow,
        Action Save, Action<float> SetSpeed, Action<string, int> HeartBindPopup, Action CountClimax,
        Func<double> SequenceAt, Func<bool> SequenceJoinable, Func<double> SequenceBuild, Action<nint, bool> SequenceStart);

    private bool SequenceOn => controls.SequenceAt() >= 0;
    private bool SequenceYours => SequenceOn && sharedClimax.Yours;

    private bool heartDragged;

    /// <summary>Every frame (UI): the heart while you stroke yourself (or it's going) - and, asked for, a marker at the tip.</summary>
    internal void UpdateClimax() {
        shafts.SoftNearbyUpdate(standIns);
        shaftTips.UpdateTipFixes();
        floorDebug.Draw();
        bodyView.Draw();
        if(!config.Enabled || SelfLalafell || SelfActor() is not { } self) {
            // (not played for you: let go of - not piling up, and all played at once later)
            climaxes.ForgetQueued();
            HeartClear();
            return;
        }
        // (the marker: only while the DPS window's open on the Penis dropdown)
        if(shaftTipPick.SettingsSeen) shaftTipPick.DrawClickedTip();
        // (an actor's settings shown: on the actor, as it has it set)
        if(actorSettings.Editing.CumShowTip && shaftTipPick.SettingsSeen && opening.PenisTipWorld(actorSettings.EditingAnActor ? actorSettings.EditedActor : self.Address, false, out var tip, out var tipDir)) {
            var draw = ImGui.GetForegroundDrawList();
            if(GameGui.WorldToScreen(tip, out var screen)) {
                draw.AddCircleFilled(screen, 5f * UiScale, 0xFFB469FF, 16);
                draw.AddCircle(screen, 8f * UiScale, 0xFFFFFFFF, 20, 1.5f);
                if(GameGui.WorldToScreen(tip + tipDir * 0.06f, out var ahead)) draw.AddLine(screen, ahead, 0xFFB469FF, 2f);
            }
        }
        climaxes.UpdateOthers(self.Address);
        TakeHeartsPressed();
        var inDps = dpsSpeeds.Group().Count > 0;
        HeartWait(clock.Elapsed.TotalSeconds);
        if(heartPressed != 0) HeartPressesRun(self.Address, inDps);   // (pressed over IPC - IpcLive.cs)
        var going = HeartGoing(inDps);
        // (GPose with any fluid about: the heart out - its Clean up there for all of it)
        var gposeFluid = GposeFluid || drips.GposeActorFilled(HeartGposeActor());   // (or the actor targeted there's full)
        // (an actor of yours controlled - Actor Controls: the heart out, its own)
        var controlling = controls.ActorControlOn();
        heartCan = Environment.TickCount64 - heartAskedAt < HeartAskedFor ? HeartCan(self.Address, inDps, idle: !going && !controlling) : 0;
        // (...out of GPose only: there, posing as another actor doesn't bring it up - the DPS window's heart button does)
        var bringsUp = controlling && !Client.IsGPosing;
        if(!going && !HeartForced && !gposeFluid && !bringsUp) return;
        // (hidden with the game's own UI; /slappy climax or a heart button: shown even with the Climax UI off)
        if((!GameGui.GameUiHidden || !config.HeartHideWithUi) && (config.ClimaxUi || HeartForced || gposeFluid || bringsUp)) DrawClimaxHeart(self.Address, inDps, idle: !going && !controlling);
    }

    /// <summary>The heart pressed by pairs in a DPS since the last frame: it's their climax. In one with you, its sequence
    /// plays here as there, so the two stay in step - you come by your own heart only, whichever version they have.</summary>
    private void TakeHeartsPressed() {
        while(climaxes.TakeHeart(out var asker))
            if(asker.Owner != 0 && dpsSpeeds.Group().Contains(asker.Owner) && !SequenceOn) {
                Log.Event("climax", "someone in the chain pressed the heart - the sequence");
                controls.SequenceStart(asker.Owner, false);
                climaxes.SendHeart();   // (passed on: for whoever's in the chain with you but not paired with them it plays too - already going, it's not taken again)
            }
            // (a DPS near you that you're not in: theirs played here as they play it - not passed on, nobody here comes)
            else if(asker.Owner != 0 && !SequenceOn && !Client.IsGPosing && dpsSpeeds.Group().Count == 0 && DpsSpeeds.ChainOf(scene, asker.Owner, withSelf: false).Count > 0
                    && !FarAway(asker.Owner, Kissing.ShownWithin * 2)) {
                Log.Event("climax", $"{names.Who(asker.Owner)} pressed the heart near you - their sequence played here");
                controls.SequenceStart(asker.Owner, true);
            }
    }

    /// <summary>In a DPS, your big heart would do something now: start the sequence, or have you come with a pair's.</summary>
    private bool HeartInDpsCan(double now) => !climaxes.ClimaxOn && now >= sharedClimax.ReadyAt && (!SequenceOn || controls.SequenceJoinable());

    /// <summary>Your big heart pressed in a DPS.</summary>
    private void HeartInDps() {
        if(SequenceOn) { sharedClimax.Join(); controls.CountClimax(); }   // (a pair's plays already, there too: nothing to send)
        else { controls.SequenceStart(0, false); climaxes.SendHeart(); }
    }

    private float heartOpen;                // (the little buttons: 0 in, 1 out)
    private float heartAllOpen; private bool heartAllOver; private double heartAllKeep;   // (Clean all: out beside Clean up while that's hovered)
    private float heartAimOpen; private bool heartAimOver, heartMilkOver; private double heartAimKeep;   // (the aimed Cum's button: out beside Cum while that's hovered)
    private bool heartArmed;                // (the heart's been hovered and the mouse hasn't left round it since: the buttons out)
    private float heartGrow;                // (the heart itself, hovered: 0 - 1)
    private int heartBindAsked, heartBindShown = 19, heartBindDrawnFrame = -10;   // (right-clicked: the heart 19, Cum 20, Aimed cum 21; the popup last drawn: the UI's frame number)
    private int cleanSyncCount;              // (you cleaned yourself: counted - the others' plugins clean you too)

    internal void BindingDrawn() => heartBindDrawnFrame = ImGui.GetFrameCount();
    internal bool BindingOpen => ImGui.GetFrameCount() - heartBindDrawnFrame <= 1;

    /// <summary>(UI) the heart and its buttons - drawn while you stroke yourself, are in a DPS, or it's going.</summary>
    // (/slappy climax, the heart buttons: the heart out even with nothing going - greyed, just Cum and Clean up on it)
    internal bool HeartForced { get; private set; }
    internal void HeartForce(bool show) => HeartForced = show;
    internal void HeartToggle() => HeartForce(!HeartForced);

    /// <summary>GPose, and fluid about - lying anywhere, on anyone, or still flying.</summary>
    private bool GposeFluid => Client.IsGPosing && (keptFluid.Count > 0 || clock.Elapsed.TotalSeconds < shots.Until);

    private void DrawClimaxHeart(nint me, bool inDps, bool idle = false) {
        var now = clock.Elapsed.TotalSeconds;
        var scale = UiScale * Math.Clamp(config.HeartScale, 0.5f, 2f);
        var heart = 96f * scale;          // (the big button)
        var small = 40f * scale;          // (the little ones)
        var reach = heart * 0.72f;        // (how far out the little ones sit - corner to corner)
        var pad = reach + small;          // (room round the heart for them)
        var view = ImGui.GetMainViewport();
        if(config.HeartAt.X < 0 || config.HeartAt.Y < 0) config.HeartAt = view.Size * new Vector2(0.62f, 0.55f);
        config.HeartAt = Vector2.Clamp(config.HeartAt, new Vector2(pad - heart / 2), view.Size - new Vector2(pad + heart / 2));
        var windowSize = new Vector2(pad * 2 + heart * 0.2f, pad * 2 + heart * 0.2f);
        ImGui.SetNextWindowPos(view.Pos + config.HeartAt + new Vector2(heart / 2) - windowSize / 2, ImGuiCond.Always);
        ImGui.SetNextWindowSize(windowSize, ImGuiCond.Always);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);
        ImGui.PushStyleVar(ImGuiStyleVar.Alpha, Math.Clamp(config.HeartOpacity, 0.1f, 1f));   // (the Climax UI's opacity - its pictures and words)
        const ImGuiWindowFlags flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings |
            ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse;
        if(ImGui.Begin("##slappyclimaxheart", flags)) {
            var origin = ImGui.GetWindowPos();
            var centre = origin + windowSize / 2;
            var draw = ImGui.GetWindowDrawList();
            var mouse = ImGui.GetMousePos();
            var dt = MathF.Min(ImGui.GetIO().DeltaTime, 0.1f);
            // (the little buttons: out once the heart itself is hovered - and kept out while the mouse goes on from it to
            // them; away from round the heart, they go back in. Coming at them from outside doesn't bring them out)
            var windowHovered = ImGui.IsWindowHovered(ImGuiHoveredFlags.AllowWhenBlockedByActiveItem);
            var onHeart = windowHovered && Vector2.Distance(mouse, centre) < heart * 0.45f;
            var near = windowHovered && Vector2.Distance(mouse, centre) < pad + small * (heartAimOpen > 0.5f || heartAllOpen > 0.5f ? 0.7f : 0.2f);
            heartArmed = onHeart || (heartArmed && near);
            heartOpen += ((heartArmed ? 1f : 0f) - heartOpen) * (1f - MathF.Exp(-dt * 12f));
            // the heart
            ImGui.SetCursorScreenPos(centre - new Vector2(heart / 2));
            ImGui.InvisibleButton("##climaxheart", new Vector2(heart));
            if(ImGui.IsItemClicked(ImGuiMouseButton.Right)) heartBindAsked = 19;
            var hovered = ImGui.IsItemHovered();
            heartGrow += ((hovered ? 1f : 0f) - heartGrow) * (1f - MathF.Exp(-dt * 14f));
            if(ImGui.IsItemActive() && ImGui.IsMouseDragging(ImGuiMouseButton.Left, 4f)) {
                heartDragged = true;
                config.HeartAt += ImGui.GetIO().MouseDelta;
            }
            var build = controls.SequenceBuild();
            var sinceStart = now - controls.SequenceAt();
            var building = SequenceYours && sinceStart < build;
            var theirs = inDps && SequenceOn && !SequenceYours && !controls.SequenceJoinable();   // (a pair's, past its peak: yours after it)
            var cooling = inDps && now < sharedClimax.ReadyAt;
            var playing = SequenceOn || climaxes.ClimaxOn;
            if(ImGui.IsItemDeactivated()) {
                if(heartDragged) controls.Save();
                else if(idle) { }   // (nothing going: greyed - its buttons only)
                else HeartClimax(inDps, now);
                heartDragged = false;
            }
            // (the wheel over it: the DPS speed)
            if(hovered && inDps && ImGui.GetIO().MouseWheel != 0) {
                controls.SetSpeed(MathF.Round((config.DpsSpeed + ImGui.GetIO().MouseWheel * 0.05f) * 20f) / 20f);
            }
            var titsT = controls.GrabTitsHeartT();   // (your hands on someone else's breasts, the heart pressed: theirs - shown as your own would be)
            var beating = climaxes.ClimaxOn || SequenceYours || climaxes.SoloSeqOn || titsT >= 0;
            var beat = beating ? 1f + 0.09f * MathF.Max(0f, MathF.Sin((float)climaxes.SinceShot(now) * 12f)) : 1f;
            Image(draw, "heart_base", centre, heart, 1f);
            // (an actor of yours controlled - Actor Controls: the heart's its own - orange, and saying so)
            var controlled = controls.ActorControlOn();
            Image(draw, "heart", centre, heart * (0.82f + 0.12f * heartGrow) * beat, cooling || theirs || idle || titsT >= SoloBuild ? 0.55f : 1f, controlled ? new Vector3(1f, 0.62f, 0.2f) : Vector3.One);
            if(controlled) {
                var font = ImGui.GetFont();
                var size = MathF.Max(10f, heart * 0.135f);
                var ratio = size / MathF.Max(ImGui.GetFontSize(), 1f);
                var line = 0;
                foreach(var word in new[] { "ACTOR", "CONTROL" }) {
                    var wide = ImGui.CalcTextSize(word).X * ratio;
                    var at = new Vector2(MathF.Round(centre.X - wide / 2), MathF.Round(centre.Y - size * 1.15f + line * size * 1.05f));
                    draw.AddText(font, size, at + new Vector2(1, 1), 0xC0000000, word);
                    draw.AddText(font, size, at, 0xFFFFFFFF, word);
                    line++;
                }
            }
            // (the wait after a group climax: a ring going round as it passes)
            var soloToCome = climaxes.SoloSeqToCome;
            if(soloToCome < 0f && titsT >= 0 && titsT < SoloBuild) soloToCome = 1f - (float)(titsT / SoloBuild);
            if(titsT >= SoloBuild && !cooling) {
                var left = (float)(1.0 - (titsT - SoloBuild) / Math.Max(SoloLength - SoloBuild, 0.1));
                draw.PathArcTo(centre, heart * 0.52f, -MathF.PI / 2, -MathF.PI / 2 + MathF.Tau * left, 48);
                draw.PathStroke(ImGui.GetColorU32(new Vector4(1f, 0.55f, 0.8f, 0.9f)), ImDrawFlags.None, 3f * scale);
            }
            if(building || soloToCome >= 0f) {
                // (pressed: a white ring running out as it builds - gone, you come)
                var toCome = soloToCome >= 0f ? soloToCome : (float)Math.Clamp(1.0 - sinceStart / Math.Max(build, 0.1), 0, 1);
                draw.PathArcTo(centre, heart * 0.52f, -MathF.PI / 2, -MathF.PI / 2 + MathF.Tau * toCome, 48);
                draw.PathStroke(ImGui.GetColorU32(new Vector4(1f, 1f, 1f, 0.95f)), ImDrawFlags.None, 3f * scale);
            }
            if(cooling) {
                var left = (float)((sharedClimax.ReadyAt - now) / 15.0);
                draw.PathArcTo(centre, heart * 0.52f, -MathF.PI / 2, -MathF.PI / 2 + MathF.Tau * left, 48);
                draw.PathStroke(ImGui.GetColorU32(new Vector4(1f, 0.55f, 0.8f, 0.9f)), ImDrawFlags.None, 3f * scale);
            }
            if(inDps && hovered) {
                // (the speed, under it - only while the wheel's there to change it)
                var text = $"{MathF.Round(config.DpsSpeed * 100f)}%";
                var size = ImGui.CalcTextSize(text);
                draw.AddText(centre + new Vector2(-size.X / 2, heart * 0.5f + 2f * scale), ImGui.GetColorU32(Vector4.One), text);
            }
            // the little ones - out of the heart, each to its corner
            var dirty = HeartDirty(me);
            // (GPose, an actor targeted: its Push out and Cum are theirs)
            var actor = HeartGposeActor();
            var filled = HeartFilled(actor);
            var corners = new[] { new Vector2(-1, -1), new Vector2(1, -1), new Vector2(-1, 1), new Vector2(1, 1) };
            var mine = actor == 0 || actor == me;   // (GPose, yourself targeted: yours)
            var (penis, pussy) = HeartCums(actor, mine);
            for(var b = 0; b < 4; b++) {
                if(b == 0 && !penis && !pussy) continue;   // (Cum: only with something to come out of)
                if(idle && (b == 1 || (b == 3 && !filled))) continue;   // (greyed: Cum and Clean up only - Push out too while full)
                // (clean up: out by itself while you've cum on you)
                var open = b == 2 && dirty ? 1f : heartOpen;
                if(open < 0.02f) continue;
                var ease = open * open * (3 - 2 * open);
                var at = centre + corners[b] * reach / MathF.Sqrt(2f) * ease * 1.25f;
                var usable = b switch { 2 => dirty, 3 => filled, _ => true };
                var (name, label) = b switch { 0 => ("cum", pussy ? "Squirt" : "Cum"), 1 => ("settings", "Settings"), 2 => ("clean", "Clean up"), _ => ("push", "Push out") };
                ImGui.SetCursorScreenPos(at - new Vector2(small / 2));
                ImGui.InvisibleButton($"##heartbutton{b}", new Vector2(small));
                var over = ImGui.IsItemHovered() && ease > 0.8f;
                var size = small * (over && usable ? 1.08f : 1f) * (0.4f + 0.6f * ease);
                var fade = ease * (usable ? 1f : 0.35f);
                Image(draw, name + "_base", at, size, fade);
                Image(draw, name, at, size * 0.7f, fade);
                if(over) {
                    // (its name, in a glass pill above it - or below, the bottom ones)
                    var textSize = ImGui.CalcTextSize(label);
                    var pill = new Vector2(textSize.X + 28f * scale, textSize.Y + 14f * scale);
                    var pillAt = at + new Vector2(0, (corners[b].Y < 0 ? -1 : 1) * (small / 2 + pill.Y / 2 + 2f * scale));
                    var wrap = HeartTexture("pill", pill.X).GetWrapOrEmpty();
                    draw.AddImage(wrap.Handle, pillAt - pill / 2, pillAt + pill / 2, Vector2.Zero, Vector2.One, ImGui.GetColorU32(new Vector4(1, 1, 1, 0.9f)));
                    draw.AddText(pillAt - textSize / 2, ImGui.GetColorU32(usable ? Vector4.One : new Vector4(0.69f, 0.69f, 0.69f, 1f)), label);
                }
                if(ImGui.IsItemClicked() && usable && ease > 0.8f) HeartButton(b, me, inDps, now);
                if(b == 0 && ImGui.IsItemClicked(ImGuiMouseButton.Right)) heartBindAsked = 20;
                // (Clean up, hovered: a second button out beside it - all of it on your screen, everyone's and the floor's)
                if(b == 2 && !Client.IsGPosing) {
                    var anyFluid = keptFluid.Count > 0 || now < shots.Until;
                    if(over || heartAllOver) heartAllKeep = now + 0.45;
                    heartAllOpen += ((now < heartAllKeep && ease > 0.8f ? 1f : 0f) - heartAllOpen) * (1f - MathF.Exp(-dt * 14f));
                    heartAllOver = false;
                    if(heartAllOpen > 0.03f) {
                        var allEase = heartAllOpen * heartAllOpen * (3 - 2 * heartAllOpen);
                        var allSmall = small * 0.82f;
                        var allAt = at + new Vector2(small * 1.02f, small * 0.62f) * allEase;
                        ImGui.SetCursorScreenPos(allAt - new Vector2(allSmall / 2));
                        ImGui.InvisibleButton("##heartbuttoncleanall", new Vector2(allSmall));
                        heartAllOver = ImGui.IsItemHovered() && allEase > 0.8f;
                        var allSize = allSmall * (heartAllOver && anyFluid ? 1.08f : 1f) * (0.4f + 0.6f * allEase);
                        var allFade = allEase * (anyFluid ? 1f : 0.35f);
                        Image(draw, "clean_base", allAt, allSize, allFade);
                        Image(draw, "clean", allAt, allSize * 0.5f, allFade);
                        // (a ring round it: all of it)
                        var allRing = ImGui.GetColorU32(new Vector4(1, 1, 1, 0.95f * allFade));
                        draw.AddCircle(allAt, allSize * 0.36f, allRing, 24, 1.6f * scale);
                        draw.AddCircle(allAt, allSize * 0.44f, allRing, 24, 1.0f * scale);
                        if(heartAllOver) {
                            const string allLabel = "Clean all";
                            var allText = ImGui.CalcTextSize(allLabel);
                            var allPill = new Vector2(allText.X + 28f * scale, allText.Y + 14f * scale);
                            var allPillAt = allAt + new Vector2(0, allSmall / 2 + allPill.Y / 2 + 2f * scale);
                            var allWrap = HeartTexture("pill", allPill.X).GetWrapOrEmpty();
                            var over1 = ImGui.GetForegroundDrawList();
                            over1.AddImage(allWrap.Handle, allPillAt - allPill / 2, allPillAt + allPill / 2, Vector2.Zero, Vector2.One, ImGui.GetColorU32(new Vector4(1, 1, 1, 0.9f)));
                            over1.AddText(allPillAt - allText / 2, ImGui.GetColorU32(anyFluid ? Vector4.One : new Vector4(0.69f, 0.69f, 0.69f, 1f)), allLabel);
                        }
                        if(ImGui.IsItemClicked() && allEase > 0.8f && anyFluid) { keptFluid.AskCleanAll(); cleanSyncCount++; }   // (and you're clean on your pairs' screens too - the rest is your screen's only)
                    }
                }
                // (Cum, hovered - yours, alone: a second button out beside it - aimed: click it, then where it's to go)
                // (and Shoot milk beside it, with milk on: its own - squirting or cumming doesn't bring milk)
                var milkSide = mine ? actorSettings.Of(SelfActor()?.Address ?? 0).LactateOnClimax && !SelfLalafell : jets.FluidActor(actor) && actorSettings.Of(actor).LactateOnClimax;   // (yours - or the actor's targeted, by its settings)
                if(b == 0 && (!pussy || milkSide)) {   // (Aimed cum: yours - or the actor's you control; GPose: whoever you pose as. Squirting: none)
                    if(over || heartAimOver || heartMilkOver) heartAimKeep = now + 0.45;
                    heartAimOpen += ((now < heartAimKeep && ease > 0.8f ? 1f : 0f) - heartAimOpen) * (1f - MathF.Exp(-dt * 14f));
                    heartAimOver = false;
                    heartMilkOver = false;
                    if(heartAimOpen > 0.03f && milkSide) {
                        var milkEase = heartAimOpen * heartAimOpen * (3 - 2 * heartAimOpen);
                        var milkSmall = small * 0.82f;
                        var milkAt = at + (pussy ? new Vector2(small * 1.02f, -small * 0.62f) : new Vector2(small * 0.15f, -small * 1.3f)) * milkEase;
                        ImGui.SetCursorScreenPos(milkAt - new Vector2(milkSmall / 2));
                        ImGui.InvisibleButton("##heartbuttonmilk", new Vector2(milkSmall));
                        heartMilkOver = ImGui.IsItemHovered() && milkEase > 0.8f;
                        var milkSize = milkSmall * (heartMilkOver ? 1.08f : 1f) * (0.4f + 0.6f * milkEase);
                        Image(draw, "cum_base", milkAt, milkSize, milkEase);
                        Look.IconText(draw, milkAt, Dalamud.Interface.FontAwesomeIcon.Tint, new Vector4(1f, 1f, 1f, milkEase), 0.95f);
                        if(heartMilkOver) {
                            const string milkLabel = "Shoot milk";
                            var milkText = ImGui.CalcTextSize(milkLabel);
                            var milkPill = new Vector2(milkText.X + 28f * scale, milkText.Y + 14f * scale);
                            var milkPillAt = milkAt + new Vector2(0, -(milkSmall / 2 + milkPill.Y / 2 + 2f * scale));
                            var milkWrap = HeartTexture("pill", milkPill.X).GetWrapOrEmpty();
                            var over1 = ImGui.GetForegroundDrawList();
                            over1.AddImage(milkWrap.Handle, milkPillAt - milkPill / 2, milkPillAt + milkPill / 2, Vector2.Zero, Vector2.One, ImGui.GetColorU32(new Vector4(1, 1, 1, 0.9f)));
                            over1.AddText(milkPillAt - milkText / 2, ImGui.GetColorU32(Vector4.One), milkLabel);
                        }
                        if(ImGui.IsItemClicked() && milkEase > 0.8f) {
                            var who = mine ? 0 : actor;
                            if(!jets.JetFlowing(who, true, mine ? now : clock.Elapsed.TotalSeconds)) jets.StartJet(who, milk: true);
                        }
                    }
                    if(heartAimOpen > 0.03f && !pussy) {
                        var aimEase = heartAimOpen * heartAimOpen * (3 - 2 * heartAimOpen);
                        var aimSmall = small * 0.82f;
                        var aimAt = at + new Vector2(small * 1.02f, -small * 0.62f) * aimEase;
                        ImGui.SetCursorScreenPos(aimAt - new Vector2(aimSmall / 2));
                        ImGui.InvisibleButton("##heartbuttonaim", new Vector2(aimSmall));
                        heartAimOver = ImGui.IsItemHovered() && aimEase > 0.8f;
                        var aimSize = aimSmall * (heartAimOver ? 1.08f : 1f) * (0.4f + 0.6f * aimEase);
                        Image(draw, "cum_base", aimAt, aimSize, aimEase);
                        Image(draw, "cum", aimAt, aimSize * 0.5f, aimEase);
                        // (the sights over it)
                        var ring = ImGui.GetColorU32(new Vector4(1, 1, 1, 0.95f * aimEase));
                        draw.AddCircle(aimAt, aimSize * 0.36f, ring, 24, 1.6f * scale);
                        foreach(var d4 in new[] { new Vector2(1, 0), new Vector2(-1, 0), new Vector2(0, 1), new Vector2(0, -1) })
                            draw.AddLine(aimAt + d4 * aimSize * 0.26f, aimAt + d4 * aimSize * 0.46f, ring, 1.6f * scale);
                        if(heartAimOver) {
                            const string aimLabel = "Aimed cum";
                            var aimText = ImGui.CalcTextSize(aimLabel);
                            var aimPill = new Vector2(aimText.X + 28f * scale, aimText.Y + 14f * scale);
                            var aimPillAt = aimAt + new Vector2(0, -(aimSmall / 2 + aimPill.Y / 2 + 2f * scale));
                            var aimWrap = HeartTexture("pill", aimPill.X).GetWrapOrEmpty();
                            // (over everything: it's up past the heart's own window, which would cut it off)
                            var over0 = ImGui.GetForegroundDrawList();
                            over0.AddImage(aimWrap.Handle, aimPillAt - aimPill / 2, aimPillAt + aimPill / 2, Vector2.Zero, Vector2.One, ImGui.GetColorU32(new Vector4(1, 1, 1, 0.9f)));
                            over0.AddText(aimPillAt - aimText / 2, ImGui.GetColorU32(Vector4.One), aimLabel);
                        }
                        if(ImGui.IsItemClicked() && aimEase > 0.8f && !climaxes.ClimaxOn) cumAim.CumAimBegin();
                        if(ImGui.IsItemClicked(ImGuiMouseButton.Right)) heartBindAsked = 21;
                    }
                }
            }
            // (right-clicked: its keybind and command - as the main window's buttons do)
            if(heartBindAsked != 0) { heartBindShown = heartBindAsked; heartBindAsked = 0; ImGui.OpenPopup("##heartbind"); }
            ImGui.PopStyleVar(3);
            controls.HeartBindPopup("##heartbind", heartBindShown);
            ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
            ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);
            ImGui.PushStyleVar(ImGuiStyleVar.Alpha, Math.Clamp(config.HeartOpacity, 0.1f, 1f));
        }
        ImGui.End();
        ImGui.PopStyleVar(3);
        climaxes.SoloBeats(me, now);
    }

    /// <summary>(Every frame, the heart drawn or not) the wait after your climax in a DPS. A pair's: not yours, no wait.</summary>
    private void HeartWait(double now) => sharedClimax.Wait(now, SequenceYours, controls.SequenceAt(), controls.SequenceBuild());

    /// <summary>The big heart pressed (or its key, or /slappy dps climax): you come - in a DPS, built up to by everyone in it.</summary>
    internal void HeartClimax(bool inDps, double now) {
        // (an actor of yours controlled: it comes; nothing of yours started, nothing sent)
        if(!Client.IsGPosing && HeartGposeActor() is var controlled and not 0) { climaxes.GposeActorClimax(controlled); return; }
        if(inDps) { if(HeartInDpsCan(now)) HeartInDps(); }
        // (fingering or stroking yourself: built up to - SoloClimax.cs)
        // (your hands on someone else's breasts: they come - GrabTits.cs; theirs already coming: nothing - never yours instead)
        else if(controls.GrabbingTits() && controls.GrabTitsOf() != (SelfActor()?.Address ?? 0)) controls.GrabTitsClimax();
        else if(climaxes.SoloSeqOn || climaxes.OnYourself()) climaxes.SoloSeqStart(SequenceOn);
        else if(!climaxes.ClimaxOn) { climaxes.ClimaxStart(); if(climaxes.ClimaxOn) controls.CountClimax(); }   // (the big heart: a climax for the stats)
    }

    /// <summary>The big heart pressed now would start something - HeartClimax, one way after another.</summary>
    private bool HeartClimaxCan(bool inDps, double now) {
        if(!Client.IsGPosing && HeartGposeActor() != 0) return true;
        if(inDps) return HeartInDpsCan(now);
        if(controls.GrabbingTits() && controls.GrabTitsOf() != (SelfActor()?.Address ?? 0)) return !DrawnLalafell(controls.GrabTitsOf()) && climaxes.SoloT(controls.GrabTitsOf()) < 0 && controls.GrabTitsHeartT() < 0;
        if(climaxes.SoloSeqOn || climaxes.OnYourself()) return !climaxes.SoloSeqOn && !climaxes.ClimaxOn && !climaxes.ReceiverClimaxOn && !SequenceOn;
        return !climaxes.ClimaxOn && penisModes.MeHasPenis;
    }

    // ------------------------------------------------ what the heart can do now: for its buttons, and told over IPC (IpcLive.cs)

    private volatile int heartCan;       // (as the last frame drawn had it: 1 the climax, 2 Cum, 4 Clean up, 8 Push out)
    private volatile int heartPressed;   // (pressed over IPC, the same bits: done as the next frame's drawn)
    private const int HeartAskedFor = 3000;
    private long heartAskedAt = -HeartAskedFor;   // (when it was last asked for: worked out only while it is)

    internal int HeartAsk() {
        heartAskedAt = Environment.TickCount64;
        return config.Enabled && !Client.IsGPosing ? heartCan : 0;
    }

    internal bool HeartPress(int what) {
        if(what == 1 && HeartCumBusy) return false;
        heartPressed |= 1 << what;
        return true;
    }

    internal void HeartClear() => heartCan = heartPressed = 0;

    /// <summary>You're coming, or about to: Cum has nothing to start - and would start the body's over each time.</summary>
    private bool HeartCumBusy => climaxes.ClimaxOn || climaxes.ReceiverClimaxOn || climaxes.ReceiverPending || climaxes.SoloSeqOn;

    /// <summary>Something's going that the heart is for (else it's greyed, if it's out at all).</summary>
    // (a sequence of a DPS near you that you're not in - played here, watched: not yours, no heart for it)
    // (fingering yourself: the heart too - its climax is your own, built up to)
    private bool HeartGoing(bool inDps) =>
        climaxes.StrokingYourself() || climaxes.FingeringYourself() || toyPosing.ToyOnMe() || controls.GrabbingTits() || controls.GrabbedTitsNow(SelfActor()?.Address ?? 0) || climaxes.SoloSeqOn || inDps || cumGroup.Around.Length > 0 || climaxes.ClimaxOn || SequenceYours;

    /// <summary>Something for Clean up (GPose: any fluid at all - all of it cleaned up).</summary>
    private bool HeartDirty(nint me) => Client.IsGPosing ? GposeFluid : keptFluid.Count > 0 && CumOnMe(me);

    /// <summary>Push out goes by the actor you control outside GPose too.</summary>
    private bool HeartFilled(nint actor) => actor != 0 ? drips.GposeActorFilled(actor) : !Client.IsGPosing && (climaxes.Filled(0) || climaxes.Filled(1));

    /// <summary>Something for Cum to come out of - no penis, a pussy: the same button, it squirts.</summary>
    private (bool Penis, bool Pussy) HeartCums(nint actor, bool mine) {
        var penis = actor != 0 ? climaxes.GposeActorHasPenis(actor) : penisModes.MeHasPenis;
        return (penis, !penis && (mine ? jets.MeHasPussy : jets.FluidActor(actor) && controls.FingeredInWords(actor)));
    }

    /// <summary>What the heart can do now, as bits (heartCan) - out of GPose.</summary>
    private int HeartCan(nint me, bool inDps, bool idle) {
        if(Client.IsGPosing) return 0;
        var actor = HeartGposeActor();
        var (penis, pussy) = HeartCums(actor, actor == 0 || actor == me);
        return (!idle && HeartClimaxCan(inDps, clock.Elapsed.TotalSeconds) ? 1 : 0) | ((penis || pussy) && !HeartCumBusy ? 2 : 0) | (HeartDirty(me) ? 4 : 0) | (HeartFilled(actor) ? 8 : 0);
    }

    /// <summary>Pressed over IPC since the last frame: as clicked - what can still be.</summary>
    private void HeartPressesRun(nint me, bool inDps) {
        var pressed = heartPressed & HeartCan(me, inDps, idle: !HeartGoing(inDps) && !controls.ActorControlOn());
        heartPressed = 0;
        var now = clock.Elapsed.TotalSeconds;
        if((pressed & 1) != 0) HeartClimax(inDps, now);
        if((pressed & 2) != 0) HeartButton(0, me, inDps, now);
        if((pressed & 4) != 0) HeartButton(2, me, inDps, now);
        if((pressed & 8) != 0) HeartButton(3, me, inDps, now);
    }

    /// <summary>The climax key, /slappy dps climax: as the big heart.</summary>
    internal void ClimaxCommand() {
        if(SelfActor() == null || SelfLalafell) { Chat.Print("[Slappy & Grabby] can't now"); return; }
        if((SequenceOn && !controls.SequenceJoinable()) || climaxes.ClimaxOn) return;
        HeartClimax(dpsSpeeds.Group().Count > 0, clock.Elapsed.TotalSeconds);
    }

    /// <summary>The cum key, /slappy cum: as the heart's Cum.</summary>
    internal void CumCommand() {
        if(SelfActor() is not { } me || SelfLalafell) { Chat.Print("[Slappy & Grabby] can't now"); return; }
        if(climaxes.ClimaxOn) return;
        HeartButton(0, me.Address, false, clock.Elapsed.TotalSeconds);
    }

    /// <summary>The aimed cum key, /slappy cum aim: as the heart's Aimed cum - click where it goes.</summary>
    internal void CumAimCommand() {
        if(SelfActor() == null || SelfLalafell || climaxes.ClimaxOn) return;
        cumAim.CumAimBegin();
    }

    private void HeartButton(int button, nint me, bool inDps, double now) {
        switch(button) {
            case 0: climaxes.HeartCumFor(HeartGposeActor(), me, now); break;
            case 1: dpsCommands.OpenDps(true); break;
            case 2:
                if(Client.IsGPosing) keptFluid.AskCleanAll();   // (GPose: every bit of it, everywhere)
                else if(HeartGposeActor() is var cleaned and not 0) keptFluid.AskClean(cleaned);   // (an actor of yours controlled: what's on it)
                else { keptFluid.AskCleanSelf(); cleanSyncCount++; }
                break;
            case 3:
                if(HeartGposeActor() is var pushed and not 0) { GposeActorPushOut(pushed); break; }
                // (pushed out: the filled one - the anus first, if both)
                var hole = climaxes.Filled(1) ? 1 : 0;
                if(flood.FloodStart(hole)) { climaxes.SetHoleFilled(hole, false); drips.FillDripStop(SelfActor()?.Address ?? 0, hole); }
                break;
        }
    }

    // GPose: the actors posed there come too - and whoever's hole one came in is full, as yours is. The heart goes by the
    // actor you target there: its Push out pushes theirs out, its Cum makes them come (if they have a penis on).
    /// <summary>The GPose actor you target - the one your hands are there too (0: none, or out of GPose).</summary>
    // (...out of GPose: the actor of yours you control - Actor Controls, Actors.cs: the heart is its own the same way)
    internal nint HeartGposeActor() =>
        Client.IsGPosing ? (Targets.GPoseTarget is Dalamud.Game.ClientState.Objects.Types.ICharacter { ObjectIndex: >= 200 } t ? t.Address : 0) : controls.HandsActor();

    /// <summary>(The heart's Push out, a GPose actor targeted) theirs pushed out - the anus first, if both. False: not.</summary>
    internal bool GposeActorPushOut(nint actor) {
        var hole = drips.PushOutHole(actor);
        if(hole < 0) return false;
        if(holeSpots.For(actor, hole) is not { Set: true }) { Say("[Slappy & Grabby] set up that hole first (Configure Holes)"); return false; }
        flood.AskActorFlood(actor, hole);
        drips.ActorPushedOut(actor, hole);
        return true;
    }

    /// <summary>Some of the cum is on you - kept on your body, or still settling there.</summary>
    private bool CumOnMe(nint me) => shots.SettlingOn(me) || keptFluid.OnMe;

    // ------------------------------------------------ cleaned up: sent, so the others clean you off their screens too

    internal string CleanSyncState() => cleanSyncCount == 0 ? string.Empty : $",\"cc\":{cleanSyncCount}";

    internal void ReceiveCleanSync(RemotePlayer remote, System.Text.Json.JsonElement d) {
        var count = d.TryGetProperty("cc", out var c) && c.NumInt32(out var n) ? n : 0;
        if(remote.Liquids.CleanCount >= 0 && count > remote.Liquids.CleanCount) keptFluid.PairCleaned(remote);
        remote.Liquids.CleanCount = count;
    }
}
