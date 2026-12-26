#nullable disable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Numerics;

namespace SlappyProps;

// A prop's finished model as it is this moment, made a plain one: every point where its bones have it, all of it on one bone, what isn't
// there left out, pieces of the same material made one. Its pictures and colours are the ones it had. No game in here.
public static class PropBaker
{
    const int Header=68,Declaration=136,ModelHeader=56,Element=32,Lod=60,Mesh=36,Submesh=16,Bounds=32;
    public readonly record struct Made(byte[] File,int Pieces,int Triangles,int Points,int PiecesBefore,int TrianglesBefore);

    static ushort U2(ReadOnlySpan<byte> b,int at)=>BinaryPrimitives.ReadUInt16LittleEndian(b[at..]);
    static uint U4(ReadOnlySpan<byte> b,int at)=>BinaryPrimitives.ReadUInt32LittleEndian(b[at..]);
    static float F4(ReadOnlySpan<byte> b,int at)=>BinaryPrimitives.ReadSingleLittleEndian(b[at..]);
    static void P2(Span<byte> b,int at,int v)=>BinaryPrimitives.WriteUInt16LittleEndian(b[at..],checked((ushort)v));
    static void P4(Span<byte> b,int at,int v)=>BinaryPrimitives.WriteUInt32LittleEndian(b[at..],checked((uint)v));
    static void PF(Span<byte> b,int at,float v)=>BinaryPrimitives.WriteSingleLittleEndian(b[at..],v);

    sealed class Piece{public int Material;public readonly List<byte> Points=new(),Rest=new();public readonly List<ushort> Corners=new();public int Count;}

