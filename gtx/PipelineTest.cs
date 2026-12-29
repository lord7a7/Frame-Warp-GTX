// Check the D3D12 pipeline layout independently of ReShade and the game.
using System;
using System.Runtime.InteropServices;
using Ptr = System.IntPtr;

unsafe partial class GpuTest
{
    [DllImport("d3d12.dll")] static extern int D3D12CreateDevice(Ptr adapter, uint level, ref Guid id, out Ptr device);
    [DllImport("d3d12.dll")] static extern int D3D12SerializeRootSignature(ref RootDesc desc, uint version, out Ptr blob, out Ptr errors);
    delegate int CreateRoot(Ptr device, uint node, Ptr bytes, Ptr size, ref Guid id, out Ptr root);
    delegate int CreatePipeline(Ptr device, ref PipelineDesc desc, ref Guid id, out Ptr pipeline);
    struct Range { public uint kind, count, register, space, offset; }
    [StructLayout(LayoutKind.Explicit,Size=32)]
    struct Parameter {
        [FieldOffset(0)] public uint kind;
        [FieldOffset(8)] public uint countOrRegister;
        [FieldOffset(16)] public Range* ranges;
        [FieldOffset(16)] public uint words;
        [FieldOffset(24)] public uint visibility;
    }
    struct Sampler {
        public uint filter,u,v,w;
        public float bias;
        public uint anisotropy,compare,border;
        public float minLod,maxLod;
        public uint register,space,visibility;
    }
    struct RootDesc {
        public uint count;
        public Parameter* parameters;
        public uint samplerCount;
        public Sampler* samplers;
        public uint flags;
    }
    struct PipelineDesc {
        public Ptr signature,code,length;
        public uint node;
        public Ptr cached,cacheLength;
        public uint flags;
    }
    static void CheckD3D12(Ptr adapter, Ptr shader) {
        Guid deviceId=new Guid("189819f1-1db6-4b57-be54-1821339b85f7");
        Guid rootId=new Guid("c54a6b66-72df-4ee8-8be5-a946a1429214");
        Guid pipelineId=new Guid("765a30f3-f624-4c6f-a828-ace948622445");
        Ptr device, blob, errors, root, pipeline;
        Check(D3D12CreateDevice(adapter,0xb000,ref deviceId,out device));
        Range* ranges=stackalloc Range[2];
        ranges[0]=new Range {kind=0,count=4};
        ranges[1]=new Range {kind=1,count=1,offset=4};
        Parameter* p=stackalloc Parameter[3];
        p[0]=new Parameter {kind=0,countOrRegister=2,ranges=ranges};
        p[1]=new Parameter {kind=2,countOrRegister=0};
        p[2]=new Parameter {kind=1,countOrRegister=1,words=6};
        Sampler sample=new Sampler {filter=0x14,u=3,v=3,w=3,anisotropy=1,compare=1};
        RootDesc desc=new RootDesc {count=3,parameters=p,samplerCount=1,samplers=&sample};
        int hr=D3D12SerializeRootSignature(ref desc,1,out blob,out errors);
        if(errors!=Ptr.Zero) Console.WriteLine(Marshal.PtrToStringAnsi(Fn<Blob>(errors,3)(errors)));
        Check(hr);
        Check(Fn<CreateRoot>(device,16)(device,0,Fn<Blob>(blob,3)(blob),Fn<Blob>(blob,4)(blob),ref rootId,out root));
        PipelineDesc state=new PipelineDesc {
            signature=root,code=Fn<Blob>(shader,3)(shader),length=Fn<Blob>(shader,4)(shader),
            node=0,cached=Ptr.Zero,cacheLength=Ptr.Zero,flags=0
        };
        Check(Fn<CreatePipeline>(device,11)(device,ref state,ref pipelineId,out pipeline));
        Console.WriteLine("PASS: D3D12 root signature and compute pipeline creation.");
#if WARP_AB
        CompareD3D12(device,root,pipeline);
#endif
        Marshal.Release(pipeline);
        Marshal.Release(root);
        Marshal.Release(blob);
        Marshal.Release(device);
    }
}
