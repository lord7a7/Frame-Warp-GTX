// D3D11 timed chain. Same shader sources and resource formats as the SDR GTX
// path, including both presentation copies. Excludes CPU and D3D12 barriers.
using System;
using System.IO;
using System.Text;
using System.Runtime.InteropServices;
using Ptr=System.IntPtr;
class PassTest {
    public static int Main() {
        try {GpuTest.MeasureChain();return 0;}
        catch(Exception e) {Console.Error.WriteLine(e);return 1;}
    }
}
unsafe partial class GpuTest {
    class Surface {
        public Ptr texture,srv,uav;
        public Surface(uint width,uint height,uint format,byte[] data=null) {
            fixed(uint* desc=new uint[]{width,height,1,1,format,1,0,0,136,0,0})
            fixed(byte* p=data) {
                Initial init=new Initial{data=p,pitch=width*4};
                Check(Fn<Create>(dev,5)(dev,desc,p==null?null:&init,out texture));
            }
            Check(Fn<CreateView>(dev,7)(dev,texture,Ptr.Zero,out srv));
            Check(Fn<CreateView>(dev,8)(dev,texture,Ptr.Zero,out uav));
        }
    }
    class Pass {
        readonly SetCS setShader=Fn<SetCS>(ctx,69);
        readonly Set setBuffers=Fn<Set>(ctx,71),setViews=Fn<Set>(ctx,67);
        readonly SetUav setOutput=Fn<SetUav>(ctx,68);
        Ptr shader,cb;
        Surface target;
        Ptr[] sources=new Ptr[4],none=new Ptr[4];
        public Pass(string name,Ptr constants,Surface dest,params Surface[] inputs) {
            cb=constants; target=dest;
            for(int i=0;i<inputs.Length;i++) sources[i]=inputs[i].srv;
            if(name=="WARP") {shader=boundShader;return;}
            Ptr code,err;
            byte[] src=Encoding.ASCII.GetBytes(ShaderText(name));
            int hr=D3DCompile(src,(UIntPtr)src.Length,name,Ptr.Zero,Ptr.Zero,"main","cs_5_0",0,0,out code,out err);
            if(err!=Ptr.Zero) {Console.WriteLine(Marshal.PtrToStringAnsi(Fn<Blob>(err,3)(err)));Marshal.Release(err);}
            Check(hr);
            Check(Fn<CreateCS>(dev,18)(dev,Fn<Blob>(code,3)(code),Fn<Blob>(code,4)(code),Ptr.Zero,out shader));
            Marshal.Release(code);
        }
        public void Run(uint width=1920,uint height=1080,uint block=8) {
            Ptr b=cb,u=target.uav;
            setShader(ctx,shader,Ptr.Zero,0);
            setBuffers(ctx,0,1,&b);
            fixed(Ptr* src=sources) setViews(ctx,0,4,src);
            setOutput(ctx,0,1,&u,Ptr.Zero);
            dispatch(ctx,(width+block-1)/block,(height+block-1)/block,1);
            u=Ptr.Zero;
            setOutput(ctx,0,1,&u,Ptr.Zero);
            fixed(Ptr* zero=none) setViews(ctx,0,4,zero);
        }
    }
    public static void MeasureChain() {
        Start(@"gtx\warp.h");
        w=1920;h=1080;
        byte[] rgb=new byte[w*h*4],depth=new byte[1280*720*4];
        for(int i=0;i<w*h;i++) {rgb[i*4]=(byte)(i%w);rgb[i*4+1]=(byte)(i/w);rgb[i*4+3]=255;}
        Surface scene=new Surface(w,h,28,rgb);
        for(int y=60;y<240;y++) for(int x=1600;x<1850;x++) rgb[(y*w+x)*4+2]=255;
        Surface shown=new Surface(w,h,28,rgb),back=new Surface(w,h,28,rgb),color=new Surface(w,h,28);
        Surface cover=new Surface(w,h,28),apart=new Surface(w,h,28),clean=new Surface(w,h,28);
        Surface z=new Surface(1280,720,41,depth),mask=new Surface(1280,720,61),result=new Surface(w,h,28);
        Surface previousDepth=new Surface(1280,720,41,depth);
        Ptr threshold=Buffer(32);
        Pass m=new Pass("MASK",threshold,mask,z,previousDepth),c=new Pass("COVER",matrix,cover,color,scene);
        Ptr historyConfig=Buffer(80);
        fixed(float* zeros=new float[20]) Fn<Update>(ctx,48)(ctx,historyConfig,0,Ptr.Zero,zeros,0,0);
        Pass a=new Pass("APART",matrix,apart,scene,cover),u=new Pass("UNHUD",historyConfig,clean,color,apart);
        Pass real=new Pass("WARP",matrix,result,scene,color,cover,mask);
        Pass made=new Pass("WARP",matrix,result,clean,color,apart,mask);
        // Record individual timestamp pairs before reading any back. Waiting
        // between passes lets the card downclock in this standalone process.
        Ptr clock=Query(3);
        Ptr[] stamps=new Ptr[42];
        for(int i=0;i<stamps.Length;i++) stamps[i]=Query(2);
        Mark begin=Fn<Mark>(ctx,27),finish=Fn<Mark>(ctx,28);
        Copy copy=Fn<Copy>(ctx,47);
        foreach(string geometry in new[]{"weapon","columns","connected","diagonal"}) {
            Console.WriteLine("Depth scene "+geometry);
            fixed(byte* d=depth) {
                for(int i=0;i<1280*720;i++) {
                    int x=i%1280,y=i/1280;
                    float z0;
                    if(geometry=="weapon") z0=y>=360 && x>=512 && x<768?.8f:.1f;
                    else if(geometry=="columns") z0=x%80<10?.87f:.38f+(x%80)*.0011f;
                    else {
                        // Force the depth extension paths on repeated slopes
                        // and test a silhouette across many tile boundaries.
                        int along=(x+(geometry=="diagonal"?y/2:0))%256;
                        z0=(y%128<64 && along<212)?Math.Min(.84f,.321f+along*(.18f/106)):.077f;
                    }
                    ((float*)d)[i]=z0;
                }
                Fn<Update>(ctx,48)(ctx,z.texture,0,Ptr.Zero,d,1280*4,0);
                Fn<Update>(ctx,48)(ctx,previousDepth.texture,0,Ptr.Zero,d,1280*4,0);
            }
            foreach(int angle in new[]{3,9,18}) {
                Params(0,angle==3?30:angle==9?60:100,1280,720,true,(float)(angle*Math.PI/180));
                fixed(uint* cfg=new uint[]{w,h,1280,720,0,3,0,0})
                    Fn<Update>(ctx,48)(ctx,settings,0,Ptr.Zero,cfg,0,0);
                foreach(string mode in new[]{"real","real+cache","generated"}) {
                    fixed(float* maskParams=new float[]{.5f,1,mode=="generated"?6f:3f,mode=="generated"?1f:0f,1280,720,.3f,12})
                        Fn<Update>(ctx,48)(ctx,threshold,0,Ptr.Zero,maskParams,0,0);
                    double[] ms=new double[41];
                    begin(ctx,clock);
                    for(int j=-16;j<ms.Length;j++) {
                        if(j>=0) finish(ctx,stamps[j]);
                        copy(ctx,color.texture,shown.texture);
                        m.Run(1280,720,16);
                        if(mode=="generated") {u.Run();made.Run();}
                        else { c.Run(); if(mode=="real+cache") a.Run();real.Run(); }
                        copy(ctx,back.texture,result.texture);
                    }
                    finish(ctx,stamps[ms.Length]);finish(ctx,clock);
                    Clock freq;ulong t0,t1;
                    Wait(clock,&freq,(uint)sizeof(Clock));Wait(stamps[0],&t0,8);
                    for(int j=0;j<ms.Length;j++) {
                        Wait(stamps[j+1],&t1,8);
                        if(freq.disjoint!=0 || freq.hz==0 || t1<=t0) throw new Exception("Invalid chain timestamps");
                        ms[j]=(t1-t0)*1000.0/freq.hz;
                        t0=t1;
                    }
                    Array.Sort(ms);
                    Console.WriteLine("{0} deg diagonal {1}: median {2:F4} p95 {3:F4} ms",angle,mode,ms[20],ms[38]);
                }
            }
        }
    }
}
