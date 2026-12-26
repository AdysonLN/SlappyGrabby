#nullable disable
using System;
using System.Numerics;

namespace SlappyProps;

/// <summary>What of a towel's held, by what.</summary>
public enum TowelOn { Nothing, Hand, Palm, Arm, Shoulder, Neck, Flying, Down }

/// <summary>...this moment. All of it off where its holder stands (the world's axes).</summary>
public struct TowelHold
{
    public TowelOn On,Next;public float Over;               // (over from the one to the other: how far)
    public float Flip;public Pose Hand;                                       // a fist: its middle, Z out of the thumb's side of it; Y the palm's way, X the fingers'
    public Vector3 Elbow,Wrist;public float Thick;          // the forearm it's over: half how thick
    public Pose Chest;public float Wide,Scale;public TorsoShape Torso;public int Side;   // the middle of the shoulders, the way the chest looks; how far out a shoulder is; which one (1 left)
    public float Lay,From;                                   // being put on: how much of it's over there by now; from which side (1 the left hand, -1 the right one)
    public Vector3 Middle;public float Yaw;                 // flying, put down: where, which way round
}

/// <summary>Somebody's upper body, seen from ahead, from behind, from above: how far out it is there, off the middle of their shoulders. Their model's own size.</summary>
public sealed class TorsoShape
{
    public const int Nx=25,Ny=28,Nz=22;public const float Dx=.021f,Dy=.022f,Dz=.020f,X0=-(Nx-1)*Dx/2,Y0=-.42f,Z0=-.20f;const float No=-9;
    readonly float[] ahead=new float[Nx*Ny],behind=new float[Nx*Ny],top=new float[Nx*Nz];
    public TorsoShape(){Array.Fill(ahead,No);Array.Fill(behind,No);Array.Fill(top,No);}
    public void Add(Vector3 p)
    {
        float x=(p.X-X0)/Dx,y=(p.Y-Y0)/Dy,z=(p.Z-Z0)/Dz;int i0=(int)MathF.Round(x),j0=(int)MathF.Round(y),k0=(int)MathF.Round(z);
        for(int i=Math.Max(0,i0-1);i<=Math.Min(Nx-1,i0+1);i++)
        {
            float di=(i-x)*Dx;
            for(int j=Math.Max(0,j0-1);j<=Math.Min(Ny-1,j0+1);j++){float dj=(j-y)*Dy,less=(di*di+dj*dj)*9;int n=j*Nx+i;ahead[n]=MathF.Max(ahead[n],p.Z-less);behind[n]=MathF.Max(behind[n],-p.Z-less);}
            for(int k=Math.Max(0,k0-1);k<=Math.Min(Nz-1,k0+1);k++){float dk=(k-z)*Dz,less=(di*di+dk*dk)*9;int n=k*Nx+i;top[n]=MathF.Max(top[n],p.Y-less);}
        }
    }
    static float At(float[] of,int w,int h,float x,float y)
    {
        if(!(x>=0&&y>=0&&x<=w-1&&y<=h-1))return No;int i=Math.Min((int)x,w-2),j=Math.Min((int)y,h-2);float a=x-i,b=y-j,sum=0,all=0;
        for(int q=0;q<4;q++){float v=of[(j+(q>>1))*w+i+(q&1)],k=((q&1)==0?1-a:a)*((q>>1)==0?1-b:b);if(v>-5){sum+=v*k;all+=k;}}
        return all>.35f?sum/all:No;
    }
    public float Ahead(float x,float y)=>At(ahead,Nx,Ny,(x-X0)/Dx,(y-Y0)/Dy);
    public float Behind(float x,float y)=>At(behind,Nx,Ny,(x-X0)/Dx,(y-Y0)/Dy);
    public float Top(float x,float z)=>At(top,Nx,Nz,(x-X0)/Dx,(z-Z0)/Dz);
    public static bool Is(float v)=>v>-5;
    /// <summary>Out of it, the shortest way there is: how far. (p: a spot, its own size)</summary>
    public Vector3 Out(Vector3 p,float thick)
    {
        float a=Ahead(p.X,p.Y),b=Behind(p.X,p.Y);if(!Is(a)||!Is(b))return default;
        float da=a+thick-p.Z,db=b+thick+p.Z;if(da<=0||db<=0)return default;float t=Top(p.X,p.Z),dt=Is(t)?t+thick-p.Y:9;if(dt<=0)return default;
        return dt<da&&dt<db?new(0,dt,0):da<db?new(0,0,da):new(0,0,-db);
    }
    /// <summary>Over the shoulder, from behind to ahead, at so far out: the line a cloth lies on there, so far along it from its highest spot (+: ahead).</summary>
    public Vector3 Over(float x,float along,float thick)
    {
        float best=No,zb=0;for(float z=-.09f;z<=.07f;z+=.01f){float t=Top(x,z);if(Is(t)&&t>best){best=t;zb=z;}}
        if(!Is(best)){best=.03f-MathF.Abs(x)*.2f;zb=-.01f;}
        // (stepped along: down it goes as soon as the top's steeper than that, on the front, on the back)
        var at=new Vector3(x,best+thick,zb);float left=MathF.Abs(along),s=MathF.Sign(along);const float step=.008f;bool down=false;
        while(left>0)
        {
            float go=MathF.Min(step,left);left-=go;Vector3 to;
            if(!down)
            {
                float z=at.Z+s*go*.8f,t=Top(x,z);
                if(Is(t)&&at.Y-(t+thick)<go*1.6f){to=new(x,MathF.Min(at.Y,t+thick),z);var d=to-at;at+=d*(go/MathF.Max(d.Length(),1e-4f));continue;}
                down=true;
            }
            {float y=at.Y-go,o=s>0?Ahead(x,y):Behind(x,y);float z=Is(o)?s*(o+thick):at.Z;if(s*(z-at.Z)<0)z=at.Z;z=at.Z+Math.Clamp(z-at.Z,-go*1.2f,go*1.2f);to=new(x,y,z);var d=to-at;at+=d*(go/MathF.Max(d.Length(),1e-4f));}
        }
        return at;
    }
}

