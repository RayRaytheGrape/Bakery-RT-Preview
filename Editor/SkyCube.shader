// Writes one face of a Sky Light's cubemap as linear color, in the layout the renderer expects.
Shader "Hidden/BakeryGlimPreview/SkyCube"
{
    Properties
    {
        _Cube ("Cubemap", Cube) = "black" {}
        _Radiance ("Linear color * intensity", Vector) = (1, 1, 1, 1)
        _Face ("Face", Float) = 0
        _UpperHalf ("Upper half only", Float) = 0
        _AxisX ("Sky Light right", Vector) = (1, 0, 0, 0)
        _AxisY ("Sky Light up", Vector) = (0, 1, 0, 0)
        _AxisZ ("Sky Light forward", Vector) = (0, 0, 1, 0)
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
            float4 _Radiance;
            float _Face;
            float _UpperHalf;
            float4 _AxisX;
            float4 _AxisY;
            float4 _AxisZ;

            float3 FaceDirection(float s, float t)
            {
                if (_Face < 0.5) return float3(1, -t, -s);
                if (_Face < 1.5) return float3(-1, -t, s);
                if (_Face < 2.5) return float3(s, 1, t);
                if (_Face < 3.5) return float3(s, -1, -t);
                if (_Face < 4.5) return float3(s, -t, 1);
                return float3(-s, -t, -1);
            }

            float4 frag(v2f_img i) : SV_Target
            {
                float2 st = i.uv * 2 - 1;
                float3 world = normalize(FaceDirection(st.x, st.y));
                float3 local = float3(dot(world, _AxisX.xyz), dot(world, _AxisY.xyz), dot(world, _AxisZ.xyz));
                float4 texel = texCUBElod(_Cube, float4(local, 0));
                float3 color = DecodeHDR(texel, _Cube_HDR);
                #ifdef UNITY_COLORSPACE_GAMMA
                color = GammaToLinearSpace(color);
                #endif
                return float4(max(color, 0) * _Radiance.rgb * (_UpperHalf > 0.5 && world.y < 0 ? 0 : 1), 1);
            }
            ENDCG
        }
    }
}
