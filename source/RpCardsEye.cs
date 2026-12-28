using System;
using System.Numerics;
using SlappyProps;

using static GrabbySlappy.PoolTables;

namespace GrabbySlappy;

// At a card table through your own eyes, looking round as you turn the camera; from straight above; or your own camera, round where you're sat rather than where you'd stand.
internal sealed partial class CardTables {
    internal bool cardEye, cardAbove; private int cardCamFirst; private volatile bool cardCamOn, cardCamThird; private nint cardCamera; private Vector3 cardCamAt; private float cardCamBack, cardCamLift, cardCamSent = float.NaN; private int cardCamTurns;
    private float cardCamMin, cardCamMax, cardCamFar, cardCamYaw, cardCamPitch, cardCamPitchLow, cardCamPitchHigh;

    /// <summary>In first person at a card table: your own head isn't in the way of it (PovHead.cs).</summary>
    internal bool CardInHead => cardEye && cardCamOn;
    internal void CardLook(bool eyes, bool above = false) { cardAbove = above && (cardMine.Length > 0 || Games.Boards.boardMine.Length > 0); cardEye = eyes && !cardAbove && (cardMine.Length > 0 || Games.Boards.BoardSatAt() != null); (cardCamTurns, cardCamFirst) = (45, 12); if(!cardEye && !cardAbove) CardCameraBack(); }

    /// <summary>Seen from straight above: which of the table's in the middle, which way's up on the screen, how far off that is. Your side's the low one, and all of it a little high: your cards and the buttons are down there.</summary>
    internal static (Vector2 Middle, Vector2 Up, float Far) CardFromAbove(CardKind kind, bool hosted, int seat) {
        // (roulette: from where its numbers are to be read, whichever side you're sat at)
        var up = new Vector2(0, seat < 0 && kind != CardKind.Poker ? 1 : kind != CardKind.Poker || CardTable.At(kind, hosted, seat).Edge.Y > .02f ? -1 : 1); var middle = kind == CardKind.Blackjack ? (CardTable.JackFlat + CardTable.JackArc + CardTable.JackDeep) / 2 : 0;
        return (new Vector2(0, middle) - up * .16f, up, kind == CardKind.Roulette ? 2.45f : 2.30f);
    }
    /// <summary>What it's held over just now. Null: nothing to be over.</summary>
    private (Vector3 To, Vector3 Up, float Far)? CardOverAt() {
        if(Games.Boards.boardMine.Length > 0) return Games.Boards.BoardFromAbove(); if(cardMine.Length == 0 || !cardSat || CardItem(cardMine) is not { } item || !cardLives.TryGetValue(cardMine, out var live) || live.Game is not { } g) return null;
        var (middle, up, far) = CardFromAbove(g.Kind, g.Hosted, cardIsDealer ? -1 : g.SeatOf(CardMe)); var table = CardFrameOf(item.P); return (table.World(middle), table.Way(up), far);
    }

