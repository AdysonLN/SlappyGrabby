using System;
using System.Collections.Generic;
using System.Numerics;
using Ape.Posing;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace GrabbySlappy;

internal static partial class SignTables {
    // ID 13 is retired. Never interpret a sign from an older client as a new one.
    internal enum Gesture {
        None, Wave, Peace, ThumbsUp, Horns, NumberOne, HighFive, Rock, FistPump, MiddleFinger, Heart, Diamond, Prayer,
        InAndOut = 14, MouthStroke, LipTease, LipV,
        Salute, FingerGuns, Point, Okay, CrossedFingers, ThumbsDown,
        FingerHeart, CallMe, Shush, Thinking, Facepalm, ChefKiss, Beckon, BlowKiss, PinkyPromise,
        CrossedArms, CatPaws, BunnyEars, Watching, Frame, Shrug, Tiny, Money, Gasp, CheekHook,
        // Internal finger keyframes, never received as a user selection.
        Hook, Rub, Catch, PinkyHook, ThumbPress, Slap, ThumbGuard, ThumbPinned
    }

    // Session pose, independent of the selfie hand. One immutable selection is
    // shared by the UI, sync and bone update. Sides: 1 left, 2 right, 3 both.
    internal sealed record SignChoice(Gesture Kind = Gesture.None, int Sides = 2, bool Animate = true,
        float Height = 0, float Width = 0, float Reach = 0, float Tilt = 0, bool Face = true, bool Tongue = true) {
        public DuoPose? Duo { get; init; }
        public float? MirrorTime { get; init; }
        public int ActiveSides => Duo?.Sides ?? (PairedSign(Kind) ? 3 : Sides);
    }
}

/// <summary>Holds the player's currently selected hand sign and phone sign and filters which signs are allowed or shown.</summary>
internal sealed class SignSelection(Settings config, DevKey devKey) {
    private volatile SignChoice characterSign = new();
    private int mySign;                                    // (0: none; 1..8 - SignKeys[n - 1])

    internal SignChoice Mine => characterSign;
    internal void Raise(SignChoice choice) => characterSign = choice;
    internal void PickSign(Gesture kind) => Raise(Mine with { Kind = kind, Height = 0, Width = 0, Reach = 0, Tilt = 0 });
    internal int PhoneSign => mySign;
    internal void LowerPhoneSign() => mySign = 0;

    internal bool SignKnown(Gesture kind) => !DevOnlySign(kind) || devKey.IsDev();
    /// <summary>One the lists offer: the 18+ ones only with 18+ options shown. (A command makes one either way)</summary>
    internal bool SignShown(Gesture kind) => SignKnown(kind) && (!SuggestiveSign(kind) || AdultOptions.AdultShown(config));
    internal static bool SignAllowed(nint actor, Gesture kind) {
        if(!SuggestiveSign(kind)) return true;
        if(actor == 0 || LalaGuard(actor)) return false;
        var rig = DrawnRace(actor, out _);
        return rig is >= 101 and <= 1801 && rig % 100 == 1;
    }

    /// <summary>A sign you can make: the heart's only for the dev for now (it's being remade).</summary>
    internal bool SignOffered(int sign) => sign != 1 || devKey.IsDev();
}

/// <summary>Per-hand animation, blending, finger shape, and edit-handle state for a raised hand sign or duo emote.</summary>
internal sealed class SignArm(int side, SignChoice choice) {
    internal ActorOne? PreviewActor { get; init; }
    internal int Side { get; } = side;
    internal PutArm Put { get; } = new();
    internal float[] Shape { get; } = GestureShape(choice.Kind, side);
    private readonly float[] startShape = GestureShape(choice.Kind, side);
    private readonly float[]? accentShape = AccentShape(choice.Kind, side);
    internal SignChoice Choice { get; private set; } = choice;
    internal SignPlace Place { get; } = new();
    internal float Pitch { get; private set; }
    internal float Time { get; private set; }
    internal float Travel { get; private set; }
    private readonly ArmRise rise = new();
    internal float Weight => rise.At;
    internal float Share => Choice.Duo != null ? SmoothStep(Weight) : rise.Share;
    internal HandLife Life { get; } = new();
    internal float FaceWeight { get; private set; }
    internal float TongueWeight { get; private set; }
    internal bool Posed { get; private set; }
    internal void MarkPosed() => Posed = true;

