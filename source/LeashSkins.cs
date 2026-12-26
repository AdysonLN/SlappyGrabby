using System.Numerics;

namespace GrabbySlappy;

// The saved settings know this as Plugin.LeashSkinLook. StandInLooks makes the material again when the skin is tuned.
public sealed partial class Plugin {
    /// <summary>One skin's look: the metal (colour, roughness, how metal, how bright its shine, a little glow), the leather.</summary>
    public sealed class LeashSkinLook {
        public Vector3 Metal;
        public float MetalRough, Metalness = 1, Shine = 1, Glow;
        public Vector3 Leather;
        public float LeatherRough = 0.65f;
        public Vector3 LeatherGlow;
        // (a Toybox toy's own colour-table rows, in place of the skin's - never saved)
        [Newtonsoft.Json.JsonIgnore, System.Text.Json.Serialization.JsonIgnore] public float[]? LeatherRow, MetalRow, PlasticRow, LiningRow;

        public LeashSkinLook Copy() => (LeashSkinLook)MemberwiseClone();
    }
}
