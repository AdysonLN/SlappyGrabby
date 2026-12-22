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
        // SV_Position.w is reciprocal clip w. Work directly in normalized depth.
        float2 nearer = float2(i.Pos.z, 1) + DepthAndUv.xy * i.Pos.w;
        float tolerance = 0.0000001;
        if (nearer.y > 0.00001 * i.Pos.w)
            tolerance = max(tolerance, (nearer.x / nearer.y - i.Pos.z) * Style.z);
        float separation = (i.Pos.z - scene) * Style.z;
        visibility = smoothstep(-tolerance, tolerance * 0.25, separation);
        if (visibility <= 0.001) discard;
    }
    return float4(Tint.rgb, saturate(i.Opacity) * Style.x * visibility);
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
