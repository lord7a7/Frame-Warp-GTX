using System;
using Ptr=System.IntPtr;
class ForegroundTest {
    public static int Main() {
        try { GpuTest.CheckForeground(); return 0; }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
    }
}

unsafe partial class GpuTest {
    // A cylinder extends beyond the closest-pixel threshold before joining
    // a near body, plus a separate foreground object and a detached panel.
    static byte[] Profile(int slope,int span,bool invert,bool flipped,int shift,bool wall) {
        byte[] z=new byte[w*h];
        for(int y=0;y<h;y++) for(int x=0;x<w;x++) {
            int dx=(flipped?(int)w-1-x:x)-400-shift;
            int dy=y-270-(int)Math.Round(dx*slope/8.0);
            int v=wall ? 90 : 13;
            if(!wall && dx>=-128 && dx< -24 && Math.Abs(y-270)<43) v=100;
            if(dx>=0 && dx<205 && Math.Abs(dy)<21 && !wall)
                v=(int)Math.Min(220,84.0+45.0*dx/span);
            if(dx>=span+8 && dx<202 && Math.Abs(dy)<=27)
                v=211;
            z[(int)(y*w+x)]=(byte)(invert?v:255-v);
        }
        return z;
    }
    static Ptr maskKernel;
    static byte[] ShapeMask(byte[] d,byte[] prev,int rad,bool inv,bool pair,bool extend) {
        float[] cf=new float[16];
        cf[0]=.5f;cf[1]=inv?1:0;cf[2]=rad;cf[3]=pair?1:0;
        cf[4]=w;cf[5]=h;cf[6]=inv?.30f:.70f;cf[7]=extend?w*(9f/960):0f;
        fixed(float* m=cf) Fn<Update>(ctx,48)(ctx,matrix,0,Ptr.Zero,m,0,0);
        Fn<SetCS>(ctx,69)(ctx,maskKernel,Ptr.Zero,0);
        return RenderBound("MASK",d,prev);
    }
    public static void CheckForeground() {
        Start(@"gtx\warp.h");
        maskKernel=CompilePass("MASK",ShaderText("MASK"));
        try { Disconnected(); SweepForeground(); OddExtents(); }
        finally { System.Runtime.InteropServices.Marshal.Release(maskKernel); }
    }
    // Use the game's depth formats and a dirty allocation beyond the live
    // rectangle. Compare every written pixel with a separate CPU disc oracle.
    static Ptr DepthInput(uint format,byte[] raw) {
        Ptr texture,view;
        fixed(uint* desc=new uint[]{w,h,1,1,format,1,0,0,8,0,0})
        fixed(byte* data=raw) {
            Initial init=new Initial{data=data,pitch=w*(format==41?4u:2u)};
            Check(Fn<Create>(dev,5)(dev,desc,&init,out texture));
        }
        Check(Fn<CreateView>(dev,7)(dev,texture,Ptr.Zero,out view));
        System.Runtime.InteropServices.Marshal.Release(texture);
        return view;
    }
    static void OddExtents() {
        int count=0,checkedPixels=0;
        foreach(uint format in new[]{41u,56u}) // R32_FLOAT, R16_UNORM
        foreach(int rad in new[]{3,6})
        foreach(bool rev in new[]{false,true})
        foreach(int shape in new[]{0,1,2,3,4,5}) {
            int width=new[]{1,7,15,16,39,321}[shape];
            int height=new[]{1,19,31,17,48,173}[shape];
            bool pair=rad==6 && shape!=3;
            w=(uint)width+(uint)(shape%3)*4;
            h=(uint)height+(uint)(shape%3)*7;
            Ptr* views=stackalloc Ptr[2];
            byte[] oracle=new byte[w*h];
            for(int j=0;j<2;j++) {
                byte[] raw=new byte[w*h*(format==41?4:2)];
                fixed(byte* p=raw) for(int y=0;y<h;y++) for(int x=0;x<w;x++) {
                    int i=y*(int)w+x;
                    bool padding=x>=width || y>=height;
                    bool held=padding || ((x*911+y*349+j*107)%223==42) ||
                        (j==0 && x==width-1 && y==height-1) || (j==1 && x==2 && y==1);
                    float z=held?.13333f:.008f;
                    if(!rev) z=1-z;
                    if(format==41)((float*)p)[i]=z;
                    else ((ushort*)p)[i]=(ushort)Math.Round(z*65535);
                    if(padding || !held || (j!=0 && !pair)) continue;
                    for(int a=-rad;a<=rad;a++) for(int b=-rad;b<=rad;b++) {
                        int row=y+a,col=x+b;
                        if(row>=0 && col>=0 && row<height && col<width && a*a+b*b<=rad*rad)
                            oracle[row*(int)w+col]=255;
                    }
                }
                views[j]=DepthInput(format,raw);
            }
            byte[] sentinel=new byte[w*h];
            for(int i=0;i<sentinel.Length;i++) sentinel[i]=71;
            output=Texture(w,h,128,sentinel,true);
            staging=Texture(w,h,0,null,true);
            Ptr uav;
            Check(Fn<CreateView>(dev,8)(dev,output,Ptr.Zero,out uav));
            float[] cf=new float[16];
            cf[0]=rev?.1f:.9f; cf[1]=rev?1:0; cf[2]=rad; cf[3]=pair?1:0;
            cf[4]=width; cf[5]=height; cf[6]=rev?.06f:.94f; cf[7]=width*(9f/960);
            fixed(float* p=cf) Fn<Update>(ctx,48)(ctx,matrix,0,Ptr.Zero,p,0,0);
            Fn<SetCS>(ctx,69)(ctx,maskKernel,Ptr.Zero,0);
            Fn<Set>(ctx,67)(ctx,0,2,views);
            Fn<SetUav>(ctx,68)(ctx,0,1,&uav,Ptr.Zero);
            dispatch(ctx,(w+15)/16,(h+15)/16,1);
            Fn<Copy>(ctx,47)(ctx,staging,output);
            Mapped map;
            Check(Fn<Map>(ctx,14)(ctx,staging,0,1,0,&map));
            for(int y=0;y<h;y++) for(int x=0;x<w;x++) {
                int expected=(x>=width || y>=height)?71:oracle[y*w+x];
                if(map.data[y*map.pitch+x]!=expected) throw new Exception("Disc mismatch "+width+"x"+height+" at "+x+","+y);
                checkedPixels++;
            }
            Fn<Unmap>(ctx,15)(ctx,staging,0);
            foreach(Ptr handle in new[]{views[0],views[1],uav,output,staging})
                System.Runtime.InteropServices.Marshal.Release(handle);
            count++;
        }
        Console.WriteLine("PASS {0} R32/R16 disc cases, {1} pixels, odd extents, previous poses and padding",count,checkedPixels);
    }
    // Repeated narrow cuts in sloping arms. Each cut crosses the entire
    // ramp. Only the fragment on the core side has a continuous depth path.
    // A second set has a complete arm and a separate panel in its own tile.
    static void Disconnected() {
        int gaps=0,panels=0,crossed=0,pinned=0,coverage=0,eligible=0;
        foreach(int width in new[]{640,960,1280,1920})
        foreach(int r in new[]{3,6})
        foreach(bool rev in new[]{true,false})
        foreach(int mode in new[]{0,1,2}) {
            if(mode==2 && r!=6) continue;
            w=(uint)width; h=(uint)(width*9/16);
            int span=width/12, stride=width/4, row=(int)h/8;
            byte[] a=new byte[w*h],b=new byte[w*h];
            for(int i=0;i<a.Length;i++) a[i]=b[i]=(byte)(rev?13:242);
            for(int t=0;t<32;t++) {
                int gap=1+t/4,phase=t%4;
                int x0=(t%4)*stride+stride/4+phase*3;
                int y0=(t/4)*row+row/4;
                int cut=span/2+phase;
                for(int dx=0;dx<span+span/2;dx++) {
                    int value=(int)Math.Min(211,84.0+45.0*dx/span);
                    byte z=(byte)(rev?value:255-value);
                    if(mode==0 && dx>=cut && dx<cut+gap) continue;
                    for(int dy=0;dy<16;dy++) {
                        int i=(y0+dy)*width+x0+dx;
                        a[i]=b[i]=z;
                    }
                    if(mode!=0 && dx>3 && dx<span-8)
                        for(int dy=16+gap;dy<16+gap+9;dy++) {
                            int i=(y0+dy)*width+x0+dx;
                            if(mode==1) a[i]=z;
                            b[i]=z;
                        }
                }
            }
            byte[] old=ShapeMask(a,b,r,rev,r==6,false);
            byte[] now=ShapeMask(a,b,r,rev,r==6,true);
            int wrong=0,held=0;
            for(int t=0;t<32;t++) {
                int gap=1+t/4,phase=t%4;
                int x0=(t%4)*stride+stride/4+phase*3;
                int y0=(t/4)*row+row/4;
                int cut=span/2+phase;
                if(mode==0) {
                    gaps++;
                    for(int dx=0;dx<cut-r;dx++) for(int dy=0;dy<16;dy++)
                        if(now[(y0+dy)*width+x0+dx]!=0) wrong++;
                } else {
                    panels++;
                    for(int dx=4;dx<span-8;dx++) {
                        for(int dy=Math.Max(16+gap,16+r);dy<16+gap+9;dy++) {
                            int i=(y0+dy)*width+x0+dx;
                            if(now[i]!=0 && old[i]==0) held++;
                        }
                        // A guard that disables all protection cannot pass.
                        int j=(y0+8)*width+x0+dx;
                        if(old[j]==0) { eligible++; if(now[j]!=0) coverage++; }
                    }
                }
            }
            if(wrong+held>0) Console.WriteLine("width {0} radius {1} reversed {2} mode {3}: cut {4} panel {5}",width,r,rev,mode,wrong,held);
            crossed+=wrong; pinned+=held;
        }
        Console.WriteLine("{0} gaps, {1} crossed pixels. {2} panels, {3} pinned. Connected coverage {4}/{5}",gaps,crossed,panels,pinned,coverage,eligible);
        VisualCheck(crossed==0 && pinned==0,"Depth extension bridged a cut or reached a separate object");
        VisualCheck(eligible>20000 && coverage*100>=eligible*99,"Inadequate coverage on connected objects");
    }
    static void SweepForeground() {
        w=960;h=544;
        int cases=0,total=0,oldMiss=0,miss=0,held=0,wallHeld=0,blue=0,shifted=0,blueBefore=0;
        foreach(int slope in new[]{0,2,4,6,8,-3})
        foreach(bool inv in new[]{true,false})
        foreach(int span in new[]{24,52,84})
        foreach(int r in new[]{3,6}) {
            bool flip=!inv;
            byte[] z=Profile(slope,span,inv,flip,0,false);
            byte[] before=Profile(slope,span,inv,flip,r==6?9:0,false);
            byte[] old=ShapeMask(z,before,r,inv,r==6,false);
            byte[] now=ShapeMask(z,before,r,inv,r==6,true);
            int oldLost=0,lost=0,panel=0,extra=0;
            byte[] rgb=new byte[w*h*4],blank=new byte[rgb.Length];
            for(int y=0;y<h;y++) for(int x=0;x<w;x++) {
                int p=(int)(y*w+x),dx=(flip?(int)w-1-x:x)-400;
                bool gun=dx>=0 && (inv?z[p]:255-z[p])>77;
                if(gun) {
                    if(old[p]==0) oldLost++;
                    if(now[p]==0) lost++;
                    total++;
                }
                if(!gun && dx< -18 && now[p]>0) panel++;
                if(!gun && now[p]!=0 && old[p]==0) extra++;
                if(old[p]!=0 && now[p]==0) throw new Exception("Lost a previously protected sample.");
                rgb[4*p]=(byte)(x%172);
                rgb[4*p+1]=(byte)(y%170);
                rgb[4*p+2]=(byte)(gun?255:0);
                rgb[4*p+3]=255;
            }
            visualMaskW=w;visualMaskH=h;
            Params(flip?-125:125,13,w,h,true,0);
            Fn<SetCS>(ctx,69)(ctx,boundShader,Ptr.Zero,0);
            byte[] a=RenderBound("WARP",rgb,rgb,blank,old);
            byte[] b=RenderBound("WARP",rgb,rgb,blank,now);
            int glow=0,orig=0,moved=0;
            for(int i=2;i<rgb.Length;i+=4) {
                if(rgb[i]==0) { if(b[i]>0)glow++; if(a[i]>0)orig++; }
                else if(b[i]!=255)moved++;
            }
            byte[] wall=Profile(slope,span,inv,flip,0,true);
            byte[] wallOld=ShapeMask(wall,wall,r,inv,r==6,false);
            byte[] wallNew=ShapeMask(wall,wall,r,inv,r==6,true);
            int wallExtra=0;
            for(int i=0;i<wallOld.Length;i++) if(wallOld[i]==0 && wallNew[i]>0) wallExtra++;
            Console.WriteLine("tilt {0,2} rev {1} length {2} radius {3} unprotected {4}->{5} detached {6} wall {7} fringe {8} echo {9}->{10} moved {11}",slope,inv,span,r,oldLost,lost,panel,wallExtra,extra,orig,glow,moved);
            wallHeld+=wallExtra;cases++;oldMiss+=oldLost;miss+=lost;held+=panel;blue+=glow;shifted+=moved;blueBefore+=orig;
        }
        Console.WriteLine("{0} cases, {1} gun pixels, missed {2}->{3}, wall {4}, detached {5}, color leaks {6}->{7}, moved {8}",cases,total,oldMiss,miss,wallHeld,held,blueBefore,blue,shifted);
        VisualCheck(oldMiss>50000 && blueBefore>0,"Positive control failed");
        VisualCheck(held==0 && wallHeld==0,"Nearby background pinned");
        VisualCheck(miss==0 && blue==0 && shifted==0,"Connected tip not fully protected");
        // Near walls and slats have depth gradients and a nearby core,
        // but no foreground silhouette against distant scenery. A detached
        // ramp and abrupt step on an open background must not bridge either.
        int guard=0, pinned=0;
        foreach (int r in new[]{3,6})
        foreach (bool reverse in new[]{false,true})
        foreach (int scene in new[]{0,1,2,3,4,5}) {
            byte[] depth=new byte[w*h];
            for (int y=0;y<h;y++) for (int x=0;x<w;x++) {
                int d=0;
                switch(scene) {
                case 0: d=81+(x%112)*3/4; break;
                case 1: d=(x%80<10)?211:88+(x%80)/3; break;
                case 2: d=(x%34<8)?220:89+(x%34); break;
                case 3: d=(x%111<5)?211:121-(x%111)/3; break;
                case 4: d=(x>400 && x<600 && y>230 && y<310)?
                    (x<498?83+(x-400)/3:220):12; break;
                case 5: d=(x>400 && x<600 && y>230 && y<310)?
                    (x<490?83+(x-400)/2:(x>505?213:12)):12; break;
                }
                depth[y*w+x]=(byte)(reverse?d:255-d);
            }
            byte[] before=ShapeMask(depth,depth,r,reverse,r==6,false);
            byte[] after=ShapeMask(depth,depth,r,reverse,r==6,true);
            for (int i=0;i<before.Length;i++) if (before[i]!=after[i]) pinned++;
            guard++;
        }
        Console.WriteLine("{0} wall, slat, step and gap controls, {1} changed samples",guard,pinned);
        VisualCheck(pinned==0,"Unexpected extension on disconnected geometry");
        // Move the silhouette relative to the compute grid and change direction.
        int count=0, sourceMiss=0, outMiss=0, added=0, offPanel=0;
        foreach (int r in new[]{3,6})
        foreach (int shift in new[]{-7,-5,-3,-1,0,2,4,7})
        foreach (int slope in new[]{-5,-1,3,7})
        foreach (int span in new[]{40,82}) {
            bool rev=shift%2==0, flip=slope<0;
            byte[] curr=Profile(slope,span,rev,flip,shift,false);
            byte[] prev=Profile(slope,span,rev,flip,shift+(r==6?(rev?-8:8):0),false);
            byte[] baseline=ShapeMask(curr,prev,r,rev,r==6,false);
            byte[] actual=ShapeMask(curr,prev,r,rev,r==6,true);
            for (int i=0;i<curr.Length;i++) {
                int col=i%(int)w;
                int dx=(flip?(int)w-1-col:col)-400-shift;
                if(baseline[i]!=0 && actual[i]==0) throw new Exception("Lost a guarded sample during translation");
                if(dx>=0 && (rev?curr[i]:255-curr[i])>77) {
                    if(baseline[i]==0) sourceMiss++;
                    if(actual[i]==0) outMiss++;
                } else if (dx< -24 && actual[i]>0) offPanel++;
                else if(actual[i]>0 && baseline[i]==0) added++;
            }
            count++;
        }
        Console.WriteLine("{0} displaced poses, missed {1}->{2}, panel {3}, additional guard {4}",count,sourceMiss,outMiss,offPanel,added);
        VisualCheck(offPanel==0 && sourceMiss>0 && outMiss==0,"Weak translated silhouette coverage");
    }
}