    // (a pair's edit as it's drawn: eased toward what they last sent - SignEdit.cs)
    private RpEditSeen? editSeen;
    internal SignEditData? EditShown { get; private set; }
    internal long EditFrame { get; private set; } = -1;
    internal void BeginEdit(bool inShot = false) {
        if(inShot) editSeen = null;
        EditFrame = renderFrame;
    }
    internal SignEditData? ShowEdit(SignEditData? edit) => EditShown = edit;
    internal RpEditSeen EditMotion() => editSeen ??= new RpEditSeen(EditShown ?? SignEditData.None);

    // (a pair's sliders, and what they point at: said a few times a second too)
    private readonly SeenPoint aim = new(), sliders = new(), tilts = new();
    internal Vector3 AimSeen(Vector3 at, float dt) => aim.Step(at, dt);
    private SignChoice Smoothed(SignChoice said, float dt) {
        var a = sliders.Step(new Vector3(said.Height, said.Width, said.Reach), dt);
        var b = tilts.Step(new Vector3(said.Tilt, 0, 0), dt);
        return a.X == said.Height && a.Y == said.Width && a.Z == said.Reach && b.X == said.Tilt ? said : said with { Height = a.X, Width = a.Y, Reach = a.Z, Tilt = b.X };
    }

    // (where the wrist was put last, in the model's space, with the body's way round and the arm's length - for the
    // edit handle: SignEdit.cs)
    internal Vector3 GizmoAt { get; private set; }
    internal ArmJoints Joints { get; private set; }   // (as posed: for the elbow's handle)
    internal PairHand Pair { get; private set; }   // (a two-handed sign's: before its edit - PairMove.cs)
    internal PlacedHand Placed { get; } = new();   // (moved by its handle: the arm that goes with it - HandPlaceArm.cs)
    internal Quaternion GizmoHeading { get; private set; } = Quaternion.Identity;
    internal float GizmoLength { get; private set; }
    internal int GizmoFrame { get; private set; } = -100;

    internal void BeforeEdit(PairHand pair) => Pair = pair;
    internal void PlaceHandle(Vector3 spot, Quaternion heading, float length) {
        GizmoAt = spot;
        GizmoHeading = heading;
        GizmoLength = length;
        GizmoFrame = renderFrame;
    }

    internal void Solved(ArmJoints joints, Vector3? phoneWrist) {
        if(phoneWrist is { } at) GizmoAt = at;
        Joints = joints;
    }

    internal void Step(float dt, bool lowering, SignChoice? request, bool mine) {
        if(!lowering && request != null) Choice = mine || request.Duo != null ? request : Smoothed(request, dt);
        var first = Weight == 0;
        // (one with a pair: both of them by the same clock)
        if(Choice.Duo != null) rise.To(Math.Clamp(Weight + dt * (lowering ? -3.4f : 2.35f), 0, 1));
        // (down for another sign: quicker)
        else rise.Step(dt, !lowering, lowering ? request != null ? .30f : .50f : .54f);
        Posed = false;
        var face = Choice.Face && !lowering;
        FaceWeight = Math.Min(Weight, Math.Clamp(FaceWeight + dt * (face ? 3f : -3.4f), 0, 1));
        TongueWeight = Math.Min(FaceWeight, Math.Clamp(TongueWeight + dt * (face && SuggestiveSign(Choice.Kind) && Choice.Tongue ? 3f : -4f), 0, 1));
        Time = Choice.MirrorTime ?? Time + dt;
        var target = GestureTarget(Choice, Time);
        var k = first ? 1f : 1 - MathF.Exp(-dt * 20);
        Place.Side += (target.Offset.X - Place.Side) * k;
        Place.Up += (target.Offset.Y - Place.Up) * k;
        Place.Dist += (target.Offset.Z - Place.Dist) * k;
        Place.Turn = target.Turn;
        Place.Tilt += (target.Tilt - Place.Tilt) * k;
        Pitch += (target.Pitch - Pitch) * k;
        Travel += (target.Travel - Travel) * k;
        if(Choice.Duo is { } duo) {
            var goal = duo.Goal(Side);
            for(int i = 0; i < Shape.Length; i++) {
                var targetValue = goal.Shape[i];
                if(goal.Accent != null) targetValue += (goal.Accent[i] - targetValue) * goal.Mix;
                Shape[i] += (targetValue - Shape[i]) * k;
            }
        } else if(accentShape != null) {
            var mix = Travel;
            for(int i = 0; i < Shape.Length; i++)
                Shape[i] = startShape[i] + (accentShape[i] - startShape[i]) * mix;
        } else if(Choice.Kind == Gesture.HighFive) startShape.CopyTo(Shape,0);
    }
}