// A towel: a net of knots, five across and eleven along, that hangs, swings, lies over whatever it's put on, flies when it's thrown. Everybody's
// screen works it out for itself: pairs are only told what it's on. Its bones are the knots, each turned as the cloth is there.
public sealed class TowelCloth
{
    public const int Bones=64;const int First=2;
    const float G=9.8f,Air=2.2f,LagTurn=.16f;const float Feel=PurseSwing.Feel;
    readonly int nu,nv,n;readonly float du,dv,wide,tall;
    readonly Vector3[] at,go,was,pin,pinWas,own;readonly float[] low,held,hard,gu,gv;
    bool set;float since,still,folds=.8f;Vector3 rootWas,wind;Quaternion rootTurn=Quaternion.Identity;TowelOn on;int looks;
    public ReadOnlySpan<Vector3> Knots=>at;public bool Asleep=>still>1.5f;
    public int Across=>nu;public int Along=>nv;
    const int Fist=3;                                       // (the row that's in a fist, on a palm)
    public TowelCloth(PropRig rig)
    {
        wide=rig.Net[0];tall=rig.Net[1];nu=(int)rig.Net[2];nv=(int)rig.Net[3];n=nu*nv;du=wide/(nu-1);dv=tall/(nv-1);
        at=new Vector3[n];go=new Vector3[n];was=new Vector3[n];pin=new Vector3[n];pinWas=new Vector3[n];own=new Vector3[n];low=new float[n];held=new float[n];hard=new float[n];gu=new float[nv];gv=new float[nv];Array.Fill(gu,1);Array.Fill(gv,1);
    }
    public void Forget()=>set=false;
    static float Ease(float t){t=Math.Clamp(t,0,1);return t*t*(3-2*t);}
    static Vector3 Unit(Vector3 a,Vector3 or){float l=a.LengthSquared();return l<1e-12f?or:a/MathF.Sqrt(l);}
    static Vector3 Off(Vector3 a,Vector3 w)=>a-w*Vector3.Dot(a,w);
    static Vector3 Limit(Vector3 a,float most){float l=a.Length();return l>most?a*(most/l):a;}

