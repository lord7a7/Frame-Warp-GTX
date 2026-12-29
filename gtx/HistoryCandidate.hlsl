// Offline experiment only. Output alpha is validity, not HUD opacity.
// Caller supplies a single previous real HUD-free scene. For the test,
// geometry packs the independently dilated mask in R and linear depth in G.
// No history is written on the GPU. A miss retains the spatial result.
Texture2D<float4> previousScene : register(t0);
Texture2D<float4> currentGeometry : register(t1);
Texture2D<float4> previousGeometry : register(t2);
RWTexture2D<float4> candidate : register(u0);
cbuffer Projections : register(b0) { row_major float4x4 targetToPrevious; };
cbuffer State : register(b1) {
    uint2 size; uint currentID; uint historyID;
    float yawSin; float yawCos; uint reliable; uint maskID;
};

[numthreads(8,8,1)]
void main(uint3 id:SV_DispatchThreadID) {
    int2 p=int2(id.xy);
    if (any(id.xy>=size)) return;
    candidate[p]=0;
    if (reliable==0 || historyID==0xffffffff || currentID!=historyID+1 || maskID!=historyID) return;
    float2 here=currentGeometry[p].rg;
    if (here.x>0 || here.y<=0) return;
    float2 ray=(p+0.5)/size*float2(2,-2)+float2(-1,1);
    float z=yawCos-ray.x*yawSin;
    if (!(z>0)) return;
    float2 drawn=float2(ray.x*yawCos+yawSin,ray.y)/z;
    int2 q=int2(floor((drawn*float2(.5,-.5)+.5)*size));
    if (all(q>=0) && all(q<int2(size)) && currentGeometry[q].r==0) return;
    // Estimate depth only on the visible side. Never read the hidden
    // background's depth from the current weapon.
    int2 n=clamp(p+int2(yawSin>0?-1:1,0),0,int2(size)-1);
    float2 side=currentGeometry[n].rg;
    if (side.x>0 || abs(side.y-here.y)>.02) return;
    float4 old=mul(float4(ray,1,1),targetToPrevious);
    if (!all(isfinite(old)) || old.w<=1e-5) return;
    float2 xy=(old.xy/old.w*float2(.5,-.5)+.5)*size-.5;
    if (any(xy<0) || any(xy>=float2(size)-1)) return;
    int2 lo=int2(floor(xy));
    float2 f=frac(xy);
    float3 rgb=0;
    [unroll] for(int j=0;j<4;j++) {
        int2 offset=int2(j&1,j>>1);
        float2 geom=previousGeometry[lo+offset].rg;
        if (geom.x>0 || geom.y<=0 || abs(geom.y-here.y)>.02) return;
        float2 weight=lerp(1-f,f,float2(offset));
        rgb+=previousScene[lo+offset].rgb*weight.x*weight.y;
    }
    candidate[p]=float4(rgb,1);
}