/// <summary>Updates and poses hand signs, sign facial expressions, and social sign sync for you and nearby pairs.</summary>
internal sealed partial class Signs {
    // Measure the contact point in the same palm frame as GestureShape.
    // APE has the wrist for it, so changing the angle doesn't break contact.
    internal static (Vector3 Wrist, Vector3 Fingers, Vector3 Palm, Vector3 Contact) CloseSignGoal(
        SignArm arm, float reach, float hand, Vector3 chest, Quaternion body, Vector3 lips, Quaternion head, bool lowerLip = false) {
        var place = arm.Place;
        var side = arm.Side == 0 ? 1f : -1f;
        var travel = arm.Travel;
        var kind = arm.Choice.Kind;
        Vector3 target, fingers, palm, contact;
        if(kind == Gesture.InAndOut) {
            // Both hands solve against one opening. The left thumb meets
            // the index, the right index travels along the opening's axis.
            var yaw = body * Degrees(Vector3.UnitY, -42 - .55f * place.Tilt);
            var axis = Vector3.Transform(Vector3.UnitX, yaw);
            var normal = Vector3.Transform(Vector3.UnitZ, yaw);
            var height = .14f + place.Up * .64f;
            var forward = .69f + place.Dist * .46f;
            target = chest + Vector3.Transform(new Vector3(.045f, height, forward) * reach, body);
            if(arm.Side == 0) {
                var ring = yaw * Degrees(Vector3.UnitX, 19);
                fingers = Vector3.Transform(Vector3.UnitY, ring);
                palm = Vector3.Transform(Vector3.UnitZ, ring);
                contact = new(1.01f, .385f, -.239f);
            } else {
                fingers = axis;
                palm = -normal;
                contact = new(1.83f - .37f * travel + place.Side, .04f, -.232f);
            }
        } else {
            // Follow the head and the same calibrated lip point as kissing.
            var tilt = Degrees(Vector3.UnitZ, -side * place.Tilt);
            var apart = arm.Choice.ActiveSides == 3 ? .94f : 0f;
            var offset = new Vector3(side * (apart + place.Side * 2), place.Up * 2, place.Dist * 2);
            if(kind == Gesture.MouthStroke) {
                var grip = head * tilt * Degrees(Vector3.UnitX, 22);
                fingers = Vector3.Transform(Vector3.UnitY, grip);
                palm = Vector3.Transform(-side * Vector3.UnitX, grip);
                contact = new(.89f, .32f, .10f);
                var along = Vector3.Transform(Vector3.UnitZ, grip);
                target = lips + (Vector3.Transform(offset, head) + along * (1.55f + .61f * travel)) * hand;
            } else {
                var v = kind == Gesture.LipV;
                var frame = head * tilt * Degrees(Vector3.UnitZ, side * (v ? 9 : 18)) * Degrees(Vector3.UnitX, v ? -13 : -23);
                fingers = Vector3.Transform(Vector3.UnitY, frame);
                palm = Vector3.Transform(-Vector3.UnitZ, frame);
                contact = v ? new(1.56f, .067f, -.12f) : new(1.98f, .18f, -.28f);
                offset += v ? new Vector3(0, .08f * travel, .35f)
                            : new Vector3(side * .065f, lowerLip ? 0f : -.082f, .119f + .004f * travel);
                target = lips + Vector3.Transform(offset * hand, head);
            }
        }
        return (WristFor(arm.Side, fingers, palm, hand, contact, target), fingers, palm, target);
    }

    /// <summary>The wrist of a hand turned that way with a point of it on <paramref name="target"/>. The point's as the signs have it, in palm lengths:
    /// along the fingers, out of the palm, to the little finger's side (for APE the index's side is plus).</summary>
    private static Vector3 WristFor(int side, Vector3 fingers, Vector3 palm, float hand, Vector3 point, Vector3 target) =>
        PalmFrame.Facing(side == 0 ? MotionSide.Left : MotionSide.Right, fingers, palm, hand).Reaching(point with { Z = -point.Z }, target).Wrist;