    /// <param name="parts">Its bones: how each has moved what's on it from where that is in the file.</param>
    /// <param name="many">A drink, or another with bones of many: its points say which by the file's own list. The others' as they're numbered.</param>
    /// <param name="anchor">Where it's held (the model's axes): that's to be its middle.</param>
    public static Made Bake(ReadOnlySpan<byte> mdl,ReadOnlySpan<Part> parts,bool many,Vector3 anchor)
    {
        int declarations=U2(mdl,12),strings=Header+Declaration*declarations,stringSize=(int)U4(mdl,strings+4),head=strings+8+stringSize;
        int meshes=U2(mdl,head+4),attributes=U2(mdl,head+6),submeshes=U2(mdl,head+8),materials=U2(mdl,head+10),bones=U2(mdl,head+12),tables=U2(mdl,head+14);
        int shapes=U2(mdl,head+16),elements=U2(mdl,head+24),shadows=mdl[head+26],lods=head+ModelHeader+Element*elements;
        if(declarations!=meshes||attributes!=0||shapes!=0||shadows!=0||(mdl[head+27]&0x10)!=0||mdl[64]!=1)throw new InvalidOperationException("not one of our models");
        int mesh=lods+3*Lod,after=mesh+Mesh*meshes+Submesh*submeshes,names=after+4*materials,table=names+4*bones;
        int points=(int)U4(mdl,16),corners=(int)U4(mdl,28);
        int first=-1;for(int i=0;i<bones;i++){int at=strings+8+(int)U4(mdl,names+4*i);if(mdl.Slice(at,11).SequenceEqual("j_leash_00\0"u8)){first=(int)U4(mdl,names+4*i);break;}}
        if(first<0)throw new InvalidOperationException("no first bone");
        // (which of them there's nothing of now)
        Span<bool> none=stackalloc bool[256];Span<Quaternion> turns=stackalloc Quaternion[256];
        for(int i=0;i<Math.Min(parts.Length,256);i++){var s=Vector3.Abs(parts[i].Scale);none[i]=MathF.Max(s.X,MathF.Max(s.Y,s.Z))<2e-3f;turns[i]=parts[i].Turn;}
        var pieces=new List<Piece>();int before=0;Vector3 low=new(float.MaxValue),high=new(float.MinValue);Span<byte> point=stackalloc byte[28],rest=stackalloc byte[28];
        for(int m=0;m<meshes;m++)
        {
            int q=mesh+Mesh*m,count=U2(mdl,q),n=(int)U4(mdl,q+4),material=U2(mdl,q+8),of=U2(mdl,q+14),start=(int)U4(mdl,q+16),a=points+(int)U4(mdl,q+20),b=points+(int)U4(mdl,q+24);
            if(mdl[q+32]!=28||mdl[q+33]!=28||mdl[q+35]!=2)throw new InvalidOperationException("its points are laid out another way");
            before+=n/3;int list=table+4*of;list+=4*U2(mdl,list);
            // (the first of its own kind that has room: 65,535 points is the most there can be in one)
            Piece into=null;foreach(var p in pieces)if(p.Material==material&&p.Count+count<=65000){into=p;break;}
            if(into==null)pieces.Add(into=new Piece{Material=material});
            var is_=new int[count];Array.Fill(is_,-1);
            int Point(ReadOnlySpan<byte> file,int i,ReadOnlySpan<Part> parts,ReadOnlySpan<Quaternion> turns,ReadOnlySpan<bool> none,Span<byte> point,Span<byte> rest)
            {
                if(is_[i]!=-1)return is_[i];
                int v=a+28*i,w=b+28*i;var at=new Vector3(F4(file,v),F4(file,v+4),F4(file,v+8));var sum=Vector3.Zero;int most=0,main=0;
                for(int k=0;k<8;k++)
                {
                    int weight=file[v+12+k];if(weight==0)continue;int number=file[v+20+k];
                    int bone=many?U2(file,list+2*number):number switch{14=>0,15=>15,_=>Math.Min(number+1,15)};
                    if(weight>most){most=weight;main=bone;}
                    sum+=(bone<parts.Length?parts[bone].Apply(at):at)*(weight/255f);
                }
                if(main<parts.Length&&none[main])return is_[i]=-2;     // (on a bone there's nothing of)
                sum-=anchor;low=Vector3.Min(low,sum);high=Vector3.Max(high,sum);
                file.Slice(v,28).CopyTo(point);file.Slice(w,28).CopyTo(rest);PF(point,0,sum.X);PF(point,4,sum.Y);PF(point,8,sum.Z);
                point[12..28].Clear();point[12]=255;
                if(main<parts.Length)
                {
                    // (a way out is turned with its bone; squashed, it leans the other way)
                    var s=parts[main].Scale;var way=new Vector3(F4(file,w),F4(file,w+4),F4(file,w+8));way=new(way.X/Safe(s.X),way.Y/Safe(s.Y),way.Z/Safe(s.Z));way=Unit(Vector3.Transform(way,turns[main]));
                    PF(rest,0,way.X);PF(rest,4,way.Y);PF(rest,8,way.Z);
                    var side=new Vector3(file[w+12],file[w+13],file[w+14])/127.5f-Vector3.One;side=Unit(Vector3.Transform(side*s,turns[main]));
                    for(int k=0;k<3;k++)rest[12+k]=(byte)Math.Clamp((int)MathF.Round((side[k]+1)*127.5f),0,255);
                }
                foreach(var x in point)into.Points.Add(x);foreach(var x in rest)into.Rest.Add(x);
                return is_[i]=into.Count++;
            }
            for(int i=0;i+2<n;i+=3)
            {
                int x=Point(mdl,U2(mdl,corners+2*(start+i)),parts,turns,none,point,rest),y=Point(mdl,U2(mdl,corners+2*(start+i+1)),parts,turns,none,point,rest),z=Point(mdl,U2(mdl,corners+2*(start+i+2)),parts,turns,none,point,rest);
                if(x<0||y<0||z<0||x==y||y==z||x==z)continue;
                into.Corners.Add((ushort)x);into.Corners.Add((ushort)y);into.Corners.Add((ushort)z);
            }
        }
        pieces.RemoveAll(p=>p.Corners.Count==0);
        if(pieces.Count==0)throw new InvalidOperationException("nothing of it to be seen");
        pieces.Sort((x,y)=>x.Material.CompareTo(y.Material));
        // ---- the file again
        int count_=pieces.Count,strings_=Header+Declaration*count_,head_=strings_+8+stringSize,lods_=head_+ModelHeader,mesh_=lods_+3*Lod,sub_=mesh_+Mesh*count_,names_=sub_+Submesh*count_,bone_=names_+4*materials,table_=bone_+4,map_=table_+4+4;
        int bounds_=map_+4;int nothing=7-(bounds_&7);bounds_+=1+nothing;   // (so many nothings, said before them: then the boxes round it, on an eighth)
        int data=bounds_+Bounds*5;
        int size=0,indices=0;foreach(var p in pieces){size+=p.Points.Count+p.Rest.Count;indices+=(p.Corners.Count+7)&~7;}
        var o=new byte[data+size+2*indices];var w_=o.AsSpan();
        mdl[..Header].CopyTo(w_);for(int i=0;i<count_;i++)mdl.Slice(Header,Declaration).CopyTo(w_[(Header+Declaration*i)..]);
        P4(w_,4,Declaration*count_);P4(w_,8,data-Header-Declaration*count_);P2(w_,12,count_);
        P4(w_,16,data);P4(w_,20,0);P4(w_,24,0);P4(w_,28,data+size);P4(w_,32,0);P4(w_,36,0);P4(w_,40,size);P4(w_,44,0);P4(w_,48,0);P4(w_,52,2*indices);P4(w_,56,0);P4(w_,60,0);
        mdl.Slice(strings,8+stringSize).CopyTo(w_[strings_..]);mdl.Slice(head,ModelHeader).CopyTo(w_[head_..]);
        P2(w_,head_+4,count_);P2(w_,head_+8,count_);P2(w_,head_+12,1);P2(w_,head_+14,1);P2(w_,head_+24,0);P2(w_,head_+44,2);
        mdl.Slice(lods,3*Lod).CopyTo(w_[lods_..]);P2(w_,lods_+2,count_);
        P4(w_,lods_+44,size);P4(w_,lods_+48,2*indices);P4(w_,lods_+52,data);P4(w_,lods_+56,data+size);
        int at_=0,corner=0,tris=0,total=0;
        for(int i=0;i<count_;i++)
        {
            var p=pieces[i];int q=mesh_+Mesh*i;mdl.Slice(mesh,Mesh).CopyTo(w_[q..]);
            P2(w_,q,p.Count);P4(w_,q+4,p.Corners.Count);P2(w_,q+8,p.Material);P2(w_,q+10,i);P2(w_,q+12,1);P2(w_,q+14,0);P4(w_,q+16,corner);P4(w_,q+20,at_);P4(w_,q+24,at_+p.Points.Count);P4(w_,q+28,0);
            p.Points.CopyTo(o,data+at_);p.Rest.CopyTo(o,data+at_+p.Points.Count);at_+=p.Points.Count+p.Rest.Count;
            for(int k=0;k<p.Corners.Count;k++)P2(w_,data+size+2*(corner+k),p.Corners[k]);
            int s=sub_+Submesh*i;P4(w_,s,corner);P4(w_,s+4,p.Corners.Count);P4(w_,s+8,0);P4(w_,s+12,0);
            corner+=(p.Corners.Count+7)&~7;tris+=p.Corners.Count/3;total+=p.Count;
        }
        mdl.Slice(after,4*materials).CopyTo(w_[names_..]);P4(w_,bone_,first);
        // (one list, its one bone in it - twice, they come in pairs)
        P2(w_,table_,1);P2(w_,table_+2,2);
        o[map_+4]=(byte)nothing;
        // (as big a round as before: what's in sight goes by that)
        for(int i=0;i<5;i++){int q=bounds_+Bounds*i;if(i is 2 or 3)continue;var l=i==4?low:Vector3.Min(low,new(-.25f));var h=i==4?high:Vector3.Max(high,new(.25f));PF(w_,q,l.X);PF(w_,q+4,l.Y);PF(w_,q+8,l.Z);PF(w_,q+12,1);PF(w_,q+16,h.X);PF(w_,q+20,h.Y);PF(w_,q+24,h.Z);PF(w_,q+28,1);}
        return new(o,count_,tris,total,meshes,before);
    }
    /// <summary>How many pieces a model's in, how many triangles.</summary>
    public static (int Pieces,int Triangles) Count(ReadOnlySpan<byte> mdl)
    {
        int declarations=U2(mdl,12),strings=Header+Declaration*declarations,head=strings+8+(int)U4(mdl,strings+4),meshes=U2(mdl,head+4),mesh=head+ModelHeader+Element*U2(mdl,head+24)+3*Lod,sum=0;
        for(int m=0;m<meshes;m++)sum+=(int)U4(mdl,mesh+Mesh*m+4)/3;
        return (meshes,sum);
    }
    static float Safe(float v)=>MathF.Abs(v)<1e-3f?1e-3f:v;
    static Vector3 Unit(Vector3 v){var l=v.Length();return l<1e-9f?Vector3.UnitY:v/l;}
}
