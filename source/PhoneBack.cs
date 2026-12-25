using System;
using System.Numerics;

namespace GrabbySlappy;

// The back camera: filming someone. The phone's held up before your chest on the hand's own side, the elbow bent, its back
// square to what's filmed, your head and eyes on its screen. The arm goes round to where you film first; your feet follow
// once it's a way off to a side. The camera itself is at your eyes' height - steady while you
// stand, and with your steps as you walk and run: down as each foot lands, over to the side it lands on.
public sealed partial class Plugin {
    private bool phoneBackKept;                       // ("Me" after the back camera: held as it was there)
    private float phoneBackYaw, phoneBackPitch;       // (the way it films, off the way you face: radians, + to your left / up)
    private bool phoneBackTurning;                    // (your feet following it round)
    private Vector3 phoneBackHead, phoneBackHold;     // (steadied: your head off where you stand, the camera off your head - the world's axes)
    private long phoneBackAt;

    /// <summary>The phone's held to film with: the back camera, or "Me" after it.</summary>
    private bool PhoneFilming => phoneCam == 1 || phoneCam == 2 && phoneBackKept && !remotePhoneOut;

    /// <summary>The way it films, in your body's frame - as far round as the arm goes.</summary>
    private void AimBackPhone() {
        // (the steps' shake left out: the arm isn't aimed by it)
        var way = GameCameraLook;
        way = FromYawPitch(MathF.Atan2(way.X, way.Z) - cameraTurnSign * phoneShake.X, MathF.Asin(Math.Clamp(way.Y, -1, 1)) - phoneShake.Y);
        var look = Vector3.Transform(way, Quaternion.Inverse(myBackTurn));
        var yaw = MathF.Atan2(look.X, look.Z);
        // (right behind you: on the side it's on already, not back and forth)
        if(MathF.Abs(yaw) > 2.6f && yaw * phoneBackYaw < 0 && MathF.Abs(phoneBackYaw) > 1) yaw = -yaw;
        const float own = 125 * MathF.PI / 180, across = 95 * MathF.PI / 180;   // (the phone hand's own side; the other)
        phoneBackYaw = config.PhoneRightHand ? Math.Clamp(yaw, -own, across) : Math.Clamp(yaw, -across, own);
        phoneBackPitch = MathF.Asin(Math.Clamp(look.Y, -1, 1));
        myPhoneFaces = -FromYawPitch(phoneBackYaw, phoneBackPitch);
    }

    /// <summary>Where the phone's lens is held, from your head (the body's frame).</summary>
    private Vector3 BackPhoneSpot() {
        var side = MyPhoneMirror;
        // (reaching across yourself: nearer, and out in the middle - the arm's shoulder is that much further off)
        var across = Math.Clamp(-phoneBackYaw * side / (60 * MathF.PI / 180), 0, 1);
        var wide = Math.Clamp(phoneBackYaw * side / (90 * MathF.PI / 180), 0, 1);   // (out to its own side: further, or the arm's folded up)
        var reach = Math.Clamp(config.PhoneBack.BackOut, .16f, .66f) - .05f * across + .07f * wide;
        var ahead = MathF.Max(reach * MathF.Cos(phoneBackPitch * .8f), MathF.Min(reach, .24f));
        // (low enough that the wrist isn't bent over to the side: lower still reaching across, and filming down)
        var up = config.PhoneBack.HoldUp - .215f - .12f * across + (phoneBackPitch < 0 ? .42f : .24f) * MathF.Sin(phoneBackPitch);
        return Vector3.Transform(new Vector3(.085f * side * (1 - .9f * across), up, ahead),
            Quaternion.CreateFromAxisAngle(Vector3.UnitY, phoneBackYaw));
    }

    /// <summary>How far to turn you this frame: not at all while the arm and head have it easily, then smoothly right round.</summary>
    private float BackPhoneTurn(float from, float to, float dt) {
        var off = MathF.Abs(WrapAngle(to - from));
        if(off > 32 * MathF.PI / 180) phoneBackTurning = true;
        else if(off < 2 * MathF.PI / 180) phoneBackTurning = false;
        return phoneBackTurning ? TurnToward(from, to, Math.Clamp(off * 5, .5f, 6) * dt) : from;
    }

