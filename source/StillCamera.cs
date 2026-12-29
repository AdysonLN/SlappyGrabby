using System;

namespace GrabbySlappy;

/// <summary>The game's "Standard Type Camera Auto-adjustment" on Never while something of ours has you walk or turn, and yours back after.</summary>
// It swings the camera round behind you whenever you move, or all the time. Walked sideways beside somebody, turned with them on the spot or round a
// table to your shot, the camera went after every bit of it. (how it's switched: LentSetting.cs, and what's handed in too)
/// <param name="who">The character that's there, 0: none.</param>
internal sealed class StillCamera(Settings settings, Action save, Func<ulong> who, StillCamera.Game game) {
    /// <param name="Gamepad">Playing with one: the game keeps all of these settings a second time for it.</param>
    /// <param name="Value">The setting (null: it can't be read), and Set: changed.</param>
    internal readonly record struct Game(Func<bool> Gamepad, Func<uint?> Value, Action<uint> Set);

    internal const string Name = "KeyboardCameraInterpolationType";   // (as the game calls it)
    internal const uint OnlyMoving = 0, Always = 1, Never = 2;
    private const ulong ByGamepad = 1ul << 63;   // (beside whose: the gamepad's own)

    private readonly LentSetting lent = new(new(me => settings.CameraFollowWas.TryGetValue(me, out var was) ? was : null,
        (me, was) => { settings.CameraFollowWas[me] = was; save(); },
        me => { settings.CameraFollowWas.Remove(me); save(); }),
        // (something newer than these three: left alone)
        Never, () => who() is > 0 and var me ? game.Gamepad() ? me | ByGamepad : me : 0, new(() => game.Value() is <= Never and var its ? its : null, game.Set));

    /// <summary>(Every frame, the plugin off too.)</summary>
    internal void Tick(double now, bool moved) => lent.Tick(now, moved);

    /// <summary>(Turned off, unloading) yours again, now.</summary>
    internal void GiveBack() => lent.GiveBack();
}
