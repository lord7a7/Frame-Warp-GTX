// GPU prototype, intentionally excluded from the add-on. RGBA8 test data
// models the clean RGB, independent mask and depth of a previous real frame.
using System;
using System.IO;
using System.Runtime.InteropServices;
using Ptr=System.IntPtr;

class HistoryTest {
    public static int Main() {
        try { GpuTest.CheckHistory(); return 0; }
        catch(Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
}
unsafe partial class GpuTest {
    struct Stamp {
        public uint id,mask;
        public int width,mode,upscaler,weapon;
        public bool ads,cut,generated,depth;
        public double angle,position,fov;
        public bool Compatible(Stamp other) {
            // Rotation only. Deny unreconciled translation and FG phases.
            return depth && other.depth && !cut && !generated && !other.generated &&
                width==other.width && mode==other.mode && upscaler==other.upscaler &&
                weapon==other.weapon && ads==other.ads && Math.Abs(fov-other.fov)<.001 &&
                Math.Abs(position-other.position)<.001 && Math.Abs(angle-other.angle)<.35;
        }
    }
    public static void CheckHistory() {
        Start(@"gtx\warp.h");
        BindShader("History",File.ReadAllText(@"gtx\HistoryCandidate.hlsl"));
        w=240;h=136;
        byte[] prev=new byte[4*w*h],geom=new byte[prev.Length],old=new byte[prev.Length];
        for(int y=0;y<h;y++) for(int x=0;x<w;x++) {
            int i=(int)((w*y+x)*4);
            prev[i]=(byte)x;prev[i+1]=(byte)y;
            geom[i+1]=old[i+1]=128;
            if(x>=110 && x<130) { geom[i]=255; geom[i+1]=8; }
            if(x>=112 && x<=118) { old[i]=255;prev[i+2]=255; }
            if(y>95) old[i+1]=40;
        }
        Ptr* v=stackalloc Ptr[3];
        v[0]=Input(w,h,prev);v[1]=Input(w,h,geom);v[2]=Input(w,h,old);
        Fn<Set>(ctx,67)(ctx,0,3,v);
        output=Texture(w,h,128,null);staging=Texture(w,h,0,null);
        Ptr uav;
        Check(Fn<CreateView>(dev,8)(dev,output,Ptr.Zero,out uav));
        Fn<SetUav>(ctx,68)(ctx,0,1,&uav,Ptr.Zero);
        int accepted=0,border=0,rejected=0,contaminated=0;
        Stamp cached=new Stamp{ id=100,mask=100,depth=true,width=(int)w,fov=90 };
        for(int frame=0;frame<64;frame++) {
            Stamp now=cached; now.id++; now.mask=now.id;
            double turn=frame<32?.15:-.15;
            now.angle+=turn;
            int test=frame%16;
            switch(test) {
                case 1: now.cut=true;break;
                case 2: now.width+=40;break;
                case 3: now.position+=2;break;
                case 4: now.depth=false;break;
                case 5: now.id+=2;break;
                case 6: now.upscaler++;break;
                case 7: now.mode++;break;
                case 8: now.fov-=20;break;
                case 9: now.weapon++;break;
                case 10: now.ads=true;break;
                case 11: now.generated=true;break;
                case 12: now.angle+=1;break;
            }
            // A reversing turn sees beyond the drawn border in the old view.
            double oldTurn=test==15?double.NaN:-turn*.2;
            float c=(float)Math.Cos(oldTurn),s=(float)Math.Sin(oldTurn);
            fixed(float* m=new float[]{c,0,0,-s,0,1,0,0,0,0,1,0,s,0,0,c})
                Fn<Update>(ctx,48)(ctx,matrix,0,Ptr.Zero,m,0,0);
            uint* cfg=stackalloc uint[8];
            cfg[0]=w;cfg[1]=h;cfg[2]=now.id;cfg[3]=cached.id;
            ((float*)cfg)[4]=(float)Math.Sin(turn); ((float*)cfg)[5]=(float)Math.Cos(turn);
            cfg[6]=now.Compatible(cached)?1u:0u;cfg[7]=test==13?cached.mask-1:cached.mask;
            Fn<Update>(ctx,48)(ctx,settings,0,Ptr.Zero,cfg,0,0);
            Execute();
            Fn<Copy>(ctx,47)(ctx,staging,output);
            Mapped map;
            Check(Fn<Map>(ctx,14)(ctx,staging,0,1,0,&map));
            int hits=0;
            for(int y=0;y<h;y++) for(int x=0;x<w;x++) {
                byte* pix=map.data+y*map.pitch+x*4;
                if(pix[3]==0) continue;
                hits++;
                double ray=(x+.5)*2/w-1;
                double px=(Math.Tan(Math.Atan(ray)+oldTurn)+1)*w/2-.5;
                double py=(y+.5-h/2)/(c-ray*s)+h/2-.5;
                double drawn=(Math.Tan(Math.Atan(ray)+turn)+1)*w/2;
                double dy=(y+.5-h/2)/(Math.Cos(turn)-ray*Math.Sin(turn))+h/2;
                bool outside=drawn<0 || drawn>=w || dy<0 || dy>=h;
                if(outside) border++; else accepted++;
                if((x>=110 && x<130) || (!outside && !(drawn>=110 && drawn<130)) ||
                    pix[2]!=0 || Math.Abs(pix[0]-px)>1.001 || Math.Abs(pix[1]-py)>1.001 ||
                    py>=95 || (px>=111 && px<119)) { if(contaminated++<8) Console.WriteLine("xy {0},{1} got {2},{3},{4} expected {5},{6}, drawn {7},{8}",x,y,pix[0],pix[1],pix[2],px,py,drawn,dy); }
            }
            Fn<Unmap>(ctx,15)(ctx,staging,0);
            if(test==0 || test==14) VisualCheck(hits>100,"No valid history");
            else { VisualCheck(hits==0,"Invalid history at condition "+test);rejected++; }
            // Simulate reacquisition of a fresh real pair after each discontinuity.
            if(!now.generated) { cached.id=now.id;cached.mask=now.id; }
        }
        Console.WriteLine("64 pictures, rejected {0}, historical weapon gaps {1}, border {2}, invalid accepts {3}",rejected,accepted,border,contaminated);
        VisualCheck(accepted>0 && border>0 && contaminated==0,"History contamination");
        for(int i=0;i<3;i++) Marshal.Release(v[i]);
        Marshal.Release(uav);Marshal.Release(output);Marshal.Release(staging);
    }
}
