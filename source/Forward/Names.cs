namespace GrabbySlappy;

public sealed partial class Plugin {
    private Someone Who(nint actor) => names.Who(actor);
    private Someone Who(RemotePlayer remote) => names.Who(remote.Owner != 0 ? remote.Owner : remote.BoundActor, remote.Uid);
    private string AsOf(nint actor) => names.AsOf(actor);
}