    // ---- where its held knots are to be, how much it's gathered there
    void Pins(TowelOn how,in TowelHold h,float size,Span<Vector3> to,Span<float> firm,Span<float> gather,Span<float> along)
    {
        firm.Clear();gather.Fill(1);along.Fill(1);
        switch(how)
        {
            case TowelOn.Hand:
            {
                // (bunched up in the fist, a hand's breadth of it; what comes out either side opens up again)
                Vector3 z=h.Hand.Axis(Vector3.UnitZ),y=h.Hand.Axis(Vector3.UnitY),x=h.Hand.Axis(Vector3.UnitX);
                for(int j=0;j<nv;j++){int k=Math.Abs(j-Fist);gather[j]=k<=1?.16f:MathF.Min(.62f,.16f+.115f*(k-1));if(j==Fist||j==Fist-1)along[j]=.52f;}
                for(int j=Fist-1;j<=Fist+1;j++)for(int i=0;i<nu;i++)
                {
                    var (s,c)=MathF.SinCos(i*1.30f+.4f);float r=j==Fist?.0065f:.0100f;int q=j*nu+i;
                    to[q]=h.Hand.At+(z*((Fist-j)*.037f)+x*(c*r)+y*(s*r)-Vector3.UnitY*(j==Fist?0:.012f))*size;firm[q]=1;
                }
                break;
            }
            case TowelOn.Palm:
            {
                // (over the open hand, the hand under it)
                Vector3 z=h.Hand.Axis(Vector3.UnitZ),y=h.Hand.Axis(Vector3.UnitY),x=h.Hand.Axis(Vector3.UnitX);
                for(int j=0;j<nv;j++)gather[j]=.55f;
                for(int j=Fist-1;j<=Fist+1;j++)for(int i=1;i<nu-1;i++){int q=j*nu+i;to[q]=h.Hand.At+(x*((Fist-j)*.070f)+z*((i-(nu-1)/2f)*.046f)+y*(h.Flip*(j==Fist?-.004f:-.007f)))*size;firm[q]=j==Fist?1:.7f;}
                break;
            }
            case TowelOn.Arm:
            {
                // (its middle on top of the forearm, a little gathered)
                var way=Unit(h.Wrist-h.Elbow,Vector3.UnitZ);var up=Unit(Off(Vector3.UnitY,way),Vector3.UnitX);var side=Vector3.Cross(up,way);float len=Vector3.Distance(h.Elbow,h.Wrist),room=len*.74f/(nu-1),mid=(nv-1)/2f;
                for(int j=0;j<nv;j++)gather[j]=MathF.Min(1,room/(du*size)*1.06f);
                for(int i=0;i<nu;i++)
                {
                    var c=h.Elbow+way*(len*.53f+(i-(nu-1)/2f)*room);float r=h.Thick+.0045f*size;
                    // (round it, then straight down. All of it's held so till it's there: out of a fist it comes in a twist)
                    float late=how==h.On?1-Ease((since-.15f)/.45f):1;
                    for(int j=0;j<nv;j++)
                    {
                        float o=j-mid;bool near=MathF.Abs(o)<=1;if(!near&&late<=.02f)continue;
                        float all=MathF.Abs(o)*dv*size,a=MathF.Min(all/r,1.45f),down=all-a*r;var (s,cs)=MathF.SinCos(a);int q=j*nu+i;
                        to[q]=c+(up*cs+side*(MathF.Sign(o)*s))*r-Vector3.UnitY*down;firm[q]=o==0?1:near?.35f:.45f*late;
                    }
                }
                break;
            }
            case TowelOn.Shoulder:case TowelOn.Neck:
            {
                float sc=MathF.Max(h.Scale,.05f),mid=(nv-1)/2f,thick=.0085f*size/sc;var t=h.Torso;bool neck=how==TowelOn.Neck;float lay=(neck?.024f:.0245f)*size/sc;
                // (drawn over: all of it in front at first, the far half over the top to where it's to hang; held along all its length till it's there)
                float drawn=Ease(h.Lay),far=neck?-(h.From==0?1:h.From):-1,late=h.Lay<1?1:1-Ease((since-.15f)/.45f);
                // (as long as nothing of that changes, neither does where it lies on them)
                var same=(t,how,h.Side,h.From,h.Lay,late,size/sc);bool had=same==laysAs;laysAs=same;
                float trap=had?0:t!=null&&TorsoShape.Is(t.Top(.085f,-.03f))?t.Top(.085f,-.03f):.05f;
                for(int j=0;j<nv;j++)gather[j]=neck?.32f:.32f+.05f*MathF.Abs(j-mid);
                for(int j=0;j<nv;j++)
                {
                    float o=j-mid;int pinned=neck?2:1;bool over=o*far>0,stays=MathF.Abs(o)<=pinned;if(!stays&&late<=.02f)continue;
                    float s=o*dv*size/sc;if(over)s*=1-2*(1-drawn);
                    for(int i=0;i<nu;i++)
                    {
                        int q=j*nu+i;float off=(i-(nu-1)/2f)*lay;Vector3 p;
                        if(had){firm[q]=laysFirm[q];to[q]=h.Chest.At+Vector3.Transform(laysAt[q]*sc,h.Chest.Turn);continue;}
                        if(!neck){float x=(h.Side==1?1:-1)*(h.Wide*.64f+off);p=t!=null?t.Over(x,s,thick+.003f*(i&1)):new(x,.055f-MathF.Abs(s)*.4f,s);if(t!=null){float y=t.Over((h.Side==1?1:-1)*h.Wide*.64f,s,thick).Y;p.Y=y+Math.Clamp(p.Y-y,-.024f,.012f);}firm[q]=o==0?1:stays?.55f:.55f*late;}
                        else
                        {
                            // (round the back of the neck, forward over both shoulders)
                            float a=MathF.Abs(s),sd=s<0?-1:1;var nape=new Vector3(sd*MathF.Min(a,.05f),trap+.006f-off*.6f,0);float bz=t!=null?t.Behind(nape.X,nape.Y):.06f;nape.Z=-(TorsoShape.Is(bz)?MathF.Min(bz,.10f):.06f)-thick;
                            float on=a-.095f*size/sc,x=sd*(.072f+off*.8f);var front=t!=null?t.Over(x,on,thick+.003f*(i&1)):new(x,.05f,on);
                            p=a<1e-4f?nape:Vector3.Lerp(nape,front,Ease((a-.02f)/(.075f*size/sc)));firm[q]=o==0?1:stays?MathF.Abs(o)<1.5f?.8f:.5f:.5f*late;
                        }
                        (laysAt[q],laysFirm[q])=(p,firm[q]);to[q]=h.Chest.At+Vector3.Transform(p*sc,h.Chest.Turn);
                    }
                }
                break;
            }
            case TowelOn.Flying:
            {
                for(int j=0;j<nv;j++)gather[j]=.72f;int c=(nv/2)*nu+nu/2;to[c]=h.Middle;firm[c]=1;
                break;
            }
            case TowelOn.Down:for(int j=0;j<nv;j++){gather[j]=thrown?.90f:.97f;along[j]=.97f;}if(thrown){int c=(nv/2)*nu+nu/2;to[c]=h.Middle;firm[c]=.5f;}break;   // (where it's come down, everybody has it)
        }
    }

