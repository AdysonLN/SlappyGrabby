using System;
using System.Numerics;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace GrabbySlappy;

/// <summary>Learns whether the game applies draw offsets in world or character-facing space and writes adjusted offsets.</summary>
internal sealed class DrawOffset {
    private Vector3 lastWritten;
    private int mode, lastVote, votes;
    private float mapAngle, noShowFor, writtenFacing;
    private bool mapKnown;

    internal float WrittenY => lastWritten.Y;
    internal int Mode => mode;   // 0 not known yet, 1 in world directions, 2 turned with them

    private static (float Angle, int Vote) Reading(Vector3 shown, Vector3 written, float facing) {
        var angle = WrapPi(MathF.Atan2(shown.X, shown.Z) - MathF.Atan2(written.X, written.Z));
        var vote = MathF.Abs(angle) < 0.35f ? 1 : MathF.Abs(WrapPi(angle - facing)) < 0.35f ? 2 : 0;
        return (angle, vote);
    }

    internal unsafe int? Learn(GameObjectStruct* obj, Vector3 real, bool still) {
        // which way an offset comes out for them: what the game drew against where they stand - both as of now (their
        // moving doesn't muddle it) - against what was written
        // (learned only while they stand still - another player's drawn spot is smoothed over the network while they
        // move, so drawn and real don't line up then; and it's one of the two ways the game does it: plain world
        // directions, or turned with their facing - settled after three readings agree; till then, plain world)
        if(obj->DrawObject != null && still && mode == 0) {
            var shown = Horizontal((Vector3)obj->DrawObject->Object.Position - real);
            var written = Horizontal(lastWritten);
            if(written.Length() > 0.1f && shown.Length() > written.Length() * 0.5f) {
                var (_, vote) = Reading(shown, written, obj->Rotation);
                if(vote != 0 && vote == lastVote) votes++; else { lastVote = vote; votes = vote != 0 ? 1 : 0; }
                if(votes >= 3) { mode = vote; return vote; }
            }
        }
        return null;
    }

    internal unsafe void Write(GameObjectStruct* obj, Vector3 wanted) =>
        WriteTurned(obj, wanted, mode == 2 ? obj->Rotation : 0);

    private unsafe void WriteTurned(GameObjectStruct* obj, Vector3 wanted, float turnBack) {
        var write = Vector3.Transform(Horizontal(wanted), Quaternion.CreateFromAxisAngle(Vector3.UnitY, -turnBack));
        write.Y = wanted.Y;
        obj->SetDrawOffset(write.X, write.Y, write.Z);
        lastWritten = write;
    }

    /// <summary>True if the offset has stayed invisible long enough to move an NPC instead.</summary>
    internal bool LearnLed(Vector3 shown, float realStep, float dt) {
        // (their real spot moving under it: what's drawn and what's real don't line up this frame)
        if(realStep > 0.02f) return false;
        var written = Horizontal(lastWritten);
        if(written.Length() > 0.1f) {
            if(shown.Length() < written.Length() * 0.2f) {
                noShowFor += dt;
                return noShowFor > 0.4f;
            }
            if(mode == 0) {
                noShowFor = 0;
                LearnTurn(shown, written);
            }
        }
        return false;
    }

    internal void LearnLeader(Vector3 shown, float realStep) {
        var written = Horizontal(lastWritten);
        if(mode == 0 && realStep < 0.02f && written.Length() > 0.1f && shown.Length() > written.Length() * 0.2f)
            LearnTurn(shown, written);
    }

    private void LearnTurn(Vector3 shown, Vector3 written) {
        var (angle, vote) = Reading(shown, written, writtenFacing);
        mapAngle = mapKnown ? mapAngle + WrapPi(angle - mapAngle) * 0.3f : angle;
        mapKnown = true;
        // Any three clear readings count. Till then the offset follows the angle seen so far.
        if(vote != 0 && ++votes >= 3) mode = vote;
    }

    internal void ResetLeader() {
        lastWritten = Vector3.Zero;
        // Keep the last angle until the new leader gives us a reading of their own.
        mapKnown = false;
        mode = votes = 0;
    }

    internal unsafe void WriteLed(GameObjectStruct* obj, Vector3 wanted, float facing, float swimDrop) {
        var turnBack = mode == 1 ? 0 : mode == 2 ? facing : mapAngle;
        writtenFacing = facing;
        wanted.Y += swimDrop;
        WriteTurned(obj, wanted, turnBack);
    }
}
