using System;
using System.Numerics;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace GrabbySlappy;

internal sealed class DrawOffset {
    private Vector3 lastWritten;
    private int mode, lastVote, votes;
    private float mapAngle, noShowFor, writtenFacing;
    private bool mapKnown;

    internal float WrittenY => lastWritten.Y;
    internal int Mode => mode;   // 0 not known yet, 1 in world directions, 2 turned with them

    internal unsafe int? Learn(GameObjectStruct* obj, Vector3 real, bool still) {
        // which way an offset comes out for them: what the game drew against where they stand - both as of now (their
        // moving doesn't muddle it) - against what was written
        // (learned only while they stand still - another player's drawn spot is smoothed over the network while they
        // move, so drawn and real don't line up then; and it's one of the two ways the game does it: plain world
        // directions, or turned with their facing - settled after three readings agree; till then, plain world)
        if(obj->DrawObject != null && still && mode == 0) {
            var shown = (Vector3)obj->DrawObject->Object.Position - real;
            shown.Y = 0;
            var written = lastWritten;
            written.Y = 0;
            if(written.Length() > 0.1f && shown.Length() > written.Length() * 0.5f) {
                var angle = WrapPi(MathF.Atan2(shown.X, shown.Z) - MathF.Atan2(written.X, written.Z));
                var vote = MathF.Abs(angle) < 0.35f ? 1 : MathF.Abs(WrapPi(angle - obj->Rotation)) < 0.35f ? 2 : 0;
                if(vote != 0 && vote == lastVote) votes++; else { lastVote = vote; votes = vote != 0 ? 1 : 0; }
                if(votes >= 3) { mode = vote; return vote; }
            }
        }
        return null;
    }

    internal unsafe void Write(GameObjectStruct* obj, Vector3 wanted) {
        var angle = mode == 2 ? obj->Rotation : 0;
        var write = Vector3.Transform(new Vector3(wanted.X, 0, wanted.Z), Quaternion.CreateFromAxisAngle(Vector3.UnitY, -angle));
        write.Y = wanted.Y;
        obj->SetDrawOffset(write.X, write.Y, write.Z);
        lastWritten = write;
    }

    /// <summary>True if the offset has stayed invisible long enough to move an NPC instead.</summary>
    internal bool LearnLed(Vector3 shown, float realStep, float dt) {
        var written = Horizontal(lastWritten);
        if(written.Length() > 0.1f) {
            if(realStep > 0.02f) {
                // (their real spot moving under it: what's drawn and what's real don't line up this frame - nothing learned)
            } else if(shown.Length() < written.Length() * 0.2f) {
                noShowFor += dt;
                return noShowFor > 0.4f;
            } else if(mode == 0) {
                noShowFor = 0;
                var angle = WrapPi(MathF.Atan2(shown.X, shown.Z) - MathF.Atan2(written.X, written.Z));
                mapAngle = mapKnown ? mapAngle + WrapPi(angle - mapAngle) * 0.3f : angle;
                mapKnown = true;
                // which it is: plain world directions, or turned with their facing (then it's followed exactly as
                // they turn, not learned behind it)
                if(mode == 0) {
                    var vote = MathF.Abs(angle) < 0.35f ? 1 : MathF.Abs(WrapPi(angle - writtenFacing)) < 0.35f ? 2 : 0;
                    if(vote != 0 && ++votes >= 3) mode = vote;
                }
            }
        }
        return false;
    }

    internal unsafe void WriteLed(GameObjectStruct* obj, Vector3 wanted, float facing, float swimDrop) {
        var turnBack = mode == 1 ? 0 : mode == 2 ? facing : mapAngle;
        var write = Vector3.Transform(Horizontal(wanted), Quaternion.CreateFromAxisAngle(Vector3.UnitY, -turnBack));
        writtenFacing = facing;
        write.Y = wanted.Y + swimDrop;
        obj->SetDrawOffset(write.X, write.Y, write.Z);
        lastWritten = write;
    }
}
