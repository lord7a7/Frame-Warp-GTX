// Hardware regression tests for the GTX HUD history, edge guard and mask.
// Reuse GpuTest's D3D11 harness. No ReShade or game process is required.
using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Runtime.InteropServices;
using Ptr = System.IntPtr;

class VisualTest {
    public static int Main() {
        try { GpuTest.CheckVisuals(); return 0; }
        catch(Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
}
unsafe partial class GpuTest {
    static string ShaderText(string name) {
        string cpp=File.ReadAllText(@"src\framewarp.cpp");
        int start=cpp.IndexOf("static const char "+name+"_SOURCE[] =");
        if(start<0) throw new Exception(name);
        if(name=="APART" || name=="UNHUD") {
            start=cpp.IndexOf("R\"HLSL(",start)+7;
            return cpp.Substring(start,cpp.IndexOf(")HLSL\"",start)-start);
        }
        string block=cpp.Substring(start,cpp.IndexOf("\";",start)+1-start);
        StringBuilder code=new StringBuilder();
        foreach(Match m in Regex.Matches(block,"\"([^\"]+)\""))
            code.Append(Regex.Unescape(m.Groups[1].Value));
        return code.ToString();
    }
    static Ptr CompilePass(string name, string source) {
        Ptr code,errors,cs;
        byte[] text=Encoding.ASCII.GetBytes(source);
        int hr=D3DCompile(text,(UIntPtr)text.Length,name,Ptr.Zero,Ptr.Zero,"main","cs_5_0",0,0,out code,out errors);
        if(errors!=Ptr.Zero) Console.WriteLine(Marshal.PtrToStringAnsi(Fn<Blob>(errors,3)(errors)));
        Check(hr);
        Check(Fn<CreateCS>(dev,18)(dev,Fn<Blob>(code,3)(code),Fn<Blob>(code,4)(code),Ptr.Zero,out cs));
        Marshal.Release(code);
        if(errors!=Ptr.Zero) Marshal.Release(errors);
        return cs;
    }
    static void BindShader(string name, string source) {
        Ptr cs=CompilePass(name,source);
        Fn<SetCS>(ctx,69)(ctx,cs,Ptr.Zero,0);
        Marshal.Release(cs);
    }
    static bool warpBound;
    static uint visualMaskW,visualMaskH;
    static byte[] RenderPass(string name, params byte[][] layers) {
        if(name!="WARP") { warpBound=false; BindShader(name,ShaderText(name)); }
        else if(!warpBound) {
            warpBound=true;
            string raw=File.ReadAllText(@"gtx\warp.h");
            int s=raw.IndexOf("R\"HLSL(")+7;
            BindShader(name,raw.Substring(s,raw.IndexOf(")HLSL\"",s)-s));
        }
        return RenderBound(name,layers);
    }
    // For long sweeps, allow the caller to reuse the same compiled shaders.
    static byte[] RenderBound(string name, params byte[][] layers) {
        bool single=name=="MASK";
        Ptr* views=stackalloc Ptr[4];
        for(int i=0;i<4;i++) {
            bool r8=single || (name=="WARP" && i==3);
            uint iw=(name=="WARP" && i==3)?visualMaskW:w;
            uint ih=(name=="WARP" && i==3)?visualMaskH:h;
            if(i<layers.Length && (iw==0 || ih==0 || layers[i].Length!=checked((int)(iw*ih*(r8?1u:4u)))))
                throw new ArgumentException("Invalid "+name+" layer "+i+" dimensions/format");
            views[i]=i<layers.Length?Input(iw,ih,layers[i],r8):Ptr.Zero;
        }
        Fn<Set>(ctx,67)(ctx,0,4,views);
        output=Texture(w,h,128,null,single);
        staging=Texture(w,h,0,null,single);
        Ptr uav;
        Check(Fn<CreateView>(dev,8)(dev,output,Ptr.Zero,out uav));
        Fn<SetUav>(ctx,68)(ctx,0,1,&uav,Ptr.Zero);
        if(single) dispatch(ctx,(w+15)/16,(h+15)/16,1);
        else Execute();
        Fn<Copy>(ctx,47)(ctx,staging,output);
        Mapped map;
        Check(Fn<Map>(ctx,14)(ctx,staging,0,1,0,&map));
        int row=(int)w*(single?1:4);
        byte[] result=new byte[row*h];
        for(int y=0;y<h;y++) Marshal.Copy((Ptr)(map.data+y*map.pitch),result,y*row,row);
        Fn<Unmap>(ctx,15)(ctx,staging,0);
        for(int i=0;i<layers.Length;i++) Marshal.Release(views[i]);
        Marshal.Release(uav); Marshal.Release(output); Marshal.Release(staging);
        return result;
    }
    static void VisualCheck(bool ok,string message) { if(!ok) throw new Exception(message); }
    static void Turn(float yaw,float pitch,uint mw,uint mh) {
        float a=(float)h/w,c=(float)Math.Cos(yaw),s=(float)Math.Sin(yaw);
        float cp=(float)Math.Cos(pitch),sp=(float)Math.Sin(pitch);
        fixed(float* m=new float[] {c,0,0,-s,s*sp*a,cp,0,c*sp*a,0,0,1,0,s*cp,-sp/a,0,c*cp})
            Fn<Update>(ctx,48)(ctx,matrix,0,Ptr.Zero,m,0,0);
        fixed(uint* cfg=new uint[] {w,h,mw,mh,0,2,0,0})
            Fn<Update>(ctx,48)(ctx,settings,0,Ptr.Zero,cfg,0,0);
        visualMaskW=mw;visualMaskH=mh;
    }
    static double Centroid(byte[] image,int slice,int channel,bool horizontal) {
        double sum=0,total=0;
        int count=(int)(horizontal?h:w);
        for(int j=0;j<count;j++) {
            int x=horizontal?slice:j,y=horizontal?j:slice;
            double v=image[(y*w+x)*4+channel]; sum+=j*v;total+=v;
        }
        return total>250?sum/total:double.NaN;
    }
    static double Straight(byte[] image,int channel,bool horizontal,string name,double limit,int margin) {
        int length=(int)(horizontal?w:h),a=length/3,b=length*2/3;
        double ca=Centroid(image,a,channel,horizontal),cb=Centroid(image,b,channel,horizontal),worst=0;
        VisualCheck(!double.IsNaN(ca+cb),"Missing "+name);
        for(int j=margin;j<length-margin;j++) {
            double p=Centroid(image,j,channel,horizontal);
            if(double.IsNaN(p)) continue;
            worst=Math.Max(worst,Math.Abs(p-(ca+(cb-ca)*(j-a)/(b-a))));
        }
        Console.WriteLine(name+" max line error "+worst.ToString("F3")+" px");
        VisualCheck(worst<limit,name+" bends "+worst.ToString("F3")+" px");
        return worst;
    }
    // Independent mask/geometry helpers for the regression tests. These mirror
    // the shader's public conventions (pixel centres, clipped reduced-res mask
    // indices) so tests can classify source footprints without reading output.
    static int ClampI(int v,int lo,int hi) { return v<lo?lo:(v>hi?hi:v); }
    static int MaskIndex(float v,uint n) {
        int i=(int)v;
        return i<0?0:(i>=(int)n?(int)n-1:i);
    }
    static bool DestMasked(int x,int y,byte[] mask,uint mw,uint mh) {
        // Screen centres at exact mask boundaries belong to the next texel.
        int mx=(int)((x+.5)*mw/w),my=(int)((y+.5)*mh/h);
        return mask[my*(int)mw+mx]>0;
    }
    static bool ScreenTapMasked(int px,int py,byte[] mask,uint mw,uint mh) {
        px=ClampI(px,0,(int)w-1);py=ClampI(py,0,(int)h-1);
        float mx=(px+0.5f)*(float)mw/(float)w;
        float my=(py+0.5f)*(float)mh/(float)h;
        int ix=MaskIndex(mx,mw),iy=MaskIndex(my,mh);
        return mask[iy*(int)mw+ix]>0;
    }
    struct TapInfo { public double a,b,wsum,er,eg,eb; public int cls; }
    static void Projected(float dx,float dy,float yaw,int x,int y,out double a,out double b) {
        double u=2.0*(x+0.5)/w-1.0,v=1.0-2.0*(y+0.5)/h;
        double c=Math.Cos(yaw),s=Math.Sin(yaw),den=c-s*u;
        a=((u*c+s+2.0*dx/w)/den+1.0)*w/2.0-0.5;
        b=(1.0-(v-2.0*dy/h)/den)*h/2.0-0.5;
    }
    // cls: 0 = clean footprint (must equal unmasked projection), 1 = footprint
    // straddles the mask (mask-aware bilinear), 2 = every contributing texel
    // masked (bounded disocclusion fill only here), -1 = clamped frame border.
    static TapInfo AnalyzeSource(float dx,float dy,float yaw,int x,int y,byte[] scene,byte[] mask,uint mw,uint mh) {
        TapInfo t=new TapInfo();t.cls=-1;
        double a,b;Projected(dx,dy,yaw,x,y,out a,out b);
        t.a=a;t.b=b;
        if(a<0 || a>w-2 || b<0 || b>h-2) return t;
        int bx=(int)Math.Floor(a),by=(int)Math.Floor(b);
        double fx=a-bx,fy=b-by;
        int x0=ClampI(bx,0,(int)w-1),x1=ClampI(bx+1,0,(int)w-1);
        int y0=ClampI(by,0,(int)h-1),y1=ClampI(by+1,0,(int)h-1);
        double k00=ScreenTapMasked(x0,y0,mask,mw,mh)?0:1;
        double k10=ScreenTapMasked(x1,y0,mask,mw,mh)?0:1;
        double k01=ScreenTapMasked(x0,y1,mask,mw,mh)?0:1;
        double k11=ScreenTapMasked(x1,y1,mask,mw,mh)?0:1;
        double w00=(1-fx)*(1-fy)*k00,w10=fx*(1-fy)*k10;
        double w01=(1-fx)*fy*k01,w11=fx*fy*k11;
        double wsum=w00+w10+w01+w11;t.wsum=wsum;
        if(wsum>1e-9) {
            int i00=(y0*(int)w+x0)*4,i10=(y0*(int)w+x1)*4;
            int i01=(y1*(int)w+x0)*4,i11=(y1*(int)w+x1)*4;
            t.er=(scene[i00]*w00+scene[i10]*w10+scene[i01]*w01+scene[i11]*w11)/wsum;
            t.eg=(scene[i00+1]*w00+scene[i10+1]*w10+scene[i01+1]*w01+scene[i11+1]*w11)/wsum;
            t.eb=(scene[i00+2]*w00+scene[i10+2]*w10+scene[i01+2]*w01+scene[i11+2]*w11)/wsum;
        }
        t.cls=wsum>0.99999?0:(wsum>1e-5?1:2);
        return t;
    }
    static bool ChordCrossesMask(float dx,float dy,float yaw,int x,int y,byte[] mask,uint mw,uint mh) {
        double a,b;Projected(dx,dy,yaw,x,y,out a,out b);
        double x0=x+0.5,y0=y+0.5,x1=a+0.5,y1=b+0.5;
        for(int k=1;k<16;k++) {
            double t=k/16.0,qx=x0+(x1-x0)*t,qy=y0+(y1-y0)*t;
            float ux=(float)(qx/w),uy=(float)(qy/h);
            int mx=MaskIndex(ux*mw,mw),my=MaskIndex(uy*mh,mh);
            if(mask[my*(int)mw+mx]>0) return true;
        }
        return false;
    }
    static void CheckCleanRun(byte[] image,byte[] baseline,byte[] scene,byte[] mask,uint mw,uint mh,
        float dx,float dy,float yaw,int y,int x0,int x1,int maxRepeat,string tag,
        out int validCount,out int partialCount,out int fillCount) {
        validCount=partialCount=fillCount=0;
        int prev=-1,repeat=0,bestRepeat=0;bool inFill=false;
        for(int x=x0;x<x1;x++) {
            int i=(y*(int)w+x)*4;
            if(DestMasked(x,y,mask,mw,mh)) {
                for(int c=0;c<4;c++)
                    VisualCheck(image[i+c]==scene[i+c],tag+" weapon not preserved at "+x+" c"+c);
                inFill=false;continue;
            }
            TapInfo t=AnalyzeSource(dx,dy,yaw,x,y,scene,mask,mw,mh);
            if(t.cls<0) { inFill=false;continue; }
            VisualCheck(image[i+2]<=145,tag+" foreground colour leaked at "+x+" (B="+image[i+2]+")");
            if(t.cls==0) {
                validCount++;
                for(int c=0;c<4;c++)
                    VisualCheck(Math.Abs(image[i+c]-baseline[i+c])<=1,
                        tag+" valid background displaced at "+x+","+y+" c"+c+" got "+image[i+c]+" want "+baseline[i+c]);
                inFill=false;
            } else if(t.cls==1) {
                partialCount++;
                VisualCheck(Math.Abs(image[i]-t.er)<=1.05 && Math.Abs(image[i+1]-t.eg)<=1.05 && Math.Abs(image[i+2]-t.eb)<=1.05,
                    tag+" mask-aware bilinear mismatch at "+x+","+y);
                inFill=false;
            } else {
                fillCount++;
                int value=image[i];
                if(inFill) {
                    VisualCheck(value>=prev,tag+" fill reversed at "+x+" ("+value+" < "+prev+")");
                    VisualCheck(value-prev<=3,tag+" fill jump at "+x+" ("+value+" from "+prev+")");
                    repeat=value==prev?repeat+1:1;
                    bestRepeat=Math.Max(bestRepeat,repeat);
                } else { repeat=1;bestRepeat=Math.Max(bestRepeat,1); }
                prev=value;inFill=true;
            }
        }
        VisualCheck(bestRepeat<=maxRepeat,tag+" repeated fill pixels: "+bestRepeat+" > "+maxRepeat);
    }
    static void ProjectiveLines() {
        w=1920;h=1080;
        byte[] lines=new byte[w*h*4];
        for(int y=0;y<h;y++) for(int x=0;x<w;x++) {
            int i=(int)((y*w+x)*4);
            lines[i]=(byte)(Math.Abs(x-1160)<=2?255:0);
            lines[i+1]=(byte)(Math.Abs(y-420)<=2?255:0);
            lines[i+2]=(byte)(Math.Abs(x-(650+0.55*y))<=2.5?255:0);
            lines[i+3]=255;
        }
        foreach(int sign in new int[] {-1,1}) {
            Turn(sign*0.05235988f,sign*0.03490659f,0,0);
            byte[] image=RenderPass("WARP",lines);
            Straight(image,0,false,"3 deg pillar "+sign,1,8);
            Straight(image,1,true,"2 deg floor "+sign,1,8);
            Straight(image,2,false,"Diagonal interior "+sign,1,128);
            // At an outer tip, the requested scene can be outside the real
            // render. Measure this boundary compression separately, explicitly.
            Straight(image,2,false,"Diagonal boundary tips "+sign,30,8);
        }
    }
    static void ContinuousRamp() {
        foreach(float angle in new float[] {3,10}) foreach(bool lowRes in new bool[] {false,true}) foreach(int sign in new int[] {-1,1}) {
            w=1920;h=1080; uint mw=lowRes?1280u:w,mh=lowRes?720u:h;
            // Keep all projected samples on the ramp. A clipped input creates false repeats.
            int left=930,right=1080,origin=sign>0?855:900;
            byte[] scene=new byte[w*h*4],mask=new byte[mw*mh];
            for(int y=0;y<mh;y++) for(int x=0;x<mw;x++)
                if((x+.5)*w/mw>=left && (x+.5)*w/mw<right) mask[y*mw+x]=255;
            for(int y=0;y<h;y++) for(int x=0;x<w;x++) {
                int i=(int)((y*w+x)*4);scene[i]=(byte)Math.Max(0,Math.Min(255,x-origin));
                scene[i+1]=60;scene[i+2]=30;scene[i+3]=255;
                if(mask[(uint)((y+.5)*mh/h)*mw+(uint)((x+.5)*mw/w)]>0) {scene[i]=255;scene[i+1]=0;scene[i+2]=255;}
            }
            Turn(sign*angle*(float)Math.PI/180,0,mw,mh);
            byte[] image=RenderPass("WARP",scene,scene,scene,mask);
            int start=sign>0?810:right,end=sign>0?left:1200,prev=-1,run=0,longest=0;
            if(angle==10) {start=sign>0?left-70:right;end=sign>0?left:right+70;}
            for(int x=start;x<end;x++) {
                int i=(int)((h/2*w+x)*4),value=image[i];
                VisualCheck(image[i+2]<=31,"1080p weapon color at "+x);
                VisualCheck(value>=prev,"1080p weapon fill reversed at "+x+" ("+value+" < "+prev+")");
                run=value==prev?run+1:1;longest=Math.Max(longest,run);prev=value;
            }
            VisualCheck(longest<=(angle==3?4:6),"1080p broad weapon repeat "+longest);
            Console.WriteLine("PASS: 1080p "+angle+" deg weapon, direction "+sign+", mask "+mw+"x"+mh+", longest repeat "+longest);
        }
        w=240;h=128;
        foreach(float shift in new float[] {-24.5f,24.5f}) foreach(int width in new int[] {1,20}) {
            byte[] scene=new byte[w*h*4],mask=new byte[w*h];
            for(int y=0;y<h;y++) for(int x=0;x<w;x++) {
                int i=(int)((y*w+x)*4);scene[i]=(byte)x;scene[i+1]=60;scene[i+2]=30;scene[i+3]=255;
                if(x>=110 && x<110+width) {mask[y*w+x]=255;scene[i]=255;scene[i+2]=255;}
            }
            Params(shift,0,w,h,false,0);visualMaskW=w;visualMaskH=h;
            byte[] image=RenderPass("WARP",scene,scene,scene,mask);
            int start=shift>0?50:110+width,end=shift>0?110:190,prev=-1,run=0,longest=0;
            for(int x=start;x<end;x++) {
                int i=(int)((64*w+x)*4),v=image[i];
                VisualCheck(image[i+2]<=31 && v>=prev,"Thin/fractional weapon failure at "+x);
                run=v==prev?run+1:1;longest=Math.Max(longest,run);prev=v;
            }
            VisualCheck(longest<=3,"Thin/fractional broad repeat "+longest);
            Console.WriteLine("PASS: fractional weapon shift "+shift+", width "+width+", longest repeat "+longest);
        }
    }
    static void WeaponStrips() {
        foreach(float angle in new float[] {3,10}) foreach(bool lowRes in new bool[] {false,true}) foreach(int sign in new int[] {-1,1}) {
            w=1920;h=1080;uint mw=lowRes?1280u:w,mh=lowRes?720u:h;
            int left=930,right=1080,origin=sign>0?855:900;
            byte[] scene=new byte[w*h*4],mask=new byte[mw*mh];
            for(int y=0;y<mh;y++) for(int x=0;x<mw;x++)
                if((x+.5)*w/mw>=left && (x+.5)*w/mw<right) mask[y*mw+x]=255;
            for(int y=0;y<h;y++) for(int x=0;x<w;x++) {
                int i=(int)((y*w+x)*4);scene[i]=(byte)Math.Max(0,Math.Min(255,x-origin));
                scene[i+1]=60;scene[i+2]=30;scene[i+3]=255;
                if(DestMasked(x,y,mask,mw,mh)) {scene[i]=255;scene[i+1]=0;scene[i+2]=255;}
            }
            float yaw=sign*angle*(float)Math.PI/180;
            Turn(yaw,0,0,0);
            byte[] baseline=RenderPass("WARP",scene);
            Turn(yaw,0,mw,mh);
            byte[] image=RenderPass("WARP",scene,scene,scene,mask);
            int start=sign>0?810:right,end=sign>0?left:1200;
            if(angle==10) {start=sign>0?left-70:right;end=sign>0?left:right+70;}
            int validCount,partialCount,fillCount;
            CheckCleanRun(image,baseline,scene,mask,mw,mh,0,0,yaw,(int)h/2,start,end,angle==3?4:6,
                "1080p weapon",out validCount,out partialCount,out fillCount);
            VisualCheck(validCount>0 && partialCount>0 && fillCount>0,
                "1080p weapon coverage missing: valid "+validCount+" partial "+partialCount+" fill "+fillCount);
            Console.WriteLine("PASS: 1080p "+angle+" deg weapon, direction "+sign+", mask "+mw+"x"+mh+", valid "+validCount+" preserved, fill "+fillCount);
        }
        w=240;h=128;
        foreach(float shift in new float[] {-24.5f,24.5f}) foreach(int width in new int[] {1,20}) {
            byte[] scene=new byte[w*h*4],mask=new byte[w*h];
            for(int y=0;y<h;y++) for(int x=0;x<w;x++) {
                int i=(int)((y*w+x)*4);scene[i]=(byte)x;scene[i+1]=60;scene[i+2]=30;scene[i+3]=255;
                if(x>=110 && x<110+width) {mask[y*w+x]=255;scene[i]=255;scene[i+2]=255;}
            }
            Params(shift,0,0,0,false,0);
            byte[] baseline=RenderPass("WARP",scene);
            Params(shift,0,w,h,false,0);visualMaskW=w;visualMaskH=h;
            byte[] image=RenderPass("WARP",scene,scene,scene,mask);
            int start=shift>0?50:110+width,end=shift>0?110:190;
            int validCount,partialCount,fillCount;
            CheckCleanRun(image,baseline,scene,mask,w,h,shift,0,0,64,start,end,width==1?3:3,
                "Fractional weapon",out validCount,out partialCount,out fillCount);
            VisualCheck(validCount>0 && partialCount>0,"Fractional weapon missing valid/partial coverage");
            if(width==1) VisualCheck(fillCount==0,"One-pixel strip should be resolved by mask-aware bilinear, not fill");
            else VisualCheck(fillCount>0,"Twenty-pixel strip did not exercise bounded fill");
            Console.WriteLine("PASS: fractional weapon shift "+shift+", width "+width+", valid "+validCount+", partial "+partialCount+", fill "+fillCount);
        }
    }
    static void ThinAndMovingMasks() {
        // A thin foreground must never leave holes or a wide repeated plateau.
        w=240;h=128;
        foreach(float dx in new float[] {24.5f,-24.5f}) {
            byte[] scene=new byte[w*h*4],mask=new byte[w*h];
            for(int y=0;y<h;y++) for(int x=0;x<w;x++) {
                int i=(int)((y*w+x)*4);scene[i]=(byte)x;scene[i+1]=60;scene[i+2]=30;scene[i+3]=255;
                if(x==110) {mask[y*w+x]=255;scene[i]=255;scene[i+2]=255;}
            }
            Params(dx,0,0,0,false,0);byte[] baseline=RenderPass("WARP",scene);
            Params(dx,0,w,h,false,0);visualMaskW=w;visualMaskH=h;
            byte[] image=RenderPass("WARP",scene,scene,scene,mask);
            int valid,partial,fill;
            CheckCleanRun(image,baseline,scene,mask,w,h,dx,0,0,64,40,200,3,"Thin vertical mask",out valid,out partial,out fill);
            VisualCheck(valid>0 && partial>0 && fill==0,"Thin vertical mask coverage unexpected");
        }
        // Thin diagonal foreground under combined yaw and vertical shift.
        w=320;h=180;
        {
            byte[] scene=new byte[w*h*4],mask=new byte[w*h];
            for(int y=0;y<h;y++) for(int x=0;x<w;x++) {
                int i=(int)((y*w+x)*4);
                scene[i]=(byte)((x*3+y)%251);scene[i+1]=(byte)((y*5+x/3)%241);scene[i+2]=40;scene[i+3]=255;
            }
            for(int k=0;k<50;k++) { int x=130+k,y=60+k; mask[y*w+x]=255;scene[(y*w+x)*4]=250;scene[(y*w+x)*4+1]=0;scene[(y*w+x)*4+2]=250; }
            Params(0,0,0,0,false,0.05235988f);byte[] baseline=RenderPass("WARP",scene);
            Params(0,0,w,h,false,0.05235988f);visualMaskW=w;visualMaskH=h;
            byte[] image=RenderPass("WARP",scene,scene,scene,mask);
            int valid=0,partial=0;
            for(int y=20;y<h-20;y++) for(int x=20;x<w-20;x++) {
                int i=(int)((y*w+x)*4);
                if(DestMasked(x,y,mask,w,h)) continue;
                TapInfo t=AnalyzeSource(0,0,0.05235988f,x,y,scene,mask,w,h);
                if(t.cls<0) continue;
                VisualCheck(image[i+2]<=145,"Thin diagonal leaked foreground at "+x+","+y);
                if(t.cls==0) {
                    valid++;
                    for(int c=0;c<4;c++) VisualCheck(Math.Abs(image[i+c]-baseline[i+c])<=1,"Thin diagonal displaced valid background at "+x+","+y);
                } else if(t.cls==1) {
                    partial++;
                    VisualCheck(Math.Abs(image[i]-t.er)<=1.05 && Math.Abs(image[i+1]-t.eg)<=1.05 && Math.Abs(image[i+2]-t.eb)<=1.05,"Thin diagonal mask-aware bilinear mismatch at "+x+","+y);
                }
            }
            VisualCheck(valid>1000 && partial>0,"Thin diagonal coverage missing");
        }
        // Moving masks across frames: destination-owned weapon stays fixed,
        // valid scenery matches projection, and no stale foreground leaks.
        foreach(bool lowRes in new bool[] {false,true}) {
            w=320;h=180;uint mw=lowRes?240u:320u,mh=lowRes?135u:180u;
            for(int frame=0;frame<12;frame++) {
                int mx=96+(frame%12)*5,my=92;
                byte[] mask=new byte[mw*mh];
                for(int y=0;y<mh;y++) for(int x=0;x<mw;x++) {
                    double sx=(x+.5)*w/mw,sy=(y+.5)*h/mh;
                    if(sx>=mx && sx<mx+24 && sy>=my) mask[y*mw+x]=255;
                }
                byte[] scene=new byte[w*h*4];
                for(int y=0;y<h;y++) for(int x=0;x<w;x++) {
                    int i=(int)((y*w+x)*4);
                    // Smooth, non-repeating gradient (changes per frame) so a
                    // stale fill or duplicated strip would be unambiguous.
                    int r=Math.Min(255,(x*250)/((int)w-1)+frame*2),g=Math.Min(255,(y*250)/((int)h-1)+frame*3);
                    scene[i]=(byte)r;scene[i+1]=(byte)g;scene[i+2]=40;scene[i+3]=255;
                    if(DestMasked(x,y,mask,mw,mh)) {scene[i]=250;scene[i+1]=0;scene[i+2]=250;}
                }
                float dx=frame%2==0?24.5f:-24.5f,dy=frame%3==0?0.0f:(frame%3==1?6.5f:-6.5f);
                Params(dx,dy,0,0,false,0);byte[] baseline=RenderPass("WARP",scene);
                Params(dx,dy,mw,mh,false,0);visualMaskW=mw;visualMaskH=mh;
                byte[] image=RenderPass("WARP",scene,scene,scene,mask);
                int valid=0,partial=0,fill=0;
                for(int y=0;y<h;y+=3) {
                    int v,p,f;
                    CheckCleanRun(image,baseline,scene,mask,mw,mh,dx,dy,0,y,0,(int)w,6,"Moving mask",out v,out p,out f);
                    valid+=v;partial+=p;fill+=f;
                }
                VisualCheck(valid>1000 && partial>0 && fill>0,
                    "Moving mask frame "+frame+" coverage missing: valid "+valid+" partial "+partial+" fill "+fill);
            }
            Console.WriteLine("PASS: moving mask sequence ("+(lowRes?"reduced":"full")+" resolution) preserves weapon and valid background.");
        }
    }
    static void GeometricValidSamples() {
        // A mask must never displace a valid background sample, including one
        // whose destination-to-source chord crosses the foreground silhouette.
        w=480;h=270;
        foreach(int maskKind in new int[] {0,1}) foreach(bool lowRes in new bool[] {false,true}) {
            uint mw=lowRes?320u:480u,mh=lowRes?180u:270u;
            int x0=maskKind==0?192:220,x1=maskKind==0?288:244;
            byte[] mask=new byte[mw*mh];
            for(int y=0;y<mh;y++) for(int x=0;x<mw;x++) {
                double sx=(x+.5)*w/mw,sy=(y+.5)*h/mh;
                if(sx>=x0 && sx<x1 && sy>=135) mask[y*mw+x]=255;
            }
            byte[] scene=new byte[w*h*4];
            for(int y=0;y<h;y++) for(int x=0;x<w;x++) {
                int i=(int)((y*w+x)*4);
                int r=(x*255)/((int)w-1),g=(y*255)/((int)h-1),b=40;
                if(Math.Abs(x-90)<3 || Math.Abs(x-330)<3) { r=230;g=230;b=80; }
                if(Math.Abs(y-70)<2) { r=220;g=220;b=60; }
                if(Math.Abs(x-(40+0.5*y))<2) { r=245;g=245;b=90; }
                if((x/24+y/24)%2==0) r=(r+36)%256;
                scene[i]=(byte)r;scene[i+1]=(byte)g;scene[i+2]=(byte)b;scene[i+3]=255;
                if(DestMasked(x,y,mask,mw,mh)) {scene[i]=250;scene[i+1]=0;scene[i+2]=250;}
            }
            float[] yaws={0.1745329f,-0.1745329f,0.05235988f,-0.05235988f};
            float[] dxs={0,0,12,-12},dys={0,0,-8,8};
            for(int k=0;k<4;k++) {
                float dx=dxs[k],dy=dys[k],yaw=yaws[k];
                Params(dx,dy,0,0,false,yaw);byte[] baseline=RenderPass("WARP",scene);
                Params(dx,dy,mw,mh,false,yaw);visualMaskW=mw;visualMaskH=mh;
                byte[] image=RenderPass("WARP",scene,scene,scene,mask);
                int valid=0,partial=0,fill=0,behind=0;
                for(int y=0;y<h;y+=2) for(int x=0;x<w;x+=2) {
                    int i=(int)((y*w+x)*4);
                    if(DestMasked(x,y,mask,mw,mh)) {
                        for(int c=0;c<4;c++) VisualCheck(image[i+c]==scene[i+c],"Geometric weapon not preserved at "+x+","+y);
                        continue;
                    }
                    TapInfo t=AnalyzeSource(dx,dy,yaw,x,y,scene,mask,mw,mh);
                    if(t.cls<0) continue;
                    VisualCheck(image[i+2]<=145,"Geometric valid/fill leaked foreground at "+x+","+y);
                    if(t.cls==0) {
                        valid++;
                        for(int c=0;c<4;c++)
                            VisualCheck(Math.Abs(image[i+c]-baseline[i+c])<=1,
                                "Geometric valid background displaced at "+x+","+y+" k"+k+" c"+c+" got "+image[i+c]+" want "+baseline[i+c]);
                        if(ChordCrossesMask(dx,dy,yaw,x,y,mask,mw,mh)) behind++;
                    } else if(t.cls==1) {
                        partial++;
                        VisualCheck(Math.Abs(image[i]-t.er)<=1.05 && Math.Abs(image[i+1]-t.eg)<=1.05 && Math.Abs(image[i+2]-t.eb)<=1.05,
                            "Geometric mask-aware bilinear mismatch at "+x+","+y+" k"+k);
                    } else fill++;
                }
                VisualCheck(valid>5000 && partial>0 && fill>0,
                    "Geometric coverage missing k"+k+": valid "+valid+" partial "+partial+" fill "+fill);
                if(maskKind==1 && k<2) VisualCheck(behind>0,"No valid background behind silhouette exercised");
                Console.WriteLine("PASS: geometric valid background k"+k+", mask "+mw+"x"+mh+", valid "+valid+", behind silhouette "+behind+", fill "+fill);
            }
        }
    }
    static void BoundaryContinuity() {
        w=240;h=128;
        foreach(bool bottom in new[]{true,false}) {
            byte[] scene=new byte[4*w*h],mask=new byte[w*h];
            for(int y=0;y<h;y++) for(int x=0;x<w;x++) {
                int i=(int)(y*w+x);
                bool fixedPixel=bottom?y>=64:((x>=100 && x<120) || (x>=140 && x<160));
                mask[i]=(byte)(fixedPixel?255:0);
                scene[i*4]=(byte)(bottom?y:(x<130?0:255));
                scene[i*4+1]=(byte)((bottom?x:y)%8<4?20:230);
                scene[i*4+2]=(byte)(fixedPixel?255:0);
                scene[i*4+3]=255;
            }
            Params(bottom?0:24.5f,bottom?24.5f:0,w,h,false,0);
            visualMaskW=w;visualMaskH=h;
            byte[] image=RenderPass("WARP",scene,scene,scene,mask);
            if(bottom) {
                for(int x=0;x<w;x++) for(int y=39;y<64;y++) {
                    int i=(int)((y*w+x)*4);
                    VisualCheck(image[i]>=image[i-4*w] && image[i]-image[i-4*w]<=2 &&
                        Math.Abs(image[i]-(y+24.5))<=1.5 && image[i+2]==0,"Bottom fill boundary jump");
                }
            } else {
                for(int y=0;y<h;y++) for(int x=120;x<136;x++) {
                    int i=(int)((y*w+x)*4);
                    VisualCheck(image[i]==255 && image[i+1]==scene[i+1] && image[i+2]==0,"Disconnected mask crossed step");
                }
            }
        }
        byte[] split=new byte[w*h],step=new byte[w*h*4];
        for(int i=0;i<w*h;i++) {
            int x=i%(int)w;
            bool fixedPixel=(x>=90 && x<=102) || (x>=104 && x<=112);
            split[i]=(byte)(fixedPixel?255:0);
            step[i*4]=(byte)(x<=103?255:0);
            step[i*4+2]=split[i];
            step[i*4+3]=255;
        }
        Params(24,0,w,h,false,0);
        byte[] gap=RenderPass("WARP",step,step,step,split);
        VisualCheck(gap[76*4]==255 && gap[76*4+2]==0,"Missed one-pixel gap three pixels from source");
        Console.WriteLine("PASS: bottom-edge gradient, one-pixel gap and disconnected step/checker continuity.");
    }
    public static void CheckVisuals() {
        Start(@"gtx\warp.h");
        w=240;h=128;
        byte[] bg=new byte[w*h*4],mask=new byte[w*h];
        for(int y=0;y<h;y++) for(int x=0;x<w;x++) {
            int i=(int)((y*w+x)*4);
            bg[i]=(byte)x; bg[i+1]=60; bg[i+2]=30; bg[i+3]=255;
            if(x==y) mask[y*w+x]=255;
        }
        float* constants=stackalloc float[16];
        for(int j=0;j<16;j++) constants[j]=j==0?0.5f:(j==1?1f:0f);
        Fn<Update>(ctx,48)(ctx,matrix,0,Ptr.Zero,constants,0,0);
        byte[] grown=RenderPass("MASK",mask);
        for(int d=-4;d<=4;d++) VisualCheck(grown[64*w+64+d]==255,"Diagonal gap at "+d);
        VisualCheck(grown[64*w+69]==0,"Mask too wide");
        Console.WriteLine("PASS: thin diagonal has no 1 px holes.");
        byte[] isolated=new byte[w*h];isolated[70*w+200]=255;
        byte[] tip=RenderPass("MASK",isolated);
        for(int dy=-4;dy<=4;dy++) for(int dx=-4;dx<=4;dx++)
            VisualCheck(tip[(70+dy)*w+200+dx]==(dx*dx+dy*dy<=9?255:0),"Isolated mask tip at "+dx+","+dy);
        Console.WriteLine("PASS: isolated tip includes all immediate diagonals and exactly the radius-3 disc.");
        byte[] real=(byte[])bg.Clone(), made=(byte[])bg.Clone();
        for(int y=20;y<65;y++) for(int x=110;x<114;x++) {
            int i=(int)((y*w+x)*4);
            // Shift generated glyph by 3 px (12 bytes) to verify moving-HUD protection.
            real[i+1]=255; made[i+12+2]=255;
        }
        made[96*w*4+108*4]=240;
        byte[] cover=RenderPass("COVER",real,bg);
        byte[] hist=RenderPass("APART",bg,cover);
        Ptr hudConstants=Buffer(80);
        fixed(float* zeros=new float[20]) Fn<Update>(ctx,48)(ctx,hudConstants,0,Ptr.Zero,zeros,0,0);
        Fn<Set>(ctx,71)(ctx,0,1,&hudConstants);
        byte[] under=RenderPass("UNHUD",made,hist);
        Ptr original=matrix;
        Fn<Set>(ctx,71)(ctx,0,1,&original);
        Marshal.Release(hudConstants);
        for(int x=105;x<121;x++) for(int c=0;c<3;c++) {
            int i=(int)((32*w+x)*4+c);
            VisualCheck(under[i]==bg[i],"Stale glyph at "+x);
        }
        VisualCheck(under[96*w*4+108*4]==240,"Lost generated scenery");
        Params(6,0,0,0,true,0);
        byte[] presented=RenderPass("WARP",under,made,hist);
        for(int x=98;x<125;x++) {
            int i=(int)((32*w+x)*4);
            VisualCheck(presented[i+1]==60 && presented[i+2]==made[i+2],"Doubled glyph at "+x);
        }
        Console.WriteLine("PASS: 3 px shifted HUD glyph changes colour once, no ghost, generated scenery preserved.");

        // Verify mask-aware bilinear filtering blocks bright weapon color bleed,
        // valid background keeps exact projection, and only genuinely hidden
        // samples use the bounded monotone disocclusion fill.
        byte[] bleedScene=(byte[])bg.Clone(),bleedMask=new byte[w*h];
        for(int y=40;y<88;y++) for(int x=110;x<130;x++) {
            int i=(int)((y*w+x)*4);
            bleedScene[i]=255;bleedScene[i+1]=0;bleedScene[i+2]=255; // magenta weapon
            bleedMask[y*w+x]=255;
        }
        Params(24.5f,0,0,0,false,0);
        fixed(uint* bc=new uint[] {w,h,0,0,0,2,0,0})
            Fn<Update>(ctx,48)(ctx,settings,0,Ptr.Zero,bc,0,0);
        byte[] bleedBaseline=RenderPass("WARP",bleedScene);
        Params(24.5f,0,w,h,false,0);
        fixed(uint* fc=new uint[] {w,h,w,h,0,2,0,0})
            Fn<Update>(ctx,48)(ctx,settings,0,Ptr.Zero,fc,0,0);
        visualMaskW=w;visualMaskH=h;
        byte[] bleedOut=RenderPass("WARP",bleedScene,bleedScene,bleedScene,bleedMask);
        int bleedValid,bleedPartial,bleedFill;
        CheckCleanRun(bleedOut,bleedBaseline,bleedScene,bleedMask,w,h,24.5f,0,0,64,60,140,3,
            "Bleed row",out bleedValid,out bleedPartial,out bleedFill);
        VisualCheck(bleedValid>20 && bleedPartial>0 && bleedFill>10,
            "Bleed coverage missing: valid "+bleedValid+" partial "+bleedPartial+" fill "+bleedFill);
        Console.WriteLine("PASS: masked bilinear blocks weapon bleed; valid background exact; bounded fill non-reversing (valid "+bleedValid+", partial "+bleedPartial+", fill "+bleedFill+").");

        // Verify full 1.0x center correction for a 10 deg turn at 90 deg HFOV
        // (travel = 0.5 * tan(10 deg) = 0.0882, must NOT be throttled down to ~5.4 deg).
        Params(0,0,0,0,false,0.1745329f);
        fixed(uint* cfg=new uint[] {w,h,0,0,0,2,0,0})
            Fn<Update>(ctx,48)(ctx,settings,0,Ptr.Zero,cfg,0,0);
        byte[] turn10=RenderPass("WARP",bg);
        double expectedX = 120.0 + 120.0 * Math.Tan(0.1745329f) - 0.5;
        int gotX = turn10[64*w*4 + 120*4];
        VisualCheck(Math.Abs(gotX - expectedX) <= 2.5,"10 deg center turn throttled: expected ~"+expectedX.ToString("F1")+" got "+gotX);
        Console.WriteLine("PASS: 10 deg center turn keeps full crosshair responsiveness ("+gotX+" vs "+expectedX.ToString("F1")+").");

        Params(50,0,0,0,false,0);
        fixed(uint* cfg=new uint[] {w,h,0,0,0,2,0,0})
            Fn<Update>(ctx,48)(ctx,settings,0,Ptr.Zero,cfg,0,0);
        byte[] edge=RenderPass("WARP",bg);
        int last=-1, run=0;
        for(int x=0;x<w;x++) {
            int value=edge[x*4];
            run=(value==last)?run+1:1;
            VisualCheck(value>=last && run<=3,"Fold or clamped edge at "+x);
            last=value;
        }
        // Visual 9 preserves near-full center responsiveness (travel=50/240=0.208 -> ~168 px)
        // instead of Visual 8's aggressive throttling (~129 px), while keeping border fold-free.
        VisualCheck(edge[120*4]>=164 && edge[120*4]<=171 && last==239,"Unexpected centre ("+edge[120*4]+") or edge ("+last+")");
        Console.WriteLine("PASS: fast pan preserves full direction, centre responsiveness ("+edge[120*4]+"), and detail at the border.");
        ProjectiveLines();
        BoundaryContinuity();
        ContinuousRamp();
        WeaponStrips();
        ThinAndMovingMasks();
        GeometricValidSamples();
    }
}