    /// <summary>(The UI, every frame) what the camera turns round, how far out it is.</summary>
    internal unsafe void CardCameraHeld() {
        cardCamThird = false; if(cardAbove) { if(phone.IsOut || Client.IsGPosing || CardOverAt() is not { } from) CardCameraBack(); else CardCameraOver(from.To, from.Up, from.Far); return; } var board = Games.Boards.BoardSatAt(); if(board == null && (cardMine.Length == 0 || !cardSat) || phone.IsOut || Client.IsGPosing || SelfActor() is not { } me || !cardSits.TryGetValue(me.Address, out var s) || s.Eye == default || (board ?? CardItem(cardMine)) is not { } item) { CardCameraBack(); return; }
        var manager = FFXIVClientStructs.FFXIV.Client.Game.Control.CameraManager.Instance(); var camera = manager != null ? manager->GetActiveCamera() : null; if(camera == null) return; its.Camera.On();
        if(!cardEye) { CardCameraBack(); (cardCamera, cardCamAt, cardCamThird) = ((nint)camera, s.Eye, true); return; }
        if(s.W < .75f) return; var size = MathF.Max(s.Body.Hips / .94f, .35f);
        CardCameraTaken(camera); cardCamBack = Math.Clamp(.20f * size, .12f, .5f); cardCamAt = s.Eye; camera->DirVMin = -1.25f; camera->DirVMax = .55f;
        // (to begin with: over the table, a little down)
        if(cardCamTurns > 0 && --cardCamTurns % 3 == 0 && GameCamera.LookYaw() is { } looks) { var way = board != null ? Games.Boards.BoardAhead(item, s.Seat, s.High) : CardFrameOf(item.P).Way(CardTableAt(s).Ahead); var by = WrapPi(MathF.Atan2(way.X, way.Z) - looks); if(MathF.Abs(by) < .004f) cardCamTurns = 0; else camera->DirH = WrapPi(camera->DirH + cameraTurnSign * by); camera->DirV = board != null ? -.66f : !cardLives.TryGetValue(s.Key, out var at) || at.Game?.Kind != CardKind.Blackjack ? -.42f : -.54f; }
        camera->MinDistance = camera->MaxDistance = camera->Distance = camera->InterpDistance = cardCamBack; camera->DirV = Math.Clamp(camera->DirV, camera->DirVMin, camera->DirVMax);
    }
    /// <summary>Straight above it, looking down: held there, the wheel brings it nearer and further off, and it's turned as you like once it's come round.</summary>
    private unsafe void CardCameraOver(Vector3 to, Vector3 up, float far) {
        var manager = FFXIVClientStructs.FFXIV.Client.Game.Control.CameraManager.Instance(); var camera = manager != null ? manager->GetActiveCamera() : null; if(camera == null) return; its.Camera.On();
        CardCameraTaken(camera); (cardCamBack, cardCamAt) = (0, to); camera->DirVMin = camera->DirVMax = camera->DirV = -1.50f; (camera->MinDistance, camera->MaxDistance) = (far * .45f, far * 1.4f); if(cardCamFirst > 0) { cardCamFirst--; camera->Distance = camera->InterpDistance = far; }
        if(cardCamTurns > 0 && --cardCamTurns % 3 == 0 && GameCamera.LookYaw() is { } looks) { var by = WrapPi(MathF.Atan2(up.X, up.Z) - looks); if(MathF.Abs(by) < .004f) cardCamTurns = 0; else camera->DirH = WrapPi(camera->DirH + cameraTurnSign * by); }
    }
    /// <summary>It's ours from here: how it was's kept, to be given back.</summary>
    private unsafe void CardCameraTaken(FFXIVClientStructs.FFXIV.Client.Game.Camera* camera) {
        if(!cardCamOn || cardCamera != (nint)camera) {
            CardCameraBack(); (cardCamMin, cardCamMax, cardCamFar, cardCamYaw, cardCamPitch, cardCamPitchLow, cardCamPitchHigh) = (camera->MinDistance, camera->MaxDistance, camera->Distance, camera->DirH, camera->DirV, camera->DirVMin, camera->DirVMax); (cardCamera, cardCamOn, cardCamSent, cardCamLift) = ((nint)camera, true, float.NaN, 0);
        }
        // (what the game puts on top of the height it's given: seen, and taken off)
        if(!float.IsNaN(cardCamSent) && CameraOrbit(out _, out var looksAt) && looksAt.Y - cardCamSent is var added && float.IsFinite(added) && MathF.Abs(added) < 1.5f) cardCamLift += (added - cardCamLift) * (1 - MathF.Exp(-Math.Clamp(lastDt, 0, .1f) * 10));
    }
    private CardTable.Place CardTableAt(CardSitter s) { var g = cardLives.TryGetValue(s.Key, out var live) ? live.Game : null; return CardTable.At(g?.Kind ?? CardKind.Poker, g?.Hosted ?? false, s.Seat); }
    private unsafe void CardCameraBack() {
        cardCamThird = false; if(!cardCamOn) return; cardCamOn = false; var camera = (FFXIVClientStructs.FFXIV.Client.Game.Camera*)cardCamera; if(camera == null) return;
        (camera->DirVMin, camera->DirVMax, camera->MinDistance, camera->MaxDistance) = (cardCamPitchLow, cardCamPitchHigh, cardCamMin, cardCamMax); camera->Distance = camera->InterpDistance = Math.Clamp(cardCamFar, cardCamMin, MathF.Max(cardCamMin, cardCamMax)); (camera->DirH, camera->DirV) = (cardCamYaw, Math.Clamp(cardCamPitch, cardCamPitchLow, MathF.Max(cardCamPitchLow, cardCamPitchHigh)));
    }
    /// <summary>(The game asks what its camera turns round) through your eyes: a point out before them, so it sits in them. Else where you're sat.</summary>
    internal unsafe bool CardCameraPoint(nint camera, Vector3* position) {
        if(camera != cardCamera || position == null || !float.IsFinite(cardCamAt.LengthSquared())) return false;
        if(cardCamOn) { if(!CameraOrbit(out var way, out _)) return false; var at = cardCamAt - way * cardCamBack; at.Y -= cardCamLift; cardCamSent = at.Y; *position = at; return true; }
        if(!cardCamThird) return false; *position = new Vector3(cardCamAt.X, position->Y, cardCamAt.Z); return true;
    }
    /// <summary>Which way you look, from straight across the table: round, up.</summary>
    private Vector2 CardEyeLooks() {
        if(SelfActor() is not { } me || !cardSits.TryGetValue(me.Address, out var s) || CardItem(s.Key) is not { } item || !CameraOrbit(out var way, out _)) return default; var ahead = CardFrameOf(item.P).Way(CardTableAt(s).Ahead); way = -way;
        return new(Math.Clamp(WrapPi(MathF.Atan2(way.X, way.Z) - MathF.Atan2(ahead.X, ahead.Z)), -1.5f, 1.5f), Math.Clamp(MathF.Asin(Math.Clamp(way.Y, -1, 1)), -1.1f, .7f));
    }
}