    /// <summary>The camera (world): at your eyes' height and out in front of them, whichever way you film - not down at the
    /// phone itself, off to a side under the chin (nobody sees the difference; the view's far better). The head's bob is
    /// mostly taken out; it's with you as you walk.</summary>
    private Vector3 BackPhoneLens(Vector3 stands, float scale) {
        var turn = myBackTurn;
        var head = myFaceAt - Vector3.Transform(new Vector3(0, config.PhoneBack.HoldUp, config.PhoneBack.HoldForward), turn) * scale - stands;
        var before = Math.Clamp(config.PhoneBack.BackOut, .16f, .66f) - .05f;
        var hold = Vector3.Transform(new Vector3(0, config.PhoneBack.HoldUp + .062f, 0) +
            new Vector3(MathF.Sin(phoneBackYaw), 0, MathF.Cos(phoneBackYaw)) * before, turn) * scale;
        var now = System.Diagnostics.Stopwatch.GetTimestamp();
        var since = phoneBackAt == 0 ? 1 : (float)((now - phoneBackAt) / (double)System.Diagnostics.Stopwatch.Frequency);
        phoneBackAt = now;
        if(since > .5f || Vector3.Distance(head, phoneBackHead) > 1.5f) { phoneBackHead = head; phoneBackHold = hold; }
        else {
            float flat = 1 - MathF.Exp(-since * 7), up = 1 - MathF.Exp(-since * 4);
            phoneBackHead += (head - phoneBackHead) * new Vector3(flat, up, flat);
            phoneBackHold = Vector3.Lerp(phoneBackHold, hold, 1 - MathF.Exp(-since * 22));
        }
        return stands + phoneBackHead + phoneBackHold + phoneStepShift * scale;
    }

    // ---- the steps

    private Quaternion myBackTurn = Quaternion.Identity;   // (the way your body faces, world: what the hold and the camera go by)
    private volatile bool phoneTurnFree;                   // (stood on your own feet: free to be turned round)
    private volatile float myStepSwing;                    // (your feet: 1 the left all the way ahead, -1 the right)
    private float stepSwingMost;
    private Vector2 phoneShake;                            // (put on the camera's own turn now: round, up - radians)
    private Vector3 phoneStepShift;                        // (...and its place)
    private Vector3 phoneWalkedAt;
    private float phoneWalkSpeed, phoneStepForce;
    private double phoneShakeClock;

    /// <summary>(Bone update) how your feet are, as the game has them: which one's ahead, the way you're going.</summary>
    private unsafe void ReadSteps(Body body, FFXIVClientStructs.Havok.Animation.Rig.hkaPose* pose, Quaternion rootTurn) {
        var swing = 0f;
        if(Read(pose, BoneIndex(body, pose, "j_asi_d_l"), out var left, out _) && Read(pose, BoneIndex(body, pose, "j_asi_d_r"), out var right, out _)) {
            var apart = left - right;
            var going = Vector3.Transform(phoneGoing, Quaternion.Inverse(rootTurn));
            // (ahead: the way you go - backwards and sideways steps too)
            var ahead = SafeNormal(new Vector3(going.X, 0, going.Z), Vector3.UnitZ);
            var along = Vector3.Dot(apart, ahead);
            stepSwingMost = MathF.Max(MathF.Abs(along), stepSwingMost * MathF.Exp(-Math.Clamp(lastDt, 0, .1f) * .8f));
            swing = along / MathF.Max(stepSwingMost, .08f);
        }
        myStepSwing += (Math.Clamp(swing, -1, 1) - myStepSwing) * (1 - MathF.Exp(-Math.Clamp(lastDt, 0, .1f) * 30));
    }
    private Vector3 phoneGoing = Vector3.UnitZ;

