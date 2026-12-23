cbuffer Frame : register(b0) {
    row_major float4x4 ViewProjection;
    float4 AnchorBlend, Crop, SceneUv, Style, DepthAndUv, Tint;
}
Texture2D<float4> Image : register(t0);
SamplerState Clamped : register(s0);
struct MeshOut { float4 Pos : SV_Position; float Opacity : TEXCOORD0; };
MeshOut MeshVS(float3 from : POSITION0, float3 to : POSITION1, float opacity : OPACITY) {
    MeshOut o;
    float3 world = lerp(from, to, AnchorBlend.w) + AnchorBlend.xyz;
    o.Pos = mul(float4(world, 1), ViewProjection);
    o.Pos.xy = o.Pos.xy * Crop.xy + o.Pos.w * Crop.zw;
    o.Opacity = opacity;
    return o;
}
float4 MeshPS(MeshOut i) : SV_Target {
    float visibility = 1;
    if (Style.y != 0) {
        uint w, h;
        Image.GetDimensions(w, h);
        int2 pixel = clamp(int2((SceneUv.xy + i.Pos.xy * SceneUv.zw) * float2(w, h)), int2(0,0), int2(w,h) - 1);
        float scene = Image.Load(int3(pixel, 0)).r;
        // SV_Position.w is clip w itself here, not 1 / w. (Taken for that, 4 mm of room came to many centimetres a few metres
        // off: the hand showed through whatever was that near in front of it.) Work directly in normalized depth.
        float2 nearer = float2(i.Pos.z, 1) + DepthAndUv.xy / i.Pos.w;
        float tolerance = 0.0000001;
        if (nearer.y > 0.00001)
            tolerance = max(tolerance, (nearer.x / nearer.y - i.Pos.z) * Style.z);
        float separation = (i.Pos.z - scene) * Style.z;
        visibility = smoothstep(-tolerance, tolerance * 0.25, separation);
        if (visibility <= 0.001) discard;
    }
    // (an elbow's band: how far along the arm, -1 to 1 - faded here, so a sleeve of a few big triangles fades as smoothly)
    float opacity = Style.w > 0 ? smoothstep(0, 1, (1 - abs(i.Opacity)) * Style.w) : saturate(i.Opacity);
    return float4(Tint.rgb, opacity * Style.x * visibility);
}
struct ScreenOut { float4 Pos : SV_Position; float2 Uv : TEXCOORD0; };
ScreenOut CompositeVS(uint id : SV_VertexID) {
    ScreenOut o;
    o.Uv = float2((id << 1) & 2, id & 2);
    o.Pos = float4(o.Uv * float2(2,-2) + float2(-1,1), 0, 1);
    o.Uv *= DepthAndUv.zw;
    return o;
}
float4 CompositePS(ScreenOut i) : SV_Target {
    return Image.Sample(Clamped, i.Uv);
}
// The ghost posed here: its mesh stays on the card, only its bones come each frame (three rows each, from the rest pose to
// the world round the anchor). A point where a triangle was cut at the wrist lies between two of the mesh's points: both
// are posed, then met part way - as the processor does it.
cbuffer Bones : register(b1) { float4 Bone[768]; }
struct SkinIn {
    float3 RestA : POSITION0; uint4 BonesA0 : BLENDINDICES0; uint4 BonesA1 : BLENDINDICES1; float4 WeightsA0 : BLENDWEIGHT0; float4 WeightsA1 : BLENDWEIGHT1;
    float3 RestB : POSITION1; uint4 BonesB0 : BLENDINDICES2; uint4 BonesB1 : BLENDINDICES3; float4 WeightsB0 : BLENDWEIGHT2; float4 WeightsB1 : BLENDWEIGHT3;
    float2 CutOpacity : TEXCOORD0;
};
float3 Posed(float3 rest, uint4 b0, uint4 b1, float4 w0, float4 w1) {
    float4 at = float4(rest, 1);
    float3 sum = 0;
    [unroll] for (int i = 0; i < 4; i++) {
        uint a = b0[i] * 3, b = b1[i] * 3;
        sum += float3(dot(Bone[a], at), dot(Bone[a + 1], at), dot(Bone[a + 2], at)) * w0[i];
        sum += float3(dot(Bone[b], at), dot(Bone[b + 1], at), dot(Bone[b + 2], at)) * w1[i];
    }
    return sum;
}
MeshOut SkinVS(SkinIn v) {
    MeshOut o;
    float3 world = lerp(Posed(v.RestA, v.BonesA0, v.BonesA1, v.WeightsA0, v.WeightsA1),
        Posed(v.RestB, v.BonesB0, v.BonesB1, v.WeightsB0, v.WeightsB1), v.CutOpacity.x) + AnchorBlend.xyz;
    o.Pos = mul(float4(world, 1), ViewProjection);
    o.Pos.xy = o.Pos.xy * Crop.xy + o.Pos.w * Crop.zw;
    o.Opacity = v.CutOpacity.y;
    return o;
}
