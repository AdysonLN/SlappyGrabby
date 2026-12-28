using System.Numerics;
using static SlappyProps.PropTurns;
using static SlappyProps.SceneMath;

namespace SlappyProps;

// Worked out offline ("Rp smokes and beer"): where two hands meet over something, off the middle of the shoulders, the chest's way, x to the first
// one's own side; how each thing's turned there; which side of it its hand's on. The easiest there is for both arms at once. (Snip, FromSix, FromCans,
// FromBag: looked for on the arms as they're posed, a full chest there too: neither forearm through it.)
public sealed partial class PropScene
{
    internal static class TwoHands
    {
        internal static readonly Meet Snip=new(new(-0.0140f,-0.3034f,0.2231f),new(0.1681f,0.1847f,-0.0107f,0.9683f),new(-0.8319f,-0.2138f,0.5121f),new(0.8309f,0.1919f,0.4360f,0.2875f),new(-0.3583f,0.8741f,0.3279f));
        internal static readonly Meet Tab=new(new(0.0234f,-0.1212f,0.2658f),new(-0.1961f,-0.6792f,-0.6795f,0.1962f),new(-0.8660f,0.0002f,-0.5000f),new(-0.8302f,0.2194f,0.0000f,0.5124f),new(0.6822f,-0.4854f,-0.5468f));   // (0 and 0)
        internal static readonly Meet Crown=new(new(0.0300f,-0.1900f,0.2900f),new(-0.6420f,-0.2090f,0.0000f,0.7376f),new(-0.8660f,0.0002f,-0.5000f),new(0.7074f,0.0001f,0.0001f,0.7068f),new(0.9239f,-0.0001f,0.3827f));   // (1 and 2)
        internal static readonly Meet FromCans=new(new(0.0162f,0.0600f,0.4950f),new(-0.0950f,0.7007f,0.7007f,0.0950f),new(0.7724f,-0.5787f,0.2617f),new(-0.7071f,0.0000f,0.0000f,0.7071f),new(0.9641f,0.0000f,-0.2656f));
        internal static readonly Meet FromMatches=new(new(-0.0039f,-0.1676f,0.3015f),new(-0.0712f,0.7034f,0.7035f,0.0715f),new(-0.9796f,0.0004f,-0.2008f),new(-0.0712f,0.7034f,0.7035f,0.0715f),new(0.7934f,-0.0002f,-0.6088f));   // (0 and 0)
        internal static readonly Meet Stir=new(new(0.0216f,-0.2008f,0.2935f),new(-0.7071f,0.0000f,0.0000f,0.7071f),new(-0.8660f,0.0000f,-0.5000f),new(-0.8019f,-0.0653f,0.0000f,0.5939f),new(0.7910f,-0.1212f,-0.5997f));   // (0 and 0)
        internal static readonly Meet Straw=new(new(0.0170f,-0.1969f,0.2913f),new(-0.7071f,0.0000f,0.0000f,0.7071f),new(-0.8660f,0.0000f,-0.5000f),new(-0.8392f,0.0308f,-0.0478f,0.5408f),new(0.7882f,-0.3336f,-0.5171f));   // (0 and 0)
        internal static readonly Meet Dress=new(new(0.0256f,-0.2005f,0.2816f),new(-0.7071f,0.0000f,0.0000f,0.7071f),new(-0.8660f,0.0000f,-0.5000f),new(-0.5669f,0.7379f,0.0000f,0.3662f),new(0.6158f,-0.7879f,0.0078f));   // (0 and 0)
        internal static readonly Meet Heat=new(new(-0.0240f,-0.1152f,0.2894f),new(-0.4646f,-0.5331f,-0.5330f,0.4646f),new(-0.6088f,-0.0001f,-0.7934f),new(-0.7547f,-0.0007f,-0.0008f,0.6561f),new(1.0000f,0.0000f,0.0021f));   // (1 and 1)
        internal static readonly Meet Strike=new(new(0.0128f,-0.1913f,0.2982f),new(-0.1712f,-0.7500f,0.0000f,0.6389f),new(-0.2376f,-0.9674f,0.0874f),new(-0.6993f,-0.0279f,-0.1056f,0.7065f),new(0.9762f,-0.1102f,0.1870f));   // (1 and 1)
        internal static readonly Meet FromSix=new(new(0.0048f,0.0110f,0.4960f),new(-0.0495f,0.7054f,0.7054f,0.0495f),new(0.0753f,-0.9906f,0.1144f),new(-0.7071f,0.0000f,0.0000f,0.7071f),new(0.1100f,0.0000f,0.9939f));
        internal static readonly Meet FromBox=new(new(0.0636f,-0.2001f,0.2450f),new(0.1590f,0.6890f,0.6890f,-0.1590f),new(-0.5000f,0.0000f,0.8660f),new(0.2249f,0.0000f,0.9744f,-0.0000f),new(0.8989f,0.0000f,-0.4382f));   // (17 and 0)
        internal static readonly Meet Pop=new(new(0.0387f,-0.0851f,0.2693f),new(-0.7069f,0.0002f,-0.0002f,0.7073f),new(-0.8660f,0.0007f,-0.5000f),new(-0.8878f,0.3704f,-0.2519f,0.1052f),new(0.7861f,0.3827f,0.4854f));   // (0 and 0)
        internal static readonly Meet FromBag=new(new(0.0534f,-0.2568f,0.2824f),new(-0.7028f,0.0777f,0.0777f,0.7028f),new(-0.2756f,0.3637f,-0.8898f),new(-0.7071f,0.0000f,0.0000f,0.7071f),new(0.9875f,0.0000f,0.1578f));
        // Where what's only held is held (off the shoulder, arm lengths, x to its own side), and how it's turned there.
        internal static readonly System.Collections.Generic.Dictionary<string,(Vector3 At,Quaternion Turn)> Idle=new()
        {
        ["rp_cutter"]=(new(0.021f,-0.401f,0.625f),new(-0.5635f,-0.4193f,-0.4271f,0.5694f)),
        ["rp_matchbox"]=(new(0.031f,-0.420f,0.621f),new(-0.7037f,0.0710f,0.0759f,0.7028f)),
        ["rp_match"]=(new(0.030f,-0.400f,0.620f),new(-0.7071f,0.0000f,0.0000f,0.7071f)),
        ["rp_torch"]=(new(0.029f,-0.420f,0.620f),new(-0.7056f,-0.0614f,-0.0618f,0.7032f)),
        ["rp_spoon"]=(new(0.030f,-0.420f,0.620f),new(-0.7071f,0.0000f,0.0000f,0.7071f)),
        ["rp_cigarbox"]=(new(0.042f,-0.440f,0.340f),new(-0.7069f,0.0184f,0.0184f,0.7069f)),
        ["rp_pizzabox"]=(new(-.180f,-.420f,.640f),new(0,.7071f,.7071f,0)),
        ["rp_ashtray"]=(new(0.042f,-0.386f,0.283f),new(-0.7071f,0.0000f,0.0000f,0.7071f)),
        ["rp_ashtray_big"]=(new(0.050f,-0.386f,0.350f),new(-0.7071f,0.0000f,0.0000f,0.7071f)),
        ["rp_six_amber"]=(new(0.215f,-0.940f,0.144f),new(-0.5042f,0.4957f,0.4957f,0.5042f)),
        ["rp_six_lager"]=(new(0.215f,-0.940f,0.144f),new(-0.5042f,0.4957f,0.4957f,0.5042f)),
        ["rp_six_dry"]=(new(0.215f,-0.940f,0.144f),new(-0.5042f,0.4957f,0.4957f,0.5042f)),
        ["rp_six_stout"]=(new(0.215f,-0.940f,0.144f),new(-0.5042f,0.4957f,0.4957f,0.5042f)),
        // (food: up and back a little, its top ahead - as it is at the mouth, an elbow's bend away)
        ["rp_sandwich"]=(new(.030f,-.350f,.620f),Ahead(2,26)),
        // (what's on it stays on it: flat, across before them. "Grip fixes")
        ["rp_burger"]=(new(-.010f,-.130f,.540f),OntoIt(new(-0.717f,-0.087f,0.692f))),
        ["rp_donut"]=(new(.030f,-.350f,.620f),Ahead(2,26)),
        ["rp_cookie"]=(new(.030f,-.350f,.620f),Ahead(2,26)),
        ["rp_onigiri"]=(new(.030f,-.350f,.620f),Ahead(2,26)),
        ["rp_chocolate"]=(new(.030f,-.350f,.620f),Ahead(2,26)),
        ["rp_crisp"]=(new(.030f,-.350f,.620f),Ahead(2,26)),
        ["rp_popcorn_bit"]=(new(.030f,-.350f,.620f),Ahead(2,26)),
        ["rp_fry"]=(new(.030f,-.350f,.620f),Ahead(2,26)),
        ["rp_pizza"]=(new(.000f,-.140f,.540f),OntoIt(new(-0.657f,-0.191f,0.729f))),
        ["rp_hotdog"]=(new(.030f,-.420f,.560f),Onto(Z,-Y,new(-.85f,.20f,.45f),Y)),
        ["rp_taco"]=(new(.030f,-.400f,.560f),Onto(Z,-Y,new(-.80f,.24f,.52f),Y)),
        ["rp_apple"]=(new(.030f,-.400f,.600f),Rot(Y,-2.62f)*Upright),
        // (braced against the shoulder, ready to go up to the eye)
        ["rp_newscam"]=(new(.110f,-.240f,.540f),Rot(Y,-.10f)*Rot(X,-.10f)*Upright),
        };
    }
}
