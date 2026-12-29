#nullable disable
// (from RP_Props/runtime/PropRig.cs)
using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Text.Json;

namespace SlappyProps;

/// <summary>Local translation, rotation, and scale transform for one bone or sub-part of an RP prop.</summary>
public readonly record struct Part(Vector3 Offset, Quaternion Turn, Vector3 Scale)
{
    public static Part Identity => new(Vector3.Zero, Quaternion.Identity, Vector3.One);
    public Vector3 Apply(Vector3 p) => Offset + Vector3.Transform(p * Scale, Turn);
    public static Part Map(Vector3 pivot, Vector3 target, Quaternion rotation, Vector3 scale)
        => new(target - Vector3.Transform(pivot * scale, rotation), rotation, scale);
    public static Part Move(Vector3 delta) => Identity with { Offset = delta };
}

/// <summary>Static geometry, sockets, container profile, and animation metadata loaded for one RP prop type.</summary>
public sealed class PropRig
{
    public string Kind { get; set; } = "";
    public float[] Grip { get; set; } = [];
    public float[][] Bands { get; set; } = [];
    /// <summary>What it breaks into: what each is (glass, a cap, ice, a drop, a wet patch), its middle, how big, which way it's thin, half how thick.</summary>
    public float[][] Bits { get; set; } = [];
    public float[] Joints { get; set; } = [];
    public float[] Hinge { get; set; } = [];
    public float[] Rim { get; set; } = [];
    public float[][] Wall { get; set; } = [];
    public float[] Mouth { get; set; } = [];
    public float[] Head { get; set; } = [];
    public float[] Light { get; set; } = [];
    public float[] Face { get; set; } = [];
    public string[] Colors { get; set; } = [];
    public float[] Tip { get; set; } = [];
    public float[] Cap { get; set; } = [];
    public float[] Lid { get; set; } = [];
    public float[][] Garnish { get; set; } = [];   // what floats in it: for a surface this high (the highest first), where it's moved and how it's turned
    public float[] Box { get; set; } = [];     // least x, y, z, most x, y, z
    public float MaxFill { get; set; }
    public float[][] Inner { get; set; } = [];     // a glass's inside: height, radius
    public float[] Rows { get; set; } = [];        // the heights of the drink's points on it, and how far out past the inside they are
    public float Shell { get; set; }
    public float[] Cross { get; set; } = [];       // not a round one: half its width, half its depth, its corners; a box up to this high, round from there
    public float[][] Ice { get; set; } = [];       // its cubes, each on a bone from 2 on: where, half its size, how it's turned
    public int Strips { get; set; }                // its drink's coloured by height: a pair of rows between each two of its rings (RpLook.cs)
    // ---- beer, cigars, matches, sweets, a hookah (RpKit.cs, RpTaking.cs, RpHose.cs)
    public float Thick { get; set; }               // what goes between the lips: half how thick
    public float[] Burns { get; set; } = [];       // a cigar: how long it is, how short it gets, how long its ash
    public float[][] Thins { get; set; } = [];     // one that burns down: where each piece of its paper begins, how thick it is there (its end last)
    public float Sleeve { get; set; }              // ...how long it\'s charred; how far under that what\'s burnt goes, its end, its coal once it\'s out
    public float Under { get; set; }
    public float Tuck { get; set; }
    public float Sinks { get; set; }
    public float[] Burn { get; set; } = [];        // a match: where it's made charred from, its head, how far down it burns
    public int Holds { get; set; }                 // how many are in it...
    public string Gives { get; set; } = "";        // ...of what
    public float[] Heap { get; set; } = [];         // a bag, a tub: what's in it as one leaf - its bone, how high that lies full and all but empty, how much narrower it is there (across, ahead)
    public float[][] Slots { get; set; } = [];     // ...and where each stands
    public float Neck { get; set; }                // (bottles: they're lifted out. Cans: pulled down off their plate)
    public float Slide { get; set; }               // a matchbox's tray: how far it goes
    public float[] Strike { get; set; } = [];      // ...the middle of the side that's struck on
    public float[] Rings { get; set; } = [];       // a cutter's: how far out each ring is, how wide inside
    public float Travel { get; set; }              // ...and how far it comes in
    public float[][] Rests { get; set; } = [];     // an ashtray's: where in the rim, and which way out
    public float CutR { get; set; }                // ...how wide each is (half)
    public float Floor { get; set; }
    public float[] Sweet { get; set; } = [];       // a sweet: its middle, how big (half)
    public int Bulky { get; set; }                 // ...too big to be kept in a mouth
    public float[] Tab { get; set; } = [];         // a can that's shut: where its ring's riveted
    public float[][] Ports { get; set; } = [];     // a hookah's: where its hoses go in, which way they come out
    public float[][] Hooks { get; set; } = [];     // ...where the end of each hangs, which way the mouthpiece goes on
    public float[] Coals { get; set; } = [];
    public float[][] Water { get; set; } = [];
    public float[] Chain { get; set; } = [];       // a hose: how many joints, where it starts behind its mouthpiece, how long it is
    public float[] Bowl { get; set; } = [];        // a bong's: where it burns; how high its smoke can stand; or a bucket that's made hot
    public float[] Air { get; set; } = [];
    public int Quartz { get; set; }
    public float[] Jet { get; set; } = [];         // a torch: which way its flame goes
    public int Many { get; set; }                  // more bones than sixteen, though it's no drink
    public int Solid { get; set; }                 // china, steel: what's in it is only seen from above
    public string[] Tops { get; set; } = [];       // what it can have on it (RpTops.cs)
    public string[] Usual { get; set; } = [];      // ...and has from the start
    public float[] Straw { get; set; } = [];       // a straw's: its foot, where it's over the lip, its end, how thick (half)
    public float[] Cream { get; set; } = [];       // whipped cream: how wide it's made, how high its top is
    public float[][] Sprig { get; set; } = [];     // mint: how far its leaves reach, from low to high (over the fullest it gets)
    public float[] Saucer { get; set; } = [];      // there when it's put down: how thick it is under the cup
    public float[] Spout { get; set; } = [];       // a pot's: where it runs out (over -y, as a glass's lip)
    public float Floats { get; set; }              // what floats in it: how much of it's under (0: ice)
    public string Looks => Pours.Length>0?Pours:Colors[1];
    public string Pours { get; set; } = "";        // what comes out of it, when dark glass makes that look like something else
    // (a can: a drink you never see, through a hole in its lid, on its front - nothing goes in there)
    public bool Can => Kind=="drink" && Rows.Length==0;
    // ---- food, a console (RpSnack.cs)
    public float[][] Bites { get; set; } = [];     // where it's bitten into, one after the other, and which way that looks: to the mouth
    public float[] Up { get; set; } = [];          // ...which way of it is up then
    public float[] Comes { get; set; } = [];       // ...how far from its own hand's side, how far from below (degrees)
    public int Licks { get; set; }                 // the first so many are licks
    public int Lasts { get; set; }                 // something's left at the end: a core, its paper
    public int Small { get; set; }                 // gone at once: a crisp
    public float[] HoldAt { get; set; } = [];      // a console: how far out its two grips are, how far back
    public float[] Screen { get; set; } = [];      // ...half its picture's width and height, its middle
    public float[][] Sticks { get; set; } = [];
    public int Flank { get; set; }                 // lies on its side
    // ---- a bag (RpPurse.cs)
    public float[][] Lugs { get; set; } = [];      // where its strap's on: left and right (one: a loop, both its ends there)
    public float[] Strap { get; set; } = [];       // ...how many bones, how long, its first; how much of its middle is flat, to be held
    public float[] Handle { get; set; } = [];      // or a stiff one: its bone, how far over the rings its bar is, how thick that is (half)
    public float[] Middle { get; set; } = [];
    public float[] Half { get; set; } = [];        // half how wide, deep, high the bag is
    public float[] Front { get; set; } = [];       // how far out its front is: in the middle, more to the sides, round which height, higher up
    public float[][] Hangs { get; set; } = [];     // what dangles: from where, how long each piece is, its first bone, how many; which of the chain's (-1: the bag's)
    public float[] Swag { get; set; } = [];        // a chain across its front: how many bones, how long, its first; from where to where
    public string[] Zones { get; set; } = [];      // a bag's, a pistol's four colours as it comes: the bag, the trim, the metal, the charms; the top, the bottom, the small parts, the glitter
    public float[][] Tints { get; set; } = [];     // which rows of its material each of those is on: how much of it, a little light on top
    public float Strength { get; set; }            // how much of it's alcohol, 0 to 1 (RpStrength.cs has the older ones')
    // ---- a fan, a towel (RpGym.cs, RpTowel.cs)
    public float[] Folds { get; set; } = [];       // a fan's sticks: the first one's bone, how many, how far open it is shut and as it's made (degrees)
    // ---- books, bubbles (RpBooks.cs)
    public float[] Book { get; set; } = [];        // a page: how wide, how high; the pages: how thick; a board: how thick; the hinge; how far the boards stand over
    public float[] Leaves { get; set; } = [];      // the leaves that are turned: their first bone, how many, how many strips each; the ribbon's
    public float[] Cuts { get; set; } = [];        // (where those strips begin, of a page's width)
    public float[] Wand { get; set; } = [];        // where its ring's middle is, how wide; the lid: its foot, how high
    public float[] Tail { get; set; } = [];        // ...its tassel: the cord's bone, where that hangs from, where the tassel does, how long that is
    public float[] Net { get; set; } = [];         // a towel: how wide, how long, how many knots across and along
    // ---- balls, darts, what they're thrown at (RpBalls.cs)
    public float[] Ball { get; set; } = [];        // how big (half), how springy
    public float[] Heights { get; set; } = [];     // a hoop: how much lower its top is, each way it can be
    // ---- a pool table (PoolTables.cs)
    public float[] Rest { get; set; } = [];        // its balls as they're made: where the first is, how far apart, how high
    public float[] Cue { get; set; } = [];         // its cues: where the first one's tip is, how far apart they are, how high; how long
    // ---- fireworks (RpSparks.cs)
    public string Fires { get; set; } = "";        // rocket, cake
    public float[] Muzzle { get; set; } = [];      // ...where it comes out; a battery's tubes: how many in a row, how far apart
    public float[] Tubes { get; set; } = [];
    public float[] Fuse { get; set; } = [];        // ...where its fuse goes in (Coals: its end)
    public bool Lies { get; set; }             // put down on its back, not on its end
    public Dictionary<string,string> Paths { get; set; } = new();
    public static Dictionary<string,PropRig> Load(string file) =>
        JsonSerializer.Deserialize<Dictionary<string,PropRig>>(File.ReadAllText(file),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
    static Vector3 Z(float z) => new(0,0,z);
    static float Unit(float t) => Math.Clamp(t,0f,1f);
    static float Ease(float t) { t = Unit(t); return t*t*(3-2*t); }
    static readonly Vector3 Tiny = new(.0001f);
    public Vector3 Anchor => new(Grip);

    // f is remaining volume divided by the authored full volume.
    // The common pi/3 factor cancels between frusta.
    public (float z,float r) Surface(float f)
    {
        if(f <= 0) return (Bands[0][0], Bands[0][1]);
        if(f >= 1) return (Bands[^1][0], Bands[^1][1]);
        static float Volume(float[] a,float[] b,float u)
        {
            float r = a[1] + (b[1]-a[1])*u;
            return (b[0]-a[0])*u*(a[1]*a[1]+a[1]*r+r*r);
        }
        float left=0;
        for(int i=1;i<Bands.Length;i++) left += Volume(Bands[i-1],Bands[i],1);
        left *= f;
        for(int i=1;i<Bands.Length;i++)
        {
            var a=Bands[i-1]; var b=Bands[i];
            float whole=Volume(a,b,1);
            if(left>whole && i<Bands.Length-1) { left-=whole; continue; }
            float lo=0, hi=1;
            for(int j=0;j<20;j++)
            {
                float u=(lo+hi)*.5f;
                if(Volume(a,b,u)<left) lo=u; else hi=u;
            }
            return (a[0]+(b[0]-a[0])*hi,a[1]+(b[1]-a[1])*hi);
        }
        throw new InvalidDataException("Missing fill profile");
    }

    // seconds is elapsed cue time. Return false to release a finished effect.
    // Reuse a 16-element buffer per active actor. Index by bone suffix.
    public bool Sample(Span<Part> p,float seconds,float fill=1,float open=0,float action=0)
    {
        if(Kind=="fluid") throw new InvalidOperationException("Keep the existing fluid pose driver");
        p[..16].Fill(Part.Identity);
        float t=MathF.Max(0,seconds), a=Ease(action), o=Ease(open);
        switch(Kind)
        {
            case "firework" or "sparkler" or "purse" or "pistol" or "ball" or "dart" or "hoop" or "dartboard" or "race" or "board" or "cards" or "pool" or "book" or "bubbles" or "dumbbell" or "fan" or "towel" or "match" or "cutter" or "matchbox" or "box" or "crate" or "sweet" or "ashtray" or "hookah" or "hose" or "bong" or "spoon" or "food" or "bag" or "console":break;   // (SampleMore)
            case "drink":
                // (the drink itself: DrinkLevel. Here: what floats in it)
                var h=Surface(fill).z;
                if(Garnish.Length>0)
                {
                    int k=0;while(k<Garnish.Length-2 && Garnish[k+1][0]>h)k++;
                    float[] hi=Garnish[k],lo=Garnish[Math.Min(k+1,Garnish.Length-1)];
                    float u=hi[0]-lo[0]>1e-6f?Unit((hi[0]-(fill>0?h:lo[0]))/(hi[0]-lo[0])):1;
                    if(fill<=0){hi=lo=Garnish[^1];}
                    p[14]=new(Vector3.Lerp(new(hi[1],hi[2],hi[3]),new(lo[1],lo[2],lo[3]),u),
                        Quaternion.Normalize(Quaternion.Slerp(new(hi[4],hi[5],hi[6],hi[7]),new(lo[4],lo[5],lo[6],lo[7]),u)),Vector3.One);
                }
                if(Cap.Length>0) p[14]=Part.Move(new(.046f*o*o,0,.052f*o));
                break;
            case "rope":
                Vector3 point=default;
                for(int i=0;i<Joints.Length;i++)
                {
                    float u=i/14f;
                    var q=Quaternion.CreateFromYawPitchRoll(
                        .12f*MathF.Sin(1.7f*t-2.1f*u)+.18f*a,
                        .08f*MathF.Cos(1.2f*t-u),0);
                    p[i+1]=Part.Map(Z(Joints[i]),point,q,Vector3.One);
                    if(i==14) p[0]=p[i+1];
                    else point+=Vector3.Transform(Z(Joints[i+1]-Joints[i]),q);
                }
                // Lock the blended rope point inside the hand as it sways.
                Vector3 correction=Anchor-Vector3.Lerp(p[1].Apply(Anchor),p[2].Apply(Anchor),98f/255);
                for(int j=0;j<16;j++) p[j]=p[j] with { Offset=p[j].Offset+correction };
                break;
            case "lighter":
                if(Hinge.Length!=3)break;
                // The lid over on its hinge, with a little bounce; the wheel round under the thumb.
                var pin=new Vector3(Hinge);
                p[2]=Part.Map(pin,pin,Quaternion.CreateFromAxisAngle(Vector3.UnitY,2.05f*o*(1+.07f*MathF.Sin(MathF.PI*o))),Vector3.One);
                var wheel=new Vector3(-.0098f,0,.0432f);
                p[3]=Part.Map(wheel,wheel,Quaternion.CreateFromAxisAngle(Vector3.UnitY,2.4f*a),Vector3.One);
                break;
            case "pack":
                // The lid back on its hinge.
                var back=new Vector3(Hinge);
                p[2]=Part.Map(back,back,Quaternion.CreateFromAxisAngle(Vector3.UnitX,-1.9f*o*(1+.05f*MathF.Sin(MathF.PI*o))),Vector3.One);
                break;
            case "shaker":
                p[2]=Part.Move(Z(.09f*a));
                p[3]=Part.Move(Z(.09f*a+.063f*o));
                break;
            case "gift":
                p[2]=Part.Move(Z(Lid[2]*1.65f*o));
                p[3]=Part.Move(Z(.038f*a*o));
                break;
            case "lipstick":
                p[3]=Part.Move(new(.044f*Ease((open-.52f)*2.1f),0,.072f*Ease(open*1.9f)));
                p[2]=Part.Move(Z(-.030f*(1-a*o)));
                break;
            case "camera":
                var hinge=new Vector3(Hinge);
                p[3]=Part.Map(hinge,hinge,Quaternion.CreateFromAxisAngle(Vector3.UnitZ,-1.56f*(1-o)),Vector3.One);
                if(a<.5f) p[2]=Part.Identity with { Scale=Tiny };
                break;
            case "vape":
                if(a<.5f) p[2]=Part.Identity with { Scale=Tiny };
                break;
            case "smoke":
                // (its end stays as big as it is on a drag: only brighter - PropSmoke.cs)
                break;
            case "vapor":
                for(int i=0;i<12;i++)
                {
                    float age=t-i*.073f;
                    float u=Unit(age/1.35f);
                    float size=.0001f+(.53f+1.6f*u)*Ease(age/.12f)*Ease((1.35f-age)/.45f);
                    Vector3 drift=new(.067f*u*MathF.Sin(i*.73f+4*u),.04f*u*MathF.Cos(i+.5f*u),.33f*u);
                    p[i+1]=Part.Map(Z(.018f*i),drift,Quaternion.Identity,new(size));
                }
                return seconds>=0 && t<2.16f;
            case "stream":
                // Falls from the lip, then lets go of it: `action` is how long ago the pouring stopped.
                for(int i=0;i<Joints.Length;i++)
                {
                    float fallen=4.9f*t*t+.35f*t, left=action>0?4.9f*action*action+.35f*action:0;
                    float z=-Math.Clamp(-Joints[i],MathF.Min(left,fill),MathF.Min(fallen,fill));
                    float thin=1-.42f*Unit(-z/.22f)+.10f*MathF.Sin(31*t+2.1f*i);
                    if(left>=fill||fallen<=0)thin=.0001f;
                    p[i+1]=Part.Map(Z(Joints[i]),new(.0012f*MathF.Sin(23*t+i),.0012f*MathF.Cos(19*t+1.7f*i),z),Quaternion.Identity,new(thin,thin,1));
                }
                return true;
            case "flash":
                p[1]=Part.Identity with { Scale=new(.0001f+Ease(t/.022f)*Ease((.14f-t)/.118f)) };
                return seconds>=0 && t<.14f;
        }
        return true;
    }

    // rest is a model-space rest transform, q turns authored axes into actor model space.
    // Scale assumes the rest rotation preserves the model Z axis (or uniform scaling).
    public Part Bone(Part rest, Part anim, Vector3 gripModel, Quaternion q, float k) =>
        new(gripModel + Vector3.Transform((anim.Apply(rest.Offset)-Anchor)*k,q),
            Quaternion.Normalize(q*anim.Turn*rest.Turn),rest.Scale*anim.Scale*k);
}
