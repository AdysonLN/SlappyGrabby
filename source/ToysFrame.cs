namespace GrabbySlappy;

/// <summary>Your own toys, frame by frame: what they're told of the stop key, a pair's remote and the wand.</summary>
internal sealed class ToysFrame(Settings config, Keys keys, OwnToys ownToys, ToyRemote toyRemote, ToyPosing toyPosing) {
    internal void Update() => ownToys.Tick(new ToyInput(config.ToysOn && keys.PanicKeyDown(config.ToysStopKey), keys.Capturing != 0 || keys.Typing && !StopsWhileTyping(config.ToysStopKey, ModsDown()),
        toyRemote.Felt, toyPosing.WandTicks, toyPosing.WandTaken, toyPosing.WandGiven));
}
