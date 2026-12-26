namespace GrabbySlappy;

// For those who are still a part of Plugin and ask for what a leash, a phone, a toy, a liquid is drawn with. Goes with the last of them (6.4q).
public sealed partial class Plugin {
    private void WantLeashActor(nint holder, nint leashed, string look) => propModels.Want(holder, leashed, look);
    private nint LeashActorOf(nint holder, nint leashed) => propModels.Of(holder, leashed);
    private nint StandInOf(nint holder, nint leashed) => propModels.StandInOf(holder, leashed);
    private bool StandInChecked(nint holder, nint leashed) => propModels.StandInChecked(holder, leashed);
    private void ShowStandIn(nint actor, nint holder, nint leashed) => propModels.ShowStandIn(actor, holder, leashed);
    private bool StandInFor(nint holder, nint slot, string? look, System.Numerics.Vector3 at, float size, float? fade, out StandInFrame stand, [System.Runtime.CompilerServices.CallerMemberName] string reader = "") =>
        propModels.StandInFor(holder, slot, look, at, size, fade, out stand, reader);
    private void HideNow(nint owner, nint slot) => propModels.HideNow(owner, slot);
    private bool IsStandIn(nint obj) => standIns.IsStandIn(obj);
}