    /// <summary>A moment on. ground: how high what's under a spot is (the same axes).</summary>
    public void Step(float dt,in TowelHold hold,Vector3 root,Quaternion facing,float size,ReadOnlySpan<PurseLimb> limbs,Func<Vector3,float> ground)
    {
        if(!(dt>0)&&set)return;
        dt=Math.Clamp(dt,.0005f,.1f);
        if(!float.IsFinite(hold.Hand.At.LengthSquared()+hold.Elbow.LengthSquared()+hold.Wrist.LengthSquared()+hold.Chest.At.LengthSquared()+hold.Middle.LengthSquared()))return;
        bool ok=set;for(int i=0;i<n&&ok;i++)ok=float.IsFinite(at[i].LengthSquared()+go[i].LengthSquared());
        if(!ok){Start(hold,root,facing,size,limbs,ground);return;}
        bool lies=hold.On==TowelOn.Down,free=lies||hold.On==TowelOn.Flying;
        // they've gone on: most of that it goes along with, the rest is what makes it swing
        var moved=root-rootWas;var turned=Quaternion.Normalize(facing*Quaternion.Inverse(rootTurn));rootWas=root;rootTurn=facing;
        if(free){for(int i=0;i<n;i++){at[i]-=moved;pinWas[i]-=moved;low[i]-=moved.Y;}wind=default;}
        else
        {
            if(moved.Length()<2.5f)
            {
                wind+=(Limit(moved/dt,9)-wind)*(1-MathF.Exp(-dt/.18f));var lag=moved*(.14f/(1+wind.Length()/2.5f));float l=lag.Length(),far=.9f*dt;if(l>far)lag*=far/l;
                for(int i=0;i<n;i++)at[i]-=lag*(1-held[i]);
            }
            else wind=default;
            if(MathF.Abs(turned.W)<.99999f)
            {
                float angle=2*MathF.Acos(Math.Clamp(MathF.Abs(turned.W),0,1)),late=MathF.Min(angle*LagTurn,2.2f*dt);var most=Quaternion.Slerp(Quaternion.Identity,turned,1-late/MathF.Max(angle,1e-5f));
                for(int i=0;i<n;i++){at[i]=Vector3.Transform(at[i],most);go[i]=Vector3.Transform(go[i],most);pinWas[i]=Vector3.Transform(pinWas[i],turned);}
            }
        }
        // (a hand that goes: most of that the cloth goes along with)
        var by=PivotOf(hold.On,hold);if(hold.Over>0&&hold.Next!=hold.On)by=Vector3.Lerp(by,PivotOf(hold.Next,hold),hold.Over);
        if(!free&&on==hold.On&&overWas==hold.Over)
        {
            var go_=by-pivot;if(MathF.Abs(turned.W)<.99999f)go_=by-Vector3.Transform(pivot,turned);
            if(go_.Length()<.5f){go_*=1-Feel;for(int i=0;i<n;i++){at[i]+=go_;pinWas[i]+=go_;}}
        }
        pivot=by;overWas=hold.Over;
        if(on!=hold.On)
        {
            on=hold.On;since=0;still=0;
            // (which way round it's laid: as it comes down)
            if(lies){var (s,c)=MathF.SinCos(hold.Yaw);Vector3 u=default,v=default;for(int j=0;j<nv;j++)u+=at[j*nu+nu-1]-at[j*nu];for(int i=0;i<nu;i++)v+=at[(nv-1)*nu+i]-at[i];ways=new(u.X*c-u.Z*s<0?-1:1,v.X*s+v.Z*c<0?-1:1);}
        }
        else since+=dt;
        // (it lies there, and nothing of it moves: nothing to do. Pushed, taken up, it wakes)
        if(lies&&Asleep&&Vector3.DistanceSquared(hold.Middle,laid)<1e-6f)return;laid=hold.Middle;
        Span<Vector3> to=stackalloc Vector3[n],to2=stackalloc Vector3[n];Span<float> firm=stackalloc float[n],firm2=stackalloc float[n],gather=stackalloc float[nv],gather2=stackalloc float[nv],along=stackalloc float[nv],along2=stackalloc float[nv];
        Pins(hold.On,hold,size,to,firm,gather,along);
        if(hold.Over>0&&hold.Next!=hold.On)
        {
            Pins(hold.Next,hold,size,to2,firm2,gather2,along2);float k=hold.Over;
            for(int i=0;i<n;i++){float a=firm[i]*(1-k),b=firm2[i]*k;to[i]=firm[i]<=0?to2[i]:firm2[i]<=0?to[i]:Vector3.Lerp(to[i],to2[i],k);firm[i]=MathF.Max(a>.02f?a:0,b>.02f?b:0);}
            for(int j=0;j<nv;j++){gather[j]+=(gather2[j]-gather[j])*k;along[j]+=(along2[j]-along[j])*k;}
        }
        float g=1-MathF.Exp(-dt*(hold.On==TowelOn.Hand?9:5));for(int j=0;j<nv;j++){gu[j]+=(gather[j]-gu[j])*g;gv[j]+=(along[j]-gv[j])*g;}
        // (what's newly held is drawn to where it's to be, not there at once)
        for(int i=0;i<n;i++)
        {
            if(firm[i]<=0){held[i]=0;continue;}
            if(held[i]<=0)pinWas[i]=at[i];held[i]=firm[i]<held[i]?MathF.Max(firm[i],held[i]-dt*4):MathF.Min(firm[i],held[i]+dt*(1.2f+30*held[i]));pin[i]=to[i];
        }
        // (on somebody it lies flatter than it hangs)
        var where=hold.Over>.5f?hold.Next:hold.On;folds+=((where is TowelOn.Shoulder or TowelOn.Neck?.30f:where==TowelOn.Arm?.50f:where==TowelOn.Down?.11f:where==TowelOn.Flying?.45f:.80f)-folds)*(1-MathF.Exp(-dt*6));
        int steps=Math.Clamp((int)MathF.Ceiling(dt*240),1,16);float h=dt/steps;for(int i=0;i<n;i++)had[i]=at[i];
        for(int k=0;k<6;k++){looks=(looks+7)%n;low[looks]=ground==null?-1e6f:ground(at[looks]);}
        if(ground!=null&&(since<.6f&&free||hold.On==TowelOn.Flying)){float f=ground(hold.Middle);for(int i=0;i<n;i++)if(low[i]<-1e5f)low[i]=f;}
        for(int k=1;k<=steps;k++)Go(h,k/(float)steps,hold,size,limbs,lies);
        for(int i=0;i<n;i++)if(held[i]>0)pinWas[i]=pin[i];
        Apart(size);
        // (a corner behind their leg as that comes forward: over to where it's to be, not there at once)
        if(!free){float far=(hold.Over>0||hold.Lay<1||since<.8f?8f:1.9f)*dt*size;for(int i=0;i<n;i++)if(held[i]<.5f)at[i]=had[i]+Limit(at[i]-had[i],far);}
        float quick=0;for(int i=0;i<n;i++)quick=MathF.Max(quick,go[i].LengthSquared());still=lies&&since>.8f?quick<.0025f*size?still+dt:MathF.Max(0,still-dt*.5f)+dt*.15f:0;
    }
    Vector3 pivot;float overWas;Vector3[] had=new Vector3[Bones];
    static Vector3 PivotOf(TowelOn on,in TowelHold h)=>on switch{TowelOn.Hand or TowelOn.Palm=>h.Hand.At,TowelOn.Arm=>(h.Elbow+h.Wrist)/2,TowelOn.Shoulder or TowelOn.Neck=>h.Chest.At,_=>h.Middle};
    (TorsoShape,TowelOn,int,float,float,float,float) laysAs;readonly Vector3[] laysAt=new Vector3[Bones];readonly float[] laysFirm=new float[Bones];
    Vector3 laid;Vector2 ways=Vector2.One;

