// D3D12 x64 hardware test. One queue, one submitted command list at a time.
// Use the exact shader, sampler, constants and descriptor order in gtx/backend.cpp.
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using Ptr = System.IntPtr;

unsafe partial class GpuTest
{
#if NATIVE_GTX
    [DllImport("GtxNativeTest.dll")] static extern int PrepareWarp(Ptr device);
    [DllImport("GtxNativeTest.dll")] static extern int RecordWarp(Ptr list,Ptr* input,Ptr output,Ptr camera);
    [DllImport("GtxNativeTest.dll")] static extern void Aim(float* result,float radians);
    [DllImport("GtxNativeTest.dll")] static extern void FinishWarp();
#endif
    const int Width=1920, Height=1080, MW=1280, MH=720;
    const uint RGBA=28, R8=61, CopySrc=0x800, CopyDst=0x400, ReadCS=64, WriteCS=8;
    const int Stride=4*Width, ImageBytes=Stride*Height;
    // Both 7680- and 1280-byte rows satisfy D3D12's 256-byte row pitch alignment.
    [StructLayout(LayoutKind.Sequential)]
    struct Mem { public uint type,cpu,pool,creation,visible; }
    [StructLayout(LayoutKind.Sequential)]
    struct Resource {
        public uint dimension;
        public ulong alignment,width;
        public uint height;
        public ushort depth,mips;
        public uint format,samples,quality,layout,flags;
    }
    [StructLayout(LayoutKind.Explicit,Size=48)]
    struct Location {
        [FieldOffset(0)] public Ptr res;
        [FieldOffset(8)] public uint type;
        [FieldOffset(16)] public ulong offset;
        [FieldOffset(24)] public uint format;
        [FieldOffset(28)] public uint width;
        [FieldOffset(32)] public uint height;
        [FieldOffset(36)] public uint depth;
        [FieldOffset(40)] public uint pitch;
    }
    struct Transition { public uint type,flags; public Ptr res; public uint sub,before,after; }
    delegate int NewObject(Ptr d, uint* desc, ref Guid id, out Ptr obj);
    delegate int NewAllocator(Ptr d, uint type, ref Guid id, out Ptr obj);
    delegate int NewList(Ptr d,uint node,uint type,Ptr alloc,Ptr state,ref Guid id,out Ptr obj);
    delegate int NewFence(Ptr d,ulong initial,uint flags,ref Guid id,out Ptr obj);
    delegate int Commit(Ptr d,Mem* mem,uint flags,Resource* desc,uint state,Ptr clear,ref Guid id,out Ptr obj);
    delegate int LockResource(Ptr r,uint sub,ulong* read,out Ptr memory);
    delegate void UnlockResource(Ptr r,uint sub,ulong* written);
    delegate void MakeSRV(Ptr d,Ptr r,Ptr desc,ulong handle);
    delegate void MakeUAV(Ptr d,Ptr r,Ptr counter,Ptr desc,ulong handle);
    delegate uint GetStep(Ptr d,uint kind);
    // Descriptor handle getters return a struct by value (hidden result pointer on Windows x64).
    delegate Ptr GetHandle(Ptr heap,out ulong handle);
    delegate ulong Get64(Ptr r);
    delegate void MovePixels(Ptr l,Location* dst,uint x,uint y,uint z,Location* src,Ptr box);
    delegate void Barrier(Ptr l,uint count,Transition* b);
    delegate void SetArray(Ptr l,uint n,Ptr* items);
    delegate void RootAddress(Ptr l,uint slot,ulong address);
    delegate void RootWords(Ptr l,uint slot,uint n,uint* data,uint at);
    delegate int CloseList(Ptr l);
    delegate int SignalQueue(Ptr q,Ptr f,ulong value);
    delegate int GetHz(Ptr q,out ulong freq);
    delegate void Timestamp(Ptr l,Ptr pool,uint type,uint index);
    delegate void ResolveTimes(Ptr l,Ptr pool,uint type,uint start,uint count,Ptr dst,ulong offset);

