#nullable disable
// (from RP_Props/runtime/PropFiles.cs)
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using System.Buffers.Binary;
using System.Numerics;

namespace SlappyProps;

// Call once when creating a local temporary collection. The pack stays mounted.
// Only use a trusted, locally shipped catalog. Do not accept paths over sync.
public static class PropFiles
{
    const string Root = "chara/monster/m8146/obj/body/b0001/";
    /// <summary>A look's ending for the same thing broken.</summary>
    public const string InBits = "bits";
    public static Dictionary<string,string> Stage(string pack, string cache, string look, int version,
        IReadOnlyDictionary<string,PropRig> catalog, Vector3? liquid=null)
    {
        string id=look.Split('/')[0];
        if(!Regex.IsMatch(look, @"\A[a-z0-9_]+/[A-Za-z0-9_-]+(?:\|[a-fA-F0-9]{6})?\z")
            || version<1 || !catalog.TryGetValue(id,out var rig) || (rig.Kind=="drink"?rig.Paths.Count!=9:rig.Paths.Count is not (5 or 9)))   // (nine: something of it's glass)
            throw new ArgumentException("Unknown prop or invalid look");
        var paths=new Dictionary<string,string>();
        string Add(string game,string name)
        {
            if(!rig.Paths.TryGetValue(game,out var file) || file!=name)
                throw new InvalidDataException(game);
            var source=Path.GetFullPath(Path.Combine(pack,"assets",id,name));
            if(!File.Exists(source)) throw new FileNotFoundException(source);
            return paths[game]=source;
        }
        // (in pieces: the same pictures and materials, on a model of its own that's beside the whole one)
        bool bits=look.Split('/','|')[1].EndsWith(InBits,StringComparison.Ordinal);
        if(bits)
        {
            var broken=Path.GetFullPath(Path.Combine(pack,"assets",id,"m8146b0001_"+id+"_bits.mdl"));
            if(rig.Bits.Length==0||!File.Exists(broken))throw new FileNotFoundException(broken);
            paths[Root+"model/m8146b0001.mdl"]=broken;
        }
        else Add(Root+"model/m8146b0001.mdl","m8146b0001_"+id+".mdl");
        foreach(string suffix in new[]{"n","m","id"})
        {
            var name=$"rp_{id}_{suffix}.tex";
            Add(Root+"texture/"+name,name);
        }
        // (milky, or dark as coffee: the same glass with a drink you can't see through)
        bool cloudy=false;
        if(look.Split('/','|')[1].StartsWith("milky",StringComparison.Ordinal)&&rig.Strips!=0)
        {
            var thick=Path.GetFullPath(Path.Combine(pack,"assets",id,$"rp_{id}_c_n.tex"));
            if(File.Exists(thick)){cloudy=true;paths[Root+$"texture/rp_{id}_k.tex"]=thick;}   // (by a name of its own: a loose weapon's pictures are filed once for all of them)
        }
        const string mat=Root+"material/v0001/mt_m8146b0001_a.mtrl";
        // A drink: glass and the drink seen through it in the first, its surface - solid - in the second.
        const string solid=Root+"material/v0001/mt_m8146b0001_b.mtrl";
        var materials=new List<(string Game,string File)>{(mat,Add(mat,"skin_rp_"+id+".mtrl"))};
        if(rig.Paths.Count==9)
        {
            foreach(string suffix in new[]{"n","m","id"})Add(Root+$"texture/rp_{id}_b_{suffix}.tex",$"rp_{id}_b_{suffix}.tex");
            materials.Add((solid,Add(solid,"skin_rp_"+id+"_b.mtrl")));
        }
        if(liquid is Vector3 check && (Vector3.Clamp(check,default,Vector3.One)!=check || !float.IsFinite(check.LengthSquared())))
            throw new ArgumentOutOfRangeException(nameof(liquid));
        Directory.CreateDirectory(cache);
        foreach(var (game,file) in materials)
        {
            string dest=Path.GetFullPath(Path.Combine(cache,$"skin_{look.Replace('/','_').Replace('|','_')}_{version}{(game==solid?"_b":"")}.mtrl"));
            if(liquid.HasValue && (rig.Kind is "drink" or "stream"))
            {
                // The drink's own pair of rows: the second.
                var tint=liquid.Value;
                var data=File.ReadAllBytes(file);
                int table=40+BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(8));
                if(rig.Kind=="drink")DrinkTables.Write(data.AsSpan(table,2048),rig,game==solid,DrinkPaint.Plain(tint));
                else foreach(int row in new[]{2,3})
                    for(int ch=0;ch<3;ch++)
                        BinaryPrimitives.WriteHalfLittleEndian(data.AsSpan(table+64*row+ch*2),(Half)(ch==0?tint.X:ch==1?tint.Y:tint.Z));
                using var output=new FileStream(dest,FileMode.CreateNew);
                output.Write(data);
            }
            else File.Copy(file,dest,overwrite:false);
            if(cloudy&&game==mat)
            {
                var data=File.ReadAllBytes(dest);byte[] from=System.Text.Encoding.ASCII.GetBytes($"/rp_{id}_n.tex"),to=System.Text.Encoding.ASCII.GetBytes($"/rp_{id}_k.tex");
                int at=data.AsSpan().IndexOf(from);if(at>=0){to.CopyTo(data,at);File.WriteAllBytes(dest,data);}
            }
            paths[game]=dest;
        }
        return paths;
    }
}