    private readonly Dictionary<(nint Who, int Side), SignArm> signArms = ByAddress.Map<(nint Who, int Side), SignArm>(k => k.Who);
    private readonly List<(nint Who, int Side)> signArmKeys = new();

    internal bool HasSignArm(nint who, int side) => signArms.ContainsKey((who, side));

    /// <summary>A hand of theirs, by side, that's making a sign or holds on to something.</summary>
    internal bool[] HandsBusy(nint actor) {
        var held = (SelfActor()?.Address ?? 0) == actor ? holds.ActingNow.Hands : pairs.For(actor)?.Hands;
        return [HasSignArm(actor, 0) || held?[0] != null, HasSignArm(actor, 1) || held?[1] != null];
    }

    // The phone's old signs reserve both arms until they're all the way down.
    internal bool InSign(nint who, int side) => signWeight.ContainsKey(who) || HasSignArm(who, side);

    internal SignArm? ArmForEdit(nint who, int side, Gesture kind) =>
        signArms.TryGetValue((who, side), out var arm) && arm.Choice.Kind == kind ? arm : null;

    internal void LowerSign() {
        pairEmotes.Stop();
        selection.PickSign(Gesture.None);
    }

    private void ApplyCharacterSigns(List<nint> recorded, float dt) {
        var self = SelfActor()?.Address ?? 0;
        var local = pairEmotes.CurrentDuo;
        var selected = phone.IsOut ? phoneFaces.Sign : selection.Mine;
        bool HoldingPhone(nint who, RemotePlayer? remote) => who == self ? phone.IsOut : remote?.Phone.PhoneUp == true;
        bool Busy(nint who, int side, RemotePlayer? remote) =>
            (who == self ? fight.Active || holds.ActingNow.Hands[side] != null :
                remote?.Fight.In == true || remote?.Hands[side] != null)
            || (who != self && remote == null && holds.Others.TryGetValue(who, out var held) && held[side] != null)
            || (HoldingPhone(who, remote) ? side == phone.SideOf(who) : phoneBodies.InPhonePose(who)) || signWeight.ContainsKey(who)
            || leading(who, side)
            || scene.InCarryPose(who) || BalloonDangles(who);
        void Want(nint who, SignChoice? choice, RemotePlayer? remote, ActorOne? actor = null) {
            if(who == 0 || choice == null || choice.Kind == Gesture.None || !ObjectAlive(who) || !SignAllowed(who, choice.Kind)) return;
            if(PairedSign(choice.Kind)) {
                // Wait for both arms to finish their previous gesture. Start
                // the new pose on the same frame so the two halves stay aligned.
                if(signArms.ContainsKey((who, 0)) != signArms.ContainsKey((who, 1))) return;
                for(var side = 0; side < 2; side++)
                    if(Busy(who, side, remote) || (signArms.TryGetValue((who, side), out var old) && old.Choice.Kind != choice.Kind))
                        return;
            }
            for(var side = 0; side < 2; side++)
                if((choice.ActiveSides & (1 << side)) != 0 && !signArms.ContainsKey((who, side)) && !Busy(who, side, remote))
                    signArms[(who, side)] = new SignArm(side, choice) { PreviewActor = actor };
        }
        pairEmotes.BuildDuos(self, local, recorded, Busy);
        SignChoice? Request(nint who, RemotePlayer? other) {
            var sign = who == self ? selected : phoneCrowd.PoseOf(who) is { } given && !phoneBodies.CrowdBusy(who) ? given : other?.Signs.RaisedSign;
            if(HoldingPhone(who, other))
                return sign != null && PhoneGesture(sign.Kind) && sign.ActiveSides == (1 << SignSideOf(who)) ? sign : null;
            return pairEmotes.SignOf(who) ?? sign;
        }
        if(config.Enabled) {
            Want(self, Request(self,null), null);
            if(local?.Preview is { Actor: var actor } && pairEmotes.SignOf(actor.Address) is { } pose)
                Want(actor.Address, pose, null, actor);
            foreach(var r in pairs.All) Want(r.Owner, Request(r.Owner,r), r);
            foreach(var one in phoneCrowd.Looking) if(one.Sign.Kind != Gesture.None) { var pair = pairs.For(one.Who); Want(one.Who, Request(one.Who, pair), pair); }
        }
        if(signArms.Count == 0) return;
        signArmKeys.Clear();
        signArmKeys.AddRange(signArms.Keys);
        foreach(var key in signArmKeys) {
            var (who, side) = key;
            var mine = who == self;
            var remote = mine ? null : pairs.For(who);
            if(!ObjectAlive(who)) { signArms.Remove(key); continue; }
            var arm = signArms[key];
            // An actor slot can be reused while its previous gesture is fading out.
            if(arm.PreviewActor is { } owner && !pairEmotes.PreviewActorReady(owner)) { signArms.Remove(key); continue; }
            var request = Request(who, remote);
            // Another controller owns this hand. Don't ease over its writes.
            if(Busy(who, side, remote) || !SignAllowed(who, arm.Choice.Kind)) { signArms.Remove(key); continue; }
            var lowering = !config.Enabled || request == null || request.Kind != arm.Choice.Kind || (request.ActiveSides & (1 << side)) == 0 ||
                (PairedSign(arm.Choice.Kind) && (Busy(who, 1 - side, remote) || !signArms.ContainsKey((who, 1 - side))));
            arm.Step(dt, lowering, request, mine);
            var done = lowering && arm.Weight <= 0;
            // (a pair's, further than the hands are posed at all or off the screen: its arm not posed - it goes on rising /
            // lowering unseen, and is where it should be when they're back in sight. Never yours, nor anyone right by you)
            if(!mine && !done && FarFromCamera(who, HandsOffBeyond)) continue;
            PoseSign(who, 0, arm.Place, arm.Shape, arm.Share, done, arm);
            if(mine && !lowering && arm.Posed && arm.Choice.Duo != null && local is { Stage: DuoStage.Joined, Posed: false })
                local.MarkPosed();
            if(done) signArms.Remove(key);
            else if(!recorded.Contains(who)) recorded.Add(who);
        }
    }
}

