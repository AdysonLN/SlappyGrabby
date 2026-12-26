using System;
using System.Numerics;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace GrabbySlappy;

internal sealed class DrawOffset {
    private Vector3 lastWritten;
    private int mode, lastVote, votes;

    internal float WrittenY => lastWritten.Y;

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
}