    void Go(float h,float t,in TowelHold hold,float size,ReadOnlySpan<PurseLimb> limbs,bool lies)
    {
        float drag=Air+MathF.Min(wind.Length(),6)*.25f;float most=hold.On is TowelOn.Flying or TowelOn.Down||since<.8f||hold.Over>0?9:2.2f;var aside=PivotOf(hold.On,hold);bool body=hold.Torso!=null&&(hold.On is TowelOn.Shoulder or TowelOn.Neck or TowelOn.Arm or TowelOn.Palm||hold.Over>0);
        for(int i=0;i<n;i++)
        {
            was[i]=at[i];var v=go[i];v.Y-=G*h;v-=(v+wind*.10f)*(drag*h);v=Limit(v,most);
            // (laid out as it's put down: the hand that lets go of it draws it straight)
            if(lies&&since<.9f&&!thrown){float x=(i%nu-(nu-1)/2f)*du*.97f*size*ways.X,z=(i/nu-(nv-1)/2f)*dv*.97f*size*ways.Y;var (s,c)=MathF.SinCos(hold.Yaw);var spot=hold.Middle+new Vector3(c*x+s*z,at[i].Y-hold.Middle.Y,-s*x+c*z);var d=spot-at[i];v+=(d*11-v with {Y=0})*(MathF.Min(1,14*h)*(1-Ease(since/.9f)));}
            at[i]+=v*h;
            if(held[i]>0){var p=Vector3.Lerp(pinWas[i],pin[i],t);at[i]=Vector3.Lerp(at[i],p,held[i]);}
        }
        float skin=.0050f*size,lift=skin*.6f+(lies?.0042f*size:hold.On==TowelOn.Flying?.006f*size:0);
        for(int pass=0;pass<3;pass++)
        {
            for(int j0=0;j0<nv;j0++){int j=(pass&1)==0?j0:nv-1-j0;for(int i=0;i<nu;i++)
            {
                int q=j*nu+i;
                if(i<nu-1)Pull(q,q+1,du*gu[j]*size,1);
                if(j<nv-1){Pull(q,q+nu,dv*gv[j]*size,1);float dx=du*(gu[j]+gu[j+1])*.5f*size,dy=dv*gv[j]*size,l=MathF.Sqrt(dx*dx+dy*dy);if(i<nu-1){Pull(q,q+nu+1,l,.16f);Pull(q+1,q+nu,l,.16f);}}
                // (no sharper than cloth like that folds)
                if(j<nv-2)Push(q,q+2*nu,dv*(gv[j]+gv[j+1])*.32f*size,.30f);
                if(i<nu-2)Push(q,q+2,du*2*gu[j]*.62f*size,.25f);
            }}
            for(int i=0;i<n;i++)
            {
                if(held[i]>=1)continue;var p=at[i];float touch=0;Vector3 way=default;
                foreach(var l in limbs)
                {
                    var ab=l.B-l.A;float u=Math.Clamp(Vector3.Dot(p-l.A,ab)/MathF.Max(ab.LengthSquared(),1e-6f),0,1);var c=l.A+ab*u;float r=l.Ra+(l.Rb-l.Ra)*u+skin;var d=p-c;float e=d.LengthSquared();
                    if(e<r*r&&e>1e-9f)
                    {
                        // (out on the side it hangs down: never through between their legs)
                        float m=MathF.Sqrt(e);way=d/m;if(!lies&&hold.On is TowelOn.Hand){var to=Off(aside-c,Unit(ab,Vector3.UnitY));to=Unit(new(to.X,0,to.Z),way);float w=Vector3.Dot(way,to);if(w<.35f)way=Unit(way+to*(.7f-w),to);}
                        p+=way*(lies?r-m:MathF.Min(r-m,.0040f*size));touch=1;
                    }
                }
                if(body&&pass!=1)
                {
                    float sc=MathF.Max(hold.Scale,.05f);var o=Vector3.Transform(p-hold.Chest.At,Quaternion.Inverse(hold.Chest.Turn))/sc;var out_=hold.Torso.Out(o,.0085f*size/sc);
                    if(out_!=default){out_=Vector3.Transform(out_*sc,hold.Chest.Turn);p+=Limit(out_,.03f*size);way=Unit(out_,Vector3.UnitY);touch=1;}
                }
                if(p.Y<low[i]+lift){p.Y=low[i]+lift;way=Vector3.UnitY;touch=2;}
                // (it holds on to what it lies on)
                if(touch>0){var slip=p-was[i];slip=Off(slip,way);p-=slip*(touch>1?.55f:.10f);}
                at[i]=p;
            }
        }
        // (never longer than it is, from what's held)
        for(int i=0;i<nu;i++)
        {
            int a=-1,b=-1;for(int j=0;j<nv;j++)if(held[j*nu+i]>.3f){if(a<0)a=j;b=j;}
            if(a<0)continue;float l=0;for(int j=b+1;j<nv;j++){l+=dv*gv[j-1]*size;var d=at[j*nu+i]-at[b*nu+i];float m=d.Length();if(m>l*1.01f)at[j*nu+i]-=d*((m-l*1.01f)/m);}
            l=0;for(int j=a-1;j>=0;j--){l+=dv*gv[j]*size;var d=at[j*nu+i]-at[a*nu+i];float m=d.Length();if(m>l*1.01f)at[j*nu+i]-=d*((m-l*1.01f)/m);}
        }
        float keep=1-(lies?5f:hold.On==TowelOn.Flying?1.1f:3.2f)*h;for(int i=0;i<n;i++)go[i]=(at[i]-was[i])*(keep/h);
    }
    internal bool thrown;
    void Pull(int a,int b,float l,float k)
    {
        float wa=1-held[a],wb=1-held[b],w=wa+wb;if(w<=1e-4f)return;var d=at[b]-at[a];float m=d.Length();if(m<1e-7f)return;d*=(m-l)/(m*w)*k;at[a]+=d*wa;at[b]-=d*wb;
    }
    void Push(int a,int b,float l,float k){if(Vector3.DistanceSquared(at[a],at[b])<l*l)Pull(a,b,l,k);}
    /// <summary>Not through itself: once a moment, knots that aren't next to each other.</summary>
    void Apart(float size)
    {
        float r=.017f*size;
        for(int a=0;a<n;a++)for(int b=a+1;b<n;b++)
        {
            int dj=b/nu-a/nu;if(dj<2)continue;var d=at[b]-at[a];float m=d.LengthSquared();if(m>=r*r||m<1e-10f||held[a]+held[b]>.2f)continue;m=MathF.Sqrt(m);d*=(r-m)/m*.4f;at[a]-=d;at[b]+=d;
        }
    }