    static Ptr MakeObject(Ptr d,int slot,string iid,params uint[] desc) {
        Ptr obj; Guid id=new Guid(iid);
        fixed(uint* data=desc) Check(Fn<NewObject>(d,slot)(d,data,ref id,out obj));
        return obj;
    }
    static Ptr Allocate(Ptr d,uint heap,ulong size,uint state,uint height=1,uint format=0) {
        bool texture=format!=0;
        Mem mem=new Mem {type=heap,creation=1,visible=1};
        Resource r=new Resource {dimension=texture?3u:1u,width=size,height=height,depth=1,mips=1,
            format=format,samples=1,layout=texture?0u:1u,flags=state==WriteCS?4u:0u};
        Guid id=new Guid("696442be-a72e-4059-bc79-5b5c98040fad");
        Ptr p;
        Check(Fn<Commit>(d,27)(d,&mem,0,&r,state,Ptr.Zero,ref id,out p));
        return p;
    }
    static Ptr Map12(Ptr r,bool upload) {
        Ptr p;
        ulong* empty=stackalloc ulong[2]; empty[0]=empty[1]=0;
        Check(Fn<LockResource>(r,8)(r,0,upload?empty:null,out p)); return p;
    }
    static void Unmap12(Ptr r,bool upload) {
        ulong* empty=stackalloc ulong[2]; empty[0]=empty[1]=0;
        Fn<UnlockResource>(r,9)(r,0,upload?null:empty);
    }
    static void TransitionTo(Ptr l,Ptr tex,uint before,uint after) {
        Transition t=new Transition {res=tex,sub=uint.MaxValue,before=before,after=after};
        Fn<Barrier>(l,26)(l,1,&t);
    }
    static void Transfer(Ptr l,Ptr buffer,Ptr tex,bool upload,bool isMask,ulong offset) {
        Location image=new Location {res=tex};
        Location packed=new Location {res=buffer,type=1,offset=offset,format=isMask?R8:RGBA,
            width=(uint)(isMask?MW:Width),height=(uint)(isMask?MH:Height),depth=1,pitch=(uint)(isMask?MW:Stride)};
        if(upload) Fn<MovePixels>(l,16)(l,&image,0,0,0,&packed,Ptr.Zero);
        else Fn<MovePixels>(l,16)(l,&packed,0,0,0,&image,Ptr.Zero);
    }
    static Ptr Record(Ptr d,Ptr alloc,Ptr pso) {
        Guid id=new Guid("5b160d0f-ac1b-4185-8ba8-b3ae42a5a455");
        Ptr l; Check(Fn<NewList>(d,12)(d,0,0,alloc,pso,ref id,out l)); return l;
    }
    static void Submit(Ptr queue,Ptr list,Ptr fence,ulong seq) {
        Fn<SetArray>(queue,10)(queue,1,&list);
        Check(Fn<SignalQueue>(queue,14)(queue,fence,seq));
        Get64 completed=Fn<Get64>(fence,8);
        Stopwatch timeout=Stopwatch.StartNew();
        for(;;) {
            ulong val=completed(fence);
            if(val==ulong.MaxValue) throw new Exception("Device removed during D3D12 test");
            if(val>=seq) return;
            if(timeout.ElapsedMilliseconds>5000) throw new TimeoutException("GPU fence timeout");
            System.Threading.Thread.Sleep(1);
        }
    }
    static void Require(bool ok,string message) { if(!ok) throw new Exception(message); }
    // A 90-degree horizontal FOV, a stationary white beacon, a red HUD tile,
    // and a green masked foreground element. Blue tracks scene displacement.
    static byte[][] Pattern() {
        byte[] scene=new byte[ImageBytes],hud=new byte[ImageBytes],mask=new byte[MW*MH];
        for(int y=0;y<Height;y++) for(int x=0;x<Width;x++) {
            int i=y*Stride+4*x;
            scene[i]=(byte)(x>=Width/2-5 && x<Width/2+5 ? 255 : 0);
            scene[i+2]=(byte)(x%240); scene[i+3]=255;
        }
        byte[] composite=(byte[])scene.Clone();
        for(int y=32;y<96;y++) for(int x=32;x<96;x++) {
            int i=y*Stride+4*x;
            composite[i]=255; composite[i+2]=0; hud[i+3]=255;
        }
        for(int y=600;y<680;y++) for(int x=600;x<680;x++) mask[y*MW+x]=255;
        for(int y=900;y<1020;y++) for(int x=900;x<1020;x++) {
            int i=y*Stride+4*x; scene[i+1]=composite[i+1]=255;
        }
        return new byte[][] {scene,composite,hud,mask};
    }
    static double Beacon(byte[] pixels) {
        long sum=0,weighted=0;
        for(int x=0;x<Width;x++) {
            int intensity=pixels[(Height/2)*Stride+x*4];
            sum+=intensity; weighted+=(2*x+1-Width)*intensity;
        }
        Require(sum>0,"Beacon disappeared");
        return weighted/(2.0*sum);
    }
    static void CompareD3D12(Ptr d,Ptr root,Ptr pso) {
        Require(sizeof(Resource)==56 && sizeof(Transition)==32 && sizeof(Location)==48,"ABI mismatch");
        Ptr queue=MakeObject(d,8,"0ec870a6-5d7e-4c22-8cfc-5baae07616ed",0,0,0,0);
        Ptr heap=MakeObject(d,14,"8efb471d-616c-4f49-90f7-127bb763fa51",0,5,1,0);
        Ptr queries=MakeObject(d,39,"0d9658ae-ed45-469e-a61d-970ec583cab4",1,2,0);
        Guid id=new Guid("6102dee4-af59-4b09-b999-b44d73f09b24");
        Ptr alloc,fence;
        Check(Fn<NewAllocator>(d,9)(d,0,ref id,out alloc));
        id=new Guid("0a753dcf-c4d8-4b91-adf6-be5a60d95a76");
        Check(Fn<NewFence>(d,36)(d,0,0,ref id,out fence));
        ulong cpu,gpu,hz;
        Fn<GetHandle>(heap,9)(heap,out cpu);
        Fn<GetHandle>(heap,10)(heap,out gpu);
        uint step=Fn<GetStep>(d,15)(d,0);
        Check(Fn<GetHz>(queue,16)(queue,out hz));
        Require(cpu!=0 && gpu!=0 && step!=0 && hz!=0,"Unexpected D3D12 descriptor or timestamp info");
        Ptr upload=Allocate(d,2,3*ImageBytes+MW*MH,0xac3);
        Ptr readback=Allocate(d,3,2*ImageBytes+16,CopyDst);
        Ptr camera=Allocate(d,2,256,0xac3);
        Ptr[] sources=new Ptr[4];
        Ptr target=Allocate(d,1,Width,WriteCS,Height,RGBA);
        byte[][] pixels=Pattern();
        Ptr write=Map12(upload,true);
        for(int i=0;i<4;i++) Marshal.Copy(pixels[i],0,write+i*ImageBytes,pixels[i].Length);
        Unmap12(upload,true);
        Ptr init=Record(d,alloc,Ptr.Zero);
        for(int i=0;i<4;i++) {
            sources[i]=Allocate(d,1,(ulong)(i==3?MW:Width),CopyDst,(uint)(i==3?MH:Height),i==3?R8:RGBA);
            Transfer(init,upload,sources[i],true,i==3,(ulong)(i*ImageBytes));
            TransitionTo(init,sources[i],CopyDst,ReadCS | CopySrc);
            Fn<MakeSRV>(d,18)(d,sources[i],Ptr.Zero,cpu);
            cpu+=step;
        }
        Fn<MakeUAV>(d,19)(d,target,Ptr.Zero,Ptr.Zero,cpu);
        // Preserve the unmodified composite as the warp-off reference.
        Transfer(init,readback,sources[1],false,false,0);
        Check(Fn<CloseList>(init,9)(init));
        Submit(queue,init,fence,1);
        byte[] off=new byte[ImageBytes],on=new byte[ImageBytes];
        Ptr read=Map12(readback,false);
        Marshal.Copy(read,off,0,ImageBytes);
        Unmap12(readback,false);
        for(int i=0;i<ImageBytes;i++) Require(off[i]==pixels[1][i],"Warp-off copy differs");
        Console.WriteLine("PASS: D3D12 upload and 1080p reference readback.");
        Ptr list=Record(d,alloc,pso);
        Timestamp stamp=Fn<Timestamp>(list,53);
#if NATIVE_GTX
        Require(PrepareWarp(d)==1,"C++ init failed");
        stamp(list,queries,2,0);
        fixed(Ptr* input=sources) Require(RecordWarp(list,input,target,camera)==1,"C++ evaluate failed");
#else
        Fn<SetArray>(list,28)(list,1,&heap);
        Fn<Mark>(list,29)(list,root);
        Fn<RootAddress>(list,31)(list,0,gpu);
        Fn<RootAddress>(list,37)(list,1,Fn<Get64>(camera,11)(camera));
        fixed(uint* words=new uint[] {Width,Height,MW,MH,0,1})
            Fn<RootWords>(list,35)(list,2,6,words,0);
        stamp(list,queries,2,0);
        Fn<Run>(list,14)(list,Width/8,Height/8,1);
#endif
        TransitionTo(list,target,WriteCS,CopySrc);
        stamp(list,queries,2,1);
        Transfer(list,readback,target,false,false,ImageBytes);
        TransitionTo(list,target,CopySrc,WriteCS);
        Fn<ResolveTimes>(list,54)(list,queries,2,0,2,readback,2*ImageBytes);
        Check(Fn<CloseList>(list,9)(list));
        // Late input changes after recording the list, before execution.
        // One camera sample per completed submission, never modify a buffer in flight.
        double[] degrees={0,3,-3,2,-2,1.5,-1.5};
        var times=new List<double>();
        for(int i=0;i<35;i++) {
            double angle=degrees[i%degrees.Length]*Math.PI/180.0;
            write=Map12(camera,true);
#if NATIVE_GTX
            Aim((float*)write,(float)angle);
#else
            float c=(float)Math.Cos(angle),s=(float)Math.Sin(angle);
            float[] m={c,0,0,-s, 0,1,0,0, 0,0,1,0, s,0,0,c};
            Marshal.Copy(m,0,write,m.Length);
#endif
            Unmap12(camera,true);
            Submit(queue,list,fence,(ulong)i+2);
            read=Map12(readback,false);
            long t0=Marshal.ReadInt64(read,2*ImageBytes),t1=Marshal.ReadInt64(read,2*ImageBytes+8);
            if(i<degrees.Length) Marshal.Copy(read+ImageBytes,on,0,ImageBytes);
            Unmap12(readback,false);
            Require(t1>t0,"Invalid D3D12 timestamps");
            if(i>=degrees.Length) { times.Add((t1-t0)*1000.0/hz); continue; }
            double ideal=-Width/2*Math.Tan(angle),measured=Beacon(on);
            Require(Math.Abs(measured-ideal)<0.15,"Incorrect direction or distance");
            for(int y=0;y<Height;y++) for(int x=0;x<Width;x++) {
                if(angle!=0 && !(x>=32 && x<96 && y>=32 && y<96)
                    && !(x>=900 && x<1020 && y>=900 && y<1020)) continue;
                int at=y*Stride+4*x;
                for(int j=at;j<at+4;j++) Require(off[j]==on[j],"HUD, mask or identity mismatch");
            }
            Console.WriteLine("Yaw {0,5:F1} deg | target error OFF {1,6:F2} px | ON {2:F3} px",
                degrees[i],Math.Abs(Beacon(off)-ideal),Math.Abs(measured-ideal));
        }
        times.Sort();
        Console.WriteLine("PASS: D3D12 rotation, HUD, mask and late matrix update.");
#if NATIVE_GTX
        FinishWarp();
        Console.WriteLine("PASS: C++ Latewarp::init, evaluate, buildMatrixBuffer and releaseFeature.");
#endif
        Console.WriteLine("D3D12 1080p HUD + mask: median {0:F3} ms, p95 {1:F3} ms ({2} GPU samples).",
            (times[13]+times[14])/2,times[26],times.Count);
        Console.WriteLine("GPU dispatch + output transition only. No game or display latency measured.");
        foreach(Ptr item in new Ptr[]{list,init,alloc,heap,queries,upload,readback,camera,target,fence,queue})
            Marshal.Release(item);
        foreach(Ptr item in sources) Marshal.Release(item);
    }
}
