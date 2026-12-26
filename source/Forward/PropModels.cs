namespace GrabbySlappy;

// For those who are still a part of Plugin and ask for what a leash, a phone, a toy, a liquid is drawn with. Goes with the last of them (6.4q).
public sealed partial class Plugin {
    private void WantLeashActor(nint holder, nint leashed, string look) => propModels.Want(holder, leashed, look);
    private nint LeashActorOf(nint holder, nint leashed) => propModels.Of(holder, leashed);
}