    void Start(in TowelHold hold,Vector3 root,Quaternion facing,float size,ReadOnlySpan<PurseLimb> limbs,Func<Vector3,float> ground)
    {
        (rootWas,rootTurn,wind,since,still,set,on,laid,folds)=(root,facing,default,9,0,true,hold.On,hold.Middle,hold.On is TowelOn.Shoulder or TowelOn.Neck?.30f:hold.On==TowelOn.Arm?.5f:hold.On==TowelOn.Down?.11f:.8f);
        Span<Vector3> to=stackalloc Vector3[n];Span<float> firm=stackalloc float[n];Pins(hold.On,hold,size,to,firm,gu,gv);
        // (hanging from what's held; flat, if nothing is)
        bool down=hold.On is TowelOn.Down or TowelOn.Flying or TowelOn.Nothing;var (ys,yc)=MathF.SinCos(hold.Yaw);
        for(int i=0;i<nu;i++)
        {
            int a=-1,b=-1;for(int j=0;j<nv;j++)if(firm[j*nu+i]>.3f){if(a<0)a=j;b=j;}
            if(!down&&a<0){a=b=Math.Clamp(Fist,0,nv-1);to[a*nu+i]=to[a*nu+nu/2];}
            for(int j=0;j<nv;j++)
            {
                int q=j*nu+i;
                if(down){float x=(i-(nu-1)/2f)*du*gu[j]*size,z=(j-(nv-1)/2f)*dv*gv[j]*size;at[q]=hold.Middle+new Vector3(yc*x+ys*z,.012f*size,-ys*x+yc*z);}
                else if(j>=a&&j<=b)at[q]=to[q];
                else{int f=j<a?a:b;at[q]=to[f*nu+i]-Vector3.UnitY*(MathF.Abs(j-f)*dv*size*.98f)+Vector3.UnitX*(.0004f*(i-2));}
                was[q]=at[q];go[q]=default;held[q]=firm[q];pin[q]=pinWas[q]=to[q];low[q]=ground==null?-1e6f:ground(at[q]);if(down&&low[q]>-1e5f)at[q].Y=low[q]+.006f*size;
            }
        }
        for(int k=0;k<(down?40:260);k++){Go(1/200f,1,hold,size,limbs,hold.On==TowelOn.Down);for(int i=0;i<n;i++)go[i]*=.985f;}
    }