    /// <summary>Every frame of the back camera: how fast you go, and the camera moved with your steps and your hand.</summary>
    private unsafe void ShakeBackPhone(Vector3 stands, float dt) {
        var moved = stands - phoneWalkedAt;
        phoneWalkedAt = stands;
        moved.Y = 0;
        if(moved.Length() < 1.5f) {   // (not a teleport)
            phoneWalkSpeed += (moved.Length() / dt - phoneWalkSpeed) * (1 - MathF.Exp(-dt * 10));
            if(moved.Length() > .2f * dt) phoneGoing = SafeNormal(Vector3.Lerp(phoneGoing, Vector3.Normalize(moved), 1 - MathF.Exp(-dt * 12)), phoneGoing);
        }
        // (walking 2.4 a second, running 6)
        var speed = phoneTurnFree ? phoneWalkSpeed : 0;
        var force = speed < .4f ? 0 : speed < 2.4f ? .5f * speed / 2.4f : MathF.Min(.5f + .5f * (speed - 2.4f) / 3.6f, 1.25f);
        phoneStepForce += (force - phoneStepForce) * (1 - MathF.Exp(-dt * 6));
        phoneShakeClock += dt;
        var most = Math.Clamp(config.PhoneShake, 0, 2);
        var t = (float)(phoneShakeClock % 3600);
        float Drift(float a, float b, float c) => (MathF.Sin(t * a) + .6f * MathF.Sin(t * b + 1.3f) + .4f * MathF.Sin(t * c + 4.1f)) * .5f;
        var swing = myStepSwing;
        // (each foot landing: the bottom of the step, quick; between them you're up)
        var landed = swing * swing;
        var down = landed * landed * .6f + landed * .4f;
        var hand = .25f + phoneStepForce;   // (the hand's own unsteadiness: a little of it always)
        const float degree = MathF.PI / 180;
        var round = (swing * phoneStepForce * 1.6f + Drift(1.1f, 2.3f, 5.3f) * .4f * hand) * degree;
        var up = ((.45f - down) * phoneStepForce * 2.7f + Drift(.9f, 2.7f, 6.1f) * .35f * hand) * degree;
        // (zoomed in: less of it, as a phone steadies it - or it'd be all over the place)
        var near = MathF.Tan(.5f * phoneFovNow) / MathF.Tan(.5f * Math.Clamp(config.PhoneFovStart, .05f, 2.5f));
        var kept = most * MathF.Pow(Math.Clamp(near, .02f, 1), .75f);
        PutPhoneShake(new Vector2(round, up) * kept);
        var (right, _) = PhoneAxes(GameCameraLook, Vector3.UnitY);
        phoneStepShift = (right * (-swing * .028f) + Vector3.UnitY * ((.45f - down) * .06f)) * (phoneStepForce * most);
    }

    /// <summary>The shake on the camera's own turn: last frame's taken off, this one's put on - your own turning of it stays.</summary>
    private unsafe void PutPhoneShake(Vector2 shake) {
        var manager = FFXIVClientStructs.FFXIV.Client.Game.Control.CameraManager.Instance();
        var camera = manager != null ? manager->GetActiveCamera() : null;
        if(camera == null || camera->DirVMin > camera->DirVMax) { phoneShake = default; return; }
        camera->DirH = WrapAngle(camera->DirH + shake.X - phoneShake.X);
        var was = camera->DirV;
        camera->DirV = Math.Clamp(was + shake.Y - phoneShake.Y, camera->DirVMin, camera->DirVMax);
        phoneShake = new Vector2(shake.X, phoneShake.Y + camera->DirV - was);   // (at its stop: only as much as went on)
    }

    private void EndPhoneShake() {
        if(phoneShake != default) PutPhoneShake(default);
        phoneShake = default;
        phoneStepShift = default;
        phoneStepForce = phoneWalkSpeed = 0;
    }

    // the wheel's zoom with the back camera: so much closer a notch however far in it is, gliding there
    private float phoneFovGoal = float.NaN, phoneFovGlid = float.NaN;

    private void GlidePhoneZoom(float notches, float dt) {
        // (set by something else since - the strip, the frame's own slider, Reset: that's what it is)
        if(phoneFovNow != phoneFovGlid) phoneFovGoal = float.NaN;
        if(notches != 0) {
            var from = float.IsFinite(phoneFovGoal) ? phoneFovGoal : phoneFovNow;
            phoneFovGoal = Math.Clamp(2 * MathF.Atan(MathF.Tan(.5f * from) * MathF.Pow(.86f, notches)), PhoneFovLow, PhoneFovHigh);
        }
        if(!float.IsFinite(phoneFovGoal)) return;
        float here = MathF.Log(MathF.Tan(.5f * phoneFovNow)), there = MathF.Log(MathF.Tan(.5f * phoneFovGoal));
        if(MathF.Abs(there - here) < .002f) { phoneFovNow = phoneFovGoal; phoneFovGoal = float.NaN; }
        else phoneFovNow = 2 * MathF.Atan(MathF.Exp(here + (there - here) * (1 - MathF.Exp(-dt * 13))));
        phoneFovGlid = phoneFovNow;
    }
}
