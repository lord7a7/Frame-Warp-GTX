// Compare the production shader against unoccluded renders of the SAME camera.
// --measure is for observing old versions with known regressions.
using System;
using Ptr = System.IntPtr;
class SequenceTest {
    public static int Main(string[] args) {
        try { GpuTest.Sequence(args.Length==1 && args[0]=="--measure"); return 0; }
        catch(Exception e) { Console.Error.WriteLine(e); return 1; }
    }
}
unsafe partial class GpuTest {
    static void SequenceCamera(float angle,float pitch,float focal,uint mw,uint mh) {
        float a=(float)h/w,c=(float)Math.Cos(angle),s=(float)Math.Sin(angle);
        float cp=(float)Math.Cos(pitch),sp=(float)Math.Sin(pitch);
        fixed(float* m=new float[]{c,0,0,-s/focal,s*sp*a,cp,0,c*sp*a/focal,0,0,1,0,s*cp*focal,-sp*focal/a,0,c*cp})
            Fn<Update>(ctx,48)(ctx,matrix,0,Ptr.Zero,m,0,0);
        fixed(uint* cfg=new uint[]{w,h,mw,mh,0,2,0,0})
            Fn<Update>(ctx,48)(ctx,settings,0,Ptr.Zero,cfg,0,0);
        visualMaskW=mw; visualMaskH=mh;
    }
    public static void Sequence(bool measure) {
        Start(@"gtx\warp.h");
        w=1920; h=1080;
        byte[] lines=new byte[w*h*4];
        for(int y=0;y<h;y++) for(int x=0;x<w;x++) {
            int i=(int)((y*w+x)*4);
            lines[i]=(byte)(Math.Abs(x-1160)<=2?255:0);
            lines[i+1]=(byte)(Math.Abs(y-420)<=2?255:0);
            lines[i+2]=(byte)(Math.Abs(x-(650+0.55*y))<=2.5?255:0);
            lines[i+3]=255;
        }
        foreach(int sign in new int[]{-1,1}) {
            SequenceCamera(sign*.05235988f,sign*.03490659f,1,0,0);
            byte[] pic=RenderPass("WARP",lines);
            Straight(pic,0,false,"Pillar "+sign,measure?2000:1,8);
            Straight(pic,1,true,"Floor "+sign,measure?2000:1,8);
            Straight(pic,2,false,"Diagonal "+sign,measure?2000:1,128);
            Straight(pic,2,false,"Tips "+sign,measure?2000:30,8);
        }
        w=240;h=135;
        int leak=0,frozen=0,maxError=0,wrong=0,trails=0,checkedPixels=0,maxJump=0;
        int[] previousError=new int[w*h]; bool[] lastValid=new bool[w*h];
        for(int t=0;t<64;t++) {
            uint mw=t%2==0?w:160u,mh=t%2==0?h:90u;
            byte[] clear=new byte[w*h*4],mask=new byte[mw*mh];
            int offset=(t<32?t:64-t)*2;
            for(int y=0;y<mh;y++) for(int x=0;x<mw;x++) {
                double u=(x+.5)*w/mw,v=(y+.5)*h/mh;
                // Reload, swap, disappearance, near wall and floor. These are
                // deliberate masks, not a claim of semantic depth classification.
                bool gun=t<18 ? Math.Abs(u-90-offset-.28*(v-70))<14 && v>45 :
                         t<30 ? (Math.Abs(u-125+.45*v)<1.1 || (u>136 && u<156 && v>90)) :
                         t<35 ? false : t<45 ? u<80 : t<54 ? v>97 :
                         Math.Abs(u-120)<25 && v>40+offset;
                if(gun) mask[y*mw+x]=255;
            }
            for(int y=0;y<h;y++) for(int x=0;x<w;x++) {
                int i=(int)((y*w+x)*4);
                clear[i]=(byte)x; clear[i+1]=(byte)y;
                clear[i+2]=(byte)(((x+offset)%17==0 || y%9==0 || (x+y)%41==0)?100:10);
                clear[i+3]=255;
            }
            byte[] scene=(byte[])clear.Clone();
            for(int y=0;y<h;y++) for(int x=0;x<w;x++) {
                int i=(int)(y*w+x);
                if(mask[(uint)((y+.5)*mh/h)*mw+(uint)((x+.5)*mw/w)]!=0) scene[i*4+2]=255;
            }
            float yaw=(float)(.18*Math.Sin(.16*t))*(t<32?1:-1);
            float pitch=(float)(.09*Math.Cos(.23*t)),focal=t>=16 && t<32?1.4f:.95f;
            SequenceCamera(yaw,pitch,focal,0,0);
            byte[] reference=RenderPass("WARP",clear);
            // Independently rotate the optical axis and intersect the image
            // plane at the actual focal length. Pixel centres straddle x=0.
            // This also catches a disabled warp in BOTH renders.
            for(int px=119;px<=120;px++) {
                double rx=(px+.5-w*.5)/(w*.5*focal);
                double rz=Math.Cos(pitch)*Math.Cos(yaw)-rx*Math.Sin(yaw);
                double sx=(rx*Math.Cos(yaw)+Math.Cos(pitch)*Math.Sin(yaw))/rz;
                int off=4*(67*(int)w+px);
                double ex=(1+focal*sx)*w*.5-.5,ey=67+w*.5*focal*Math.Sin(pitch)/rz;
                VisualCheck(Math.Abs(reference[off]-ex)<=1.001 && Math.Abs(reference[off+1]-ey)<=1.001,
                            "Camera projection failed on frame "+t);
            }
            SequenceCamera(yaw,pitch,focal,mw,mh);
            byte[] actual=RenderPass("WARP",scene,scene,scene,mask);
            for(int i=0;i<w*h;i++) {
                int k=4*i;
                if(scene[k+2]==255) {
                    if(actual[k+2]!=255 || actual[k]!=scene[k] || actual[k+1]!=scene[k+1]) frozen++;
                    lastValid[i]=false; continue;
                }
                if(actual[k+2]>100) leak++;
                // RG encodes pixel position. A clear 3x3 neighbourhood of
                // its rounded location contains the entire bilinear footprint.
                int x=reference[k],y=reference[k+1];bool valid=true;
                for(int j=Math.Max(0,y-1);j<=Math.Min((int)h-1,y+1);j++)
                    for(int l=Math.Max(0,x-1);l<=Math.Min((int)w-1,x+1);l++)
                        if(scene[(j*w+l)*4+2]==255) valid=false;
                if(valid) {
                    checkedPixels++;
                    int dx=actual[k]-x,dy=actual[k+1]-y;
                    int err=Math.Max(Math.Abs(dx),Math.Abs(dy));
                    if(lastValid[i]) maxJump=Math.Max(maxJump,Math.Abs(dx-previousError[i]));
                    previousError[i]=dx;
                    maxError=Math.Max(maxError,err);
                    if(err>0 || actual[k+2]!=reference[k+2]) { wrong++; if(t>=30 && t<35) trails++; }
                }
                lastValid[i]=valid;
            }
        }
        Console.WriteLine("64 frames: valid={0} mismatched={1} maxAxisPx={2} maxResidualJumpX={3} trails={4} blueLeaks={5} movedForeground={6}",
            checkedPixels,wrong,maxError,maxJump,trails,leak,frozen);
        if(!measure && (wrong+leak+frozen!=0 || checkedPixels<1000000)) throw new Exception("Sequence regression");
    }
}