    /// <summary>Its bones, the prop's own way: as if from that grip, turned so. root: where all of it's off.</summary>
    public void Pose(Span<Part> p,Vector3 root,Vector3 grip,Quaternion turn,float size,Vector3 anchor)
    {
        for(int i=0;i<p.Length;i++)p[i]=Part.Identity;
        var back=Quaternion.Inverse(turn);var g=grip-root;for(int i=0;i<n;i++)own[i]=anchor+Vector3.Transform(at[i]-g,back)/size;
        for(int j=0;j<nv;j++)for(int i=0;i<nu;i++)
        {
            int q=j*nu+i;var u=own[j*nu+Math.Min(i+1,nu-1)]-own[j*nu+Math.Max(i-1,0)];var v=own[Math.Min(j+1,nv-1)*nu+i]-own[Math.Max(j-1,0)*nu+i];
            var vw=Unit(v,-Vector3.UnitZ);var uw=Unit(Off(u,vw),Unit(Off(Vector3.UnitX,vw),Vector3.UnitY));
            // (gathered: it lies in folds, one this way, the next that way)
            float tight=Math.Clamp(gu[j],.05f,1),slack=MathF.Acos(MathF.Min(1,tight)),fold=((i&1)==0?1:-1)*MathF.Min(slack,folds)*(tight<.24f?.55f:1);
            var round=Quaternion.CreateFromAxisAngle(vw,fold);uw=Vector3.Transform(uw,round);var w=Vector3.Cross(uw,vw);
            // (x: across; its length runs down -z, its front looks to -y)
            var m=Quaternion.CreateFromRotationMatrix(new(uw.X,uw.Y,uw.Z,0,w.X,w.Y,w.Z,0,-vw.X,-vw.Y,-vw.Z,0,0,0,0,1));
            float thin=Math.Clamp(.30f+tight*1.1f,.38f,1);
            p[First+q]=Part.Map(new((i/(nu-1f)-.5f)*wide,0,-j*dv),own[q],m,new(thin,1,Math.Clamp(gv[j]+.1f,.7f,1)));
        }
        p[1]=p[0]=p[First+(nv/2)*nu+nu/2];
    }
}