/// <summary>Two-column picker window for selecting hand signs, duo emotes, sides, animation, and keep-sign options.</summary>
internal sealed class SignsWindow(Signs signs, SignSelection selection, PairEmotes pairEmotes, Settings mainConfig, Func<float, bool> emoteSwitch,
    DevKey devKey, Action Save, QuickBar quickBar, SignEdits edits) : CharacterListWindow("Signs###GrabbySlappySigns") {
    private bool pairs;
    private string gestureSearch = string.Empty, pairSearch = string.Empty;

    protected override void DrawBody() {
        var s = selection.Mine;
        var kind = s.Kind;
        var sides = s.Sides;
        var animate = s.Animate;
        var face = s.Face;
        var tongue = s.Tongue;
        var height = s.Height;
        var width = s.Width;
        var reach = s.Reach;
        var tilt = s.Tilt;
        var em = ImGui.GetFontSize();
        var size = new Vector2(ListColumn(), ImGui.GetFrameHeight() * 1.14f);
        var gap = ImGui.GetStyle().ItemSpacing.X;
        var wide = size.X * 2 + ImGui.GetStyle().ScrollbarSize + gap * 2;
        var half = (wide - gap) / 2;
        var paired = PairedSign(kind);
        bool Toggle(string id, FontAwesomeIcon? icon, string text, Vector2 area, bool on) {
            var pressed = Look.ActionButton(id, icon, text, area, on, Look.PanelAccent, Look.PanelSelection);
            Outline(on);
            return pressed;
        }
        // (two big ones: each hand on / off - both lit: both hands; never neither. A two-handed sign: both, as it is)
        var big = new Vector2(half, ImGui.GetFrameHeight() * 1.6f);
        bool leftOn = paired || (sides & 1) != 0, rightOn = paired || (sides & 2) != 0;
        ImGui.BeginDisabled(paired);
        if(Toggle("##signleft", Dalamud.Interface.FontAwesomeIcon.HandPointLeft, "Left", big, leftOn)) sides = leftOn ? (rightOn ? 2 : 1) : sides | 1;
        ImGui.SameLine();
        if(Toggle("##signright", Dalamud.Interface.FontAwesomeIcon.HandPointRight, "Right", big, rightOn)) sides = rightOn ? (leftOn ? 1 : 2) : sides | 2;
        ImGui.EndDisabled();
        // (three thinner ones under them)
        var thin = new Vector2((wide - gap * 2) / 3, size.Y);
        if(Toggle("##signanimate", FontAwesomeIcon.Play, "Animate", thin, animate)) animate = !animate;
        ImGui.SameLine();
        var keep = mainConfig.PreserveSign;
        if(Look.ActionButton("##signkeep", keep ? FontAwesomeIcon.Check : null, "Keep Sign", thin, keep,
            Look.Teal, Vector4.Lerp(Look.ActionBackground, Look.Teal, .42f))) {
            mainConfig.PreserveSign = !keep;
            Save();
        }
        Outline(keep);
        if(ImGui.IsItemHovered()) PluginTip.Text("Resume this sign when switching Slappy back on, and keep it through Stop All. Logging out or unloading always lowers your hands.");
        ImGui.SameLine();
        if(Toggle("##signface", null, "Matching Face", thin, face)) face = !face;
        if(ImGui.IsItemHovered()) PluginTip.Text("Use the gesture's expression until the hands lower. Pair emotes use your choice when you join.");
        var config = mainConfig;
        var eyes = IdleLookFor(config.IdleFace);
        var mouth = config.IdleFaceCombine ? IdleLookFor(config.IdleFaceMouth) : null;
        if(eyes != null || mouth != null)
            Look.ExpressionNotice(wide, eyes != null && mouth != null && eyes != mouth ? "Combined face active" : "Face active: " + (eyes ?? mouth)!.Style.Name,
                "Lowering hands keeps your idle face.\nChoose None in Face to clear it.");
        pairEmotes.DuoStatus(wide, thin, Look.PanelSelection);
        var tab = new Vector2(half, size.Y);
        if(Toggle("##gestures", FontAwesomeIcon.HandPaper, "Gestures", tab, !pairs)) pairs = false;
        ImGui.SameLine();
        if(Toggle("##pairemotes", FontAwesomeIcon.UserFriends, "Pair Emotes", tab, pairs)) pairs = true;
        if(pairs && pairEmotes.DuoNote is { Length: > 0 } note)
            Look.ExpressionNotice(wide, "Pair Emotes", note);
        ImGui.SetNextItemWidth(wide);
        var filtered = pairs ? ImGui.InputTextWithHint("##pairsearch", "Search...", ref pairSearch, 64)
                             : ImGui.InputTextWithHint("##gesturesearch", "Search...", ref gestureSearch, 64);
        var query = (pairs ? pairSearch : gestureSearch).Trim();
        bool Matches(int i) => selection.SignShown((Gesture)i) && GestureNames[i].Contains(query, StringComparison.OrdinalIgnoreCase);
        var any = false;
        void Group(string title, FontAwesomeIcon icon, Gesture first, Gesture last) {
            var column = 0;
            for(var i = (int)first; i <= (int)last; i++) {
                if(!Matches(i)) continue;
                if(column == 0) {
                    if(any) ImGui.Spacing();
                    any = true;
                    var available = ImGui.GetContentRegionAvail().X;
                    if(first == Gesture.InAndOut) {
                        var reserve = 6.5f * em;
                        Look.PanelHeading(title, icon, available - reserve - gap);
                        ImGui.SameLine();
                        ImGui.BeginDisabled(!face);
                        if(Look.PanelChoice("Tongue", reserve, tongue)) tongue = !tongue;
                        ImGui.EndDisabled();
                        if(ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                            PluginTip.Text("Include tongue movement with Matching Face.");
                    } else Look.PanelHeading(title, icon, available);
                }
                if(column++ % 2 == 1) ImGui.SameLine();
                var sign = (Gesture)i;
                var picked = kind == sign;
                var devOnly = DevOnlySign(sign);
                var accent = devOnly ? new Vector4(1, .4f, .4f, 1) : Look.PanelAccent;
                if(Look.ActionButton("##gesture" + i, SignIcon(sign), GestureNames[i], size, picked, accent,
                    devOnly ? Vector4.Lerp(Look.ActionBackground, accent, .42f) : Look.PanelSelection) && !quickBar.Dragging)
                    kind = picked ? Gesture.None : sign;
                quickBar.DragFrom("sign:" + sign);
                Look.PanelOutline(picked);
                if(ImGui.IsItemHovered()) PluginTip.Show(GestureNames[i], sign switch {
                    Gesture.InAndOut => "Both hands. The right index slides through a loop on the left.",
                    Gesture.MouthStroke => "A loose grip moving back and forth in front of the lips.",
                    Gesture.LipTease => "Rest a fingertip on the lower lip.",
                    Gesture.LipV => "Frame the lips with two fingers.",
                    _ => null
                }, (picked ? "Lower hands" : "Select gesture", "LMB"));
            }
        }

        var listTop = ImGui.GetCursorPosY();
        if(ImGui.BeginChild(pairs ? "##pairlist" : "##signlist", new Vector2(wide, ListHeight()), false)) {
            if(filtered) ImGui.SetScrollY(0);
            if(pairs) pairEmotes.DrawDuoMenu(size, query, emoteSwitch, devKey.IsDev());
            else {
                Group("One hand", FontAwesomeIcon.HandPointer, Gesture.Wave, Gesture.MiddleFinger);
                Group("Two hands", FontAwesomeIcon.Hands, Gesture.Heart, Gesture.Prayer);
                if(SelfActor() is { } me && SignAllowed(me.Address, Gesture.InAndOut))
                    Group("Suggestive", FontAwesomeIcon.Smile, Gesture.InAndOut, Gesture.LipV);
                Group("Everyday", FontAwesomeIcon.Sun, Gesture.Salute, Gesture.ThumbsDown);
                Group("Expressive", FontAwesomeIcon.TheaterMasks, Gesture.FingerHeart, Gesture.PinkyPromise);
                Group("Poses", FontAwesomeIcon.User, Gesture.CrossedArms, Gesture.CheekHook);
                if(!any) ImGui.TextDisabled("No matching gestures.");
            }
        }
        ImGui.EndChild();
        var footerStart = ImGui.GetCursorPosY();
        if(kind == Gesture.Point) signs.DrawPointMode();
        else signs.CancelPointPick();
        if(paired != PairedSign(kind) || SuggestiveSign(s.Kind) != SuggestiveSign(kind))
            height = width = reach = tilt = 0;
        Look.PanelHeading(kind == Gesture.None ? "Position" : edits.Has(kind) ? "Position · Custom" : "Position · Default", FontAwesomeIcon.ArrowsAlt, wide);
        ImGui.TextDisabled(kind == Gesture.None ? "Pick a gesture to pose it." : "Hover a raised hand or elbow to move it.");
        if(kind != Gesture.None && ImGui.IsItemHovered())
            PluginTip.Show("Pose", "Saved per gesture and hand.", ("Move", "LMB + drag"), ("Rotate", "RMB + drag"), ("Roll", "Shift + RMB"), ("Depth", "Wheel"),
                (PairedSign(kind) ? "Both hands together" : "Mirror other hand", "Ctrl"), ("Swing elbow", "LMB + drag the elbow"));
        ImGui.BeginDisabled(kind == Gesture.None);
        if(Look.ToolButton("Reset position", FontAwesomeIcon.Redo, half, Look.PanelAccent,
            hint: "Restore the hand positions for this gesture.")) {
            height = width = reach = tilt = 0;
            edits.Reset(kind);
        }
        Look.PanelOutline(false);
        ImGui.EndDisabled();
        ImGui.SameLine();
        ImGui.BeginDisabled(kind == Gesture.None && !pairEmotes.DuoOn);
        if(Look.ToolButton("Lower hands", FontAwesomeIcon.HandPaper, half, Look.Coral)) {
            pairEmotes.Stop();
            if(PairedSign(kind) || SuggestiveSign(kind)) height = width = reach = tilt = 0;
            kind = Gesture.None;
        }
        Look.PanelOutline(false);
        ImGui.EndDisabled();
        MeasureFooter(listTop, footerStart);
        if(kind != s.Kind || sides != s.Sides || animate != s.Animate || face != s.Face || tongue != s.Tongue ||
            height != s.Height || width != s.Width || reach != s.Reach || tilt != s.Tilt)
            selection.Raise(new(kind, sides, animate, height, width, reach, tilt, face, tongue));
    }
}
