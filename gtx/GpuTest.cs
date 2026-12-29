// No SDK or external packages. Build x64 with Windows' .NET Framework csc.
// Use only hardware D3D11, which can execute the add-on's exact cs_5_0 shader.
using System;
using System.IO;
using System.Text;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Ptr = System.IntPtr;

unsafe partial class GpuTest
{
    [DllImport("dxgi.dll")] static extern int CreateDXGIFactory1(ref Guid id, out Ptr factory);
    [DllImport("d3d11.dll")] static extern int D3D11CreateDevice(Ptr adapter, uint driver, Ptr sw,
        uint flags, Ptr levels, uint count, uint sdk, out Ptr dev, out uint level, out Ptr ctx);
    [DllImport("d3dcompiler_47.dll", CharSet=CharSet.Ansi)] static extern int D3DCompile(
        byte[] src, UIntPtr length, string name, Ptr defines, Ptr include, string entry, string target,
        uint flags, uint flags2, out Ptr code, out Ptr errors);

    delegate int EnumAdapter(Ptr f, uint index, out Ptr adapter);
    delegate int Desc(Ptr a, void* desc);
    delegate Ptr Blob(Ptr b);
    delegate int Create(Ptr d, void* desc, void* data, out Ptr obj);
    delegate int CreateView(Ptr d, Ptr resource, Ptr desc, out Ptr obj);
    delegate int CreateState(Ptr d, void* desc, out Ptr obj);
    delegate int CreateCS(Ptr d, Ptr code, Ptr size, Ptr linkage, out Ptr shader);
    delegate void SetCS(Ptr c, Ptr shader, Ptr classes, uint count);
    delegate void Set(Ptr c, uint slot, uint count, Ptr* objects);
    delegate void SetUav(Ptr c, uint slot, uint count, Ptr* views, Ptr counts);
    delegate void Run(Ptr c, uint x, uint y, uint z);
    delegate void Update(Ptr c, Ptr dst, uint index, Ptr box, void* src, uint row, uint slice);
    delegate void Copy(Ptr c, Ptr dst, Ptr src);
    delegate int Map(Ptr c, Ptr resource, uint index, uint mode, uint flags, Mapped* result);
    delegate void Unmap(Ptr c, Ptr resource, uint index);
    delegate void Mark(Ptr c, Ptr query);
    delegate int Read(Ptr c, Ptr query, void* data, uint size, uint flags);
    struct Mapped { public byte* data; public uint pitch, slice; }
    struct Initial { public void* data; public uint pitch, slice; }
    struct Clock { public ulong hz; public int disjoint, pad; }
    static T Fn<T>(Ptr self, int slot) where T : class {
        Ptr entry = Marshal.ReadIntPtr(Marshal.ReadIntPtr(self), slot * Ptr.Size);
        return (T)(object)Marshal.GetDelegateForFunctionPointer(entry, typeof(T));
    }
    static void Check(int hr) { if (hr < 0) Marshal.ThrowExceptionForHR(hr); }
    static Ptr dev, ctx, output, staging, matrix, settings;
    static Run dispatch;
    static uint w, h;
    static void Start(string shaderPath) {
        Guid iid = new Guid("770aae78-f26f-4dba-a829-253c83d1b387");
        Ptr factory, adapter;
        Check(CreateDXGIFactory1(ref iid, out factory));
        byte* desc = stackalloc byte[512];
        for (uint i = 0; ; ++i) {
            if (Fn<EnumAdapter>(factory,12)(factory,i,out adapter) < 0)
                throw new Exception("No NVIDIA GTX 1650 adapter found. No software fallback.");
            Check(Fn<Desc>(adapter,10)(adapter,desc));
            string name = new string((char*)desc);
            if (name.Contains("GTX 1650") && *(uint*)(desc+256)==0x10de) {
                Console.WriteLine("Hardware: " + name);
                break;
            }
            Marshal.Release(adapter);
        }
        uint level;
        Check(D3D11CreateDevice(adapter,0,Ptr.Zero,0,Ptr.Zero,0,7,out dev,out level,out ctx));
        Console.WriteLine("D3D11 feature level 0x{0:X}",level);
        if (level < 0xb000) throw new Exception("Shader model 5 unavailable");
        LoadShader(shaderPath, adapter, true);
        uint* sampler = stackalloc uint[13];
        for(int i=0;i<13;i++) sampler[i]=0;
        sampler[0]=0x14; sampler[1]=sampler[2]=sampler[3]=3; // linear min/mag, point mip, clamp
        sampler[5]=sampler[6]=1;
        Ptr state;
        Check(Fn<CreateState>(dev,23)(dev,sampler,out state));
        Fn<Set>(ctx,70)(ctx,0,1,&state);
        Ptr* cb = stackalloc Ptr[2];
        cb[0]=matrix=Buffer(64);
        cb[1]=settings=Buffer(32);
        Fn<Set>(ctx,71)(ctx,0,2,cb);
        dispatch=Fn<Run>(ctx,41);
    }
    static Ptr boundShader;
    // Compile and bind another warp.h on the existing device (StressTest).
    static void LoadShader(string shaderPath) { LoadShader(shaderPath,Ptr.Zero,false); }
    static void LoadShader(string shaderPath, Ptr adapter, bool checkPipeline) {
        string source = File.ReadAllText(shaderPath);
        int start = source.IndexOf("R\"HLSL(") + 7;
        byte[] bytes = Encoding.ASCII.GetBytes(source.Substring(start,source.IndexOf(")HLSL\"")-start));
        Ptr blob, err, cs;
        int hr = D3DCompile(bytes,(UIntPtr)bytes.Length,"warp.h",Ptr.Zero,Ptr.Zero,"main","cs_5_0",0,0,out blob,out err);
        if (err != Ptr.Zero) Console.WriteLine(Marshal.PtrToStringAnsi(Fn<Blob>(err,3)(err)));
        Check(hr);
        if (checkPipeline) CheckD3D12(adapter,blob);
        Check(Fn<CreateCS>(dev,18)(dev,Fn<Blob>(blob,3)(blob),Fn<Blob>(blob,4)(blob),Ptr.Zero,out cs));
        Marshal.Release(blob);
        if (boundShader != Ptr.Zero) Marshal.Release(boundShader);
        boundShader=cs;
        Fn<SetCS>(ctx,69)(ctx,cs,Ptr.Zero,0);
    }
    static Ptr Buffer(uint n) {
        Ptr b;
        fixed(uint* desc=new uint[] {n,0,4,0,0,0})
        Check(Fn<Create>(dev,3)(dev,desc,null,out b));
        return b;
    }
    static Ptr Texture(uint x,uint y,uint bind,byte[] pixels,bool single=false) {
        Ptr t;
        fixed(uint* desc=new uint[] {x,y,1,1,single?61u:28u,1,0,bind==0?3u:0u,bind,bind==0?0x20000u:0u,0})
        fixed(byte* p=pixels) {
            Initial init = new Initial { data=p,pitch=single?x:x*4 };
            Check(Fn<Create>(dev,5)(dev,desc,p==null?null:&init,out t));
        }
        return t;
    }
    static Ptr Input(uint x,uint y,byte[] pixels,bool single=false) {
        Ptr t=Texture(x,y,8,pixels,single), srv;
        Check(Fn<CreateView>(dev,7)(dev,t,Ptr.Zero,out srv));
        Marshal.Release(t);
        return srv;
    }
    static void Setup(uint width,uint height,uint mw,uint mh) {
        w=width; h=height;
        byte[] scene=new byte[w*h*4], hud=new byte[scene.Length], mask=new byte[mw*mh];
        for(uint y=0;y<h;y++) for(uint x=0;x<w;x++) {
            uint i=(y*w+x)*4;
            scene[i]=(byte)x; scene[i+1]=(byte)y; scene[i+2]=80; scene[i+3]=255;
        }
        byte[] composite=(byte[])scene.Clone();
        composite[4*(w+1)]=234; hud[4*(w+1)+3]=255;
        composite[4*(w+2)]=88; hud[4*(w+2)+3]=128;
        mask[(mh/2)*mw+mw/2]=255;
        Ptr* views=stackalloc Ptr[4];
        views[0]=Input(w,h,scene); views[1]=Input(w,h,composite);
        views[2]=Input(w,h,hud); views[3]=Input(mw,mh,mask,true);
        Fn<Set>(ctx,67)(ctx,0,4,views);
        output=Texture(w,h,128,null);
        staging=Texture(w,h,0,null);
        Ptr uav;
        Check(Fn<CreateView>(dev,8)(dev,output,Ptr.Zero,out uav));
        Fn<SetUav>(ctx,68)(ctx,0,1,&uav,Ptr.Zero);
    }
    static void Params(float dx,float dy,uint mw,uint mh,bool hud,float yaw) {
        float c=(float)Math.Cos(yaw),s=(float)Math.Sin(yaw);
        fixed(float* m=new float[] {c,0,0,-s, 0,1,0,0, 0,0,1,0, s+2*dx/w,-2*dy/h,0,c})
        Fn<Update>(ctx,48)(ctx,matrix,0,Ptr.Zero,m,0,0);
        fixed(uint* cfg=new uint[] {w,h,mw,mh,0,hud?1u:0u,0,0})
        Fn<Update>(ctx,48)(ctx,settings,0,Ptr.Zero,cfg,0,0);
    }
    static void Execute() { dispatch(ctx,(w+7)/8,(h+7)/8,1); }
    static void Verify(float dx,float dy,bool layers,float yaw) {
        Params(dx,dy,layers?w:0,layers?h:0,layers,yaw);
        Execute();
        Fn<Copy>(ctx,47)(ctx,staging,output);
        Mapped read;
        Check(Fn<Map>(ctx,14)(ctx,staging,0,1,0,&read));
        double s=Math.Sin(yaw), c=Math.Cos(yaw);
        for(int y=0;y<h;y++) for(int x=0;x<w;x++) {
            double u=2*(x+.5)/w-1,v=1-2*(y+.5)/h;
            double a=Math.Min(w-1,Math.Max(0,((u*c+s+2*dx/w)/(c-s*u)+1)*w/2-.5));
            double b=Math.Min(h-1,Math.Max(0,(1-(v-2*dy/h)/(c-s*u))*h/2-.5));
            if(layers) {
                if(x==w/2 && y==h/2) {a=x;b=y;}
                // The isolated one-pixel hole lies on a linear XY ramp. Its
                // two-sided interpolation is the projected coordinate. Every
                // unobstructed ray must also retain its exact position, even
                // when it crosses the mask on its way to the requested point.
                if(y==1 && x==1) {a=234;b=y;}
                if(y==1 && x==2) {a=88+(a-x)*127/255;b=y+(b-y)*127/255;}
            }
            byte* p=read.data+y*read.pitch+x*4;
            // Hardware UNORM filtering may quantize an interpolated byte before storage.
            double tolerance = yaw == 0 && !layers && dx == (int)dx ? 0.001 : 1.001;
            if(Math.Abs(a-p[0])>tolerance || Math.Abs(b-p[1])>tolerance || p[2]!=80 || p[3]!=255)
                throw new Exception(String.Format("Pixel {0},{1}: expected {2:F2},{3:F2},80,255 got {4},{5},{6},{7}",x,y,a,b,p[0],p[1],p[2],p[3]));
        }
        Fn<Unmap>(ctx,15)(ctx,staging,0);
    }
    static Ptr Query(uint kind) {
        Ptr q;
        fixed(uint* desc=new uint[] {kind,0})
        Check(Fn<CreateState>(dev,24)(dev,desc,out q));
        return q;
    }
    static void Wait(Ptr q,void* data,uint bytes) {
        Stopwatch time=Stopwatch.StartNew();
        Read read=Fn<Read>(ctx,29);
        int hr;
        while((hr=read(ctx,q,data,bytes,0))==1) {
            if(time.ElapsedMilliseconds>5000) throw new TimeoutException();
            System.Threading.Thread.Sleep(1);
        }
        Check(hr);
    }
    static void Time(bool layers) {
        Params(0,0,layers?1280u:0,layers?720u:0,layers,0.02f);
        Ptr clock=Query(3), start=Query(2), end=Query(2);
        Mark begin=Fn<Mark>(ctx,27), finish=Fn<Mark>(ctx,28);
        for(int i=0;i<24;i++) Execute();
        double[] ms=new double[11];
        for(int i=0;i<ms.Length;i++) {
            begin(ctx,clock); finish(ctx,start);
            for(int j=0;j<24;j++) Execute();
            finish(ctx,end); finish(ctx,clock);
            Clock freq; ulong t0,t1;
            Wait(clock,&freq,(uint)sizeof(Clock)); Wait(start,&t0,8); Wait(end,&t1,8);
            if(freq.disjoint!=0 || freq.hz==0 || t1<=t0) throw new Exception("Invalid GPU timestamps");
            ms[i]=(t1-t0)*1000.0/freq.hz/24;
        }
        Array.Sort(ms);
        Console.WriteLine("1080p {0}: median {1:F3} ms per dispatch (range {2:F3} to {3:F3} ms)",
            layers?"HUD + 720p mask":"scene only",ms[5],ms[0],ms[10]);
    }
    static int Main(string[] args) {
        try {
            Start(args[0]);
            Setup(127,73,127,73);
            Verify(0,0,false,0); Verify(5,-3,false,0); Verify(-3.25f,2.25f,false,0);
            Verify(0,0,false,0.12f); Verify(0,0,false,-0.10f); Verify(6,2,true,0);
            Console.WriteLine("PASS: identity, shifts, subpixel sampling, yaw both ways, edges, HUD and mask.");
            Setup(1920,1080,1280,720);
            Time(false); Time(true);
            return 0;
        } catch(Exception e) {Console.Error.WriteLine(e); return 1;}
    }
}
