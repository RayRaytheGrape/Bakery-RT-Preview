// Multiplies the Scene view by the exposure value, after Glim's image is drawn.
Shader "Hidden/BakeryGlimPreview/Exposure"
{
    Properties
    {
        _Exposure ("Exposure", Float) = 1
    }
    SubShader
    {
        Tags { "RenderType"="Overlay" "IgnoreProjector"="True" }

        Pass
        {
            ZTest Always
            ZWrite Off
            Cull Off
            Blend DstColor Zero

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            float _Exposure;

            float4 vert(float4 vertex : POSITION) : SV_POSITION
            {
                return float4(vertex.xy, 0.5, 1);
            }

            float4 frag() : SV_Target
            {
                float e = _Exposure;
                #ifdef UNITY_COLORSPACE_GAMMA
                e = pow(max(e, 0), 1.0 / 2.2);
                #endif
                return float4(e, e, e, 1);
            }
            ENDCG
        }
    }
}
