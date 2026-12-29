using System;
using Ptr=System.IntPtr;
class LayerTest {
    public static int Main() {
        try {GpuTest.CheckLayers();return 0;}
        catch(Exception e) {Console.Error.WriteLine(e);return 1;}
    }
}
unsafe partial class GpuTest {
    public static void CheckLayers() {
        Start(@"gtx\warp.h");
        // Non-multiples of 8 stress partial groups and halo clamping.
        w=197;h=93;
        Random rng=new Random(11);
        byte[] depth=new byte[w*h],baseScene=new byte[w*h*4],coverage=new byte[w*h*4];
        for(int i=0;i<depth.Length;i++) {
            depth[i]=(byte)(rng.Next(32)==0?255:0);
            coverage[4*i+3]=(byte)(rng.Next(24)==0?rng.Next(256):0);
        }
        foreach(int radius in new[]{3,6}) foreach(int inv in new[]{0,1}) {
            byte[] z=(byte[])depth.Clone();
            if(inv==0) for(int i=0;i<z.Length;i++) z[i]=(byte)(255-z[i]);
            float[] config=new float[16];config[0]=.5f;config[1]=inv;config[2]=radius;
            fixed(float* m=config) Fn<Update>(ctx,48)(ctx,matrix,0,Ptr.Zero,m,0,0);
            byte[] mask=RenderPass("MASK",z),hist=RenderPass("APART",baseScene,coverage);
            for(int y=0;y<h;y++) for(int x=0;x<w;x++) {
                int i=(int)(y*w+x),rim=0,held=0;
                for(int dy=-radius;dy<=radius;dy++) for(int dx=-radius;dx<=radius;dx++) {
                    if(dx*dx+dy*dy>radius*radius) continue;
                    int p=ClampI(y+dy,0,(int)h-1)*(int)w+ClampI(x+dx,0,(int)w-1);
                    held=Math.Max(held,depth[p]);if(dx*dx+dy*dy<=9) rim=Math.Max(rim,coverage[4*p+3]);
                }
                double a=Math.Max(0,Math.Min(1,(rim/255.0-.1)/.45));
                double expected=Math.Max(coverage[4*i+3],255*.12*a*a*(3-2*a));
                VisualCheck(held==mask[i] && Math.Abs(expected-hist[4*i+3])<=1,"Tile boundary mismatch "+i);
            }
        }
        Console.WriteLine("PASS: 197x93 normal/reversed depth matches 3 and 6 px discs, coverage matches 3 px disc.");
        Ptr constants=Buffer(80);
        Fn<Set>(ctx,71)(ctx,0,1,&constants);
        foreach(int shift in new[]{0,1,2,3,4,8,16,32,-32}) {
            byte[] prior=new byte[w*h*4],made=new byte[prior.Length];
            for(int y=0;y<h;y++) for(int x=0;x<w;x++) {
                int i=(int)((y*w+x)*4);
                bool glyph=x>=92 && x<96;
                prior[i]=(byte)x;prior[i+1]=(byte)(x%11==0?200:20);
                prior[i+3]=(byte)(glyph?255:0);
                int next=ClampI(x+shift,0,(int)w-1);
                made[i]=(byte)(glyph?250:next);made[i+1]=(byte)(glyph?0:next%11==0?200:20);
                made[i+2]=(byte)(glyph?255:0);made[i+3]=255;
            }
            float[] camera={1,0,0,0,0,1,0,0,0,0,1,0,2f*shift/w,0,0,1,0,1,0,0};
            fixed(float* data=camera) Fn<Update>(ctx,48)(ctx,constants,0,Ptr.Zero,data,0,0);
            byte[] clean=RenderPass("UNHUD",made,prior);
            for(int x=0;x<w;x++) {
                int i=(int)((32*w+x)*4);
                int next=ClampI(x+shift,0,(int)w-1);
                VisualCheck(Math.Abs(clean[i]-next)<=1 && Math.Abs(clean[i+1]-(next%11==0?200:20))<=1 && clean[i+2]==0,
                            "Moving background under fixed HUD failed at "+x+" shift "+shift);
            }
        }
        Console.WriteLine("PASS: screen-fixed HUD over moving grid, camera offsets 0,1,2,3,4,8,16,32,-32 px (experimental).");
        // Measure the limits of the default screen-space fringe separately
        // from the experimental camera test. A world marker can outrun it.
        fixed(float* zeros=new float[20]) Fn<Update>(ctx,48)(ctx,constants,0,Ptr.Zero,zeros,0,0);
        foreach(int shift in new[]{0,1,2,3,4,8,16,32}) {
            byte[] old=new byte[w*h*4],now=new byte[old.Length],mask=new byte[old.Length];
            for(int y=0;y<h;y++) for(int x=0;x<w;x++) {
                int i=(int)((y*w+x)*4);
                old[i]=(byte)x; now[i]=(byte)Math.Min(255,x+shift);
                old[i+1]=(byte)(x%13*18); now[i+1]=(byte)((x+shift)%13*18);
                if(x>=60 && x<64) mask[i+3]=255;
                if(x>=60+shift && x<64+shift) now[i+2]=255;
                // Fading translucent panel, stationary in screen coordinates.
                if(x>=140 && x<165) {
                    mask[i+3]=(byte)(128-shift*3);
                    now[i+2]=(byte)(128-shift*3);
                }
            }
            byte[] history=RenderPass("APART",old,mask);
            byte[] recovered=RenderPass("UNHUD",now,history);
            int residual=0;
            for(int x=0;x<w;x++) {
                int i=(int)((32*w+x)*4);
                if(x>=60+shift && x<64+shift && recovered[i+2]>0) residual++;
                if(x>=140 && x<165) VisualCheck(recovered[i+2]==0,"Translucent panel leaked");
                if(x<50) VisualCheck(recovered[i+1]==now[i+1],"Lost generated detail");
            }
            if(shift<=3) VisualCheck(residual==0,"Marker escaped within the 3 px fringe");
            Console.WriteLine("Default offset {0}: remaining marker columns {1}/4, cached panel background error {2} px",shift,residual,
                              Math.Abs(recovered[150*4]-now[150*4]));
        }
    }
}
