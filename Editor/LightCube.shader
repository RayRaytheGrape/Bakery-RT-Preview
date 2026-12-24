// Folds a point light's cubemap into one square texture, the way LightMask.cs describes.
Shader "Hidden/BakeryGlimPreview/LightCube"
{
    Properties
    {
        _Cube ("Cubemap", Cube) = "white" {}
    }
    SubShader
    {
        Pass
        {
            ZTest Always
            ZWrite Off
            Cull Off

            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #pragma target 3.5
            #include "UnityCG.cginc"

            samplerCUBE _Cube;
            half4 _Cube_HDR;

            float4 frag(v2f_img i) : SV_Target
            {
                float2 p = i.uv * 2 - 1;
                float z = 1 - abs(p.x) - abs(p.y);
                float fold = max(-z, 0);
                p.x += p.x >= 0 ? -fold : fold;
                p.y += p.y >= 0 ? -fold : fold;
                float4 texel = texCUBElod(_Cube, float4(normalize(float3(-p.x, p.y, z)), 0));
                return float4(max(DecodeHDR(texel, _Cube_HDR), 0), 1);
            }
            ENDCG
        }
    }
}
