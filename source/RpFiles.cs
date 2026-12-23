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
    public static Dictionary<string,string> Stage(string pack, string cache, string look, int version,
        IReadOnlyDictionary<string,PropRig> catalog, Vector3? liquid=null)
    {
        string id=look.Split('/')[0];
        if(!Regex.IsMatch(look, @"\A[a-z0-9_]+/[A-Za-z0-9_-]+(?:\|[a-fA-F0-9]{6})?\z")
            || version<1 || !catalog.TryGetValue(id,out var rig) || rig.Paths.Count!=(rig.Kind=="drink"?7:5))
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
        Add(Root+"model/m8146b0001.mdl","m8146b0001_"+id+".mdl");
        foreach(string suffix in new[]{"n","m","id"})
        {
            var name=$"rp_{id}_{suffix}.tex";
            Add(Root+"texture/"+name,name);
        }
        const string mat=Root+"material/v0001/mt_m8146b0001_a.mtrl";
        string src=Add(mat,"skin_rp_"+id+".mtrl");
        // A drink's own solid material: drawn before the glass, so it's seen through it (glass hides glass behind it).
        const string drink=Root+"material/v0001/mt_m8146b0001_b.mtrl";
        if(rig.Kind=="drink")
        {
            Add(Root+"texture/rp_"+id+"_b_n.tex","rp_"+id+"_b_n.tex");
            src=Add(drink,"skin_rp_"+id+"_b.mtrl");
        }
        Directory.CreateDirectory(cache);
        string dest=Path.GetFullPath(Path.Combine(cache,$"skin_{look.Replace('/','_').Replace('|','_')}_{version}.mtrl"));
        if(liquid is Vector3 rgb && rig.Kind=="drink")
        {
            if(Vector3.Clamp(rgb,default,Vector3.One)!=rgb || !float.IsFinite(rgb.LengthSquared()))
                throw new ArgumentOutOfRangeException(nameof(liquid));
            var data=File.ReadAllBytes(src);
            int table=40+BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(8));
            foreach(int row in new[]{2,3})
                for(int ch=0;ch<3;ch++)
                    BinaryPrimitives.WriteHalfLittleEndian(data.AsSpan(table+64*row+ch*2),(Half)rgb[ch]);
            using var output=new FileStream(dest,FileMode.CreateNew);
            output.Write(data);
        }
        else File.Copy(src,dest,overwrite:false);
        paths[rig.Kind=="drink"?drink:mat]=dest;
        return paths;
    }
}
