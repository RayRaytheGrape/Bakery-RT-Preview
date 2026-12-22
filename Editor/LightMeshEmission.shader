// Emission for Bakery Light Meshes. Glim only draws the META pass, nothing renders this on screen.
Shader "Hidden/BakeryGlimPreview/LightMesh"
{
    Properties
    {
        _MainTex ("Texture", 2D) = "white" {}
        _Radiance ("Linear color * intensity", Vector) = (1, 1, 1, 1)
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" }

        Pass
        {
            Name "META"
            Tags { "LightMode"="Meta" }
            Cull Off

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            #include "UnityMetaPass.cginc"

            sampler2D _MainTex;
            float4 _Radiance;

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            v2f vert(appdata_full v)
            {
                v2f o;
                o.pos = UnityMetaVertexPosition(v.vertex, v.texcoord1.xy, v.texcoord2.xy, unity_LightmapST, unity_DynamicLightmapST);
                o.uv = v.texcoord.xy;
                return o;
            }

            float4 frag(v2f i) : SV_Target
            {
                // y is set for the emission atlas. Light Meshes don't reflect light, so albedo is black.
                if (unity_MetaFragmentControl.y)
                {
                    return float4(tex2D(_MainTex, i.uv).rgb * _Radiance.rgb, 1);
                }
                return float4(0, 0, 0, 1);
            }
            ENDCG
        }
    }
}
