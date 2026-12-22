// Emission for Bakery Light Meshes, and a stand-in for materials that have no META pass. Only the META pass is drawn, nothing renders this on screen.
Shader "Hidden/BakeryGlimPreview/LightMesh"
{
    Properties
    {
        _AlbedoTex ("Albedo texture", 2D) = "white" {}
        _Albedo ("Linear albedo", Vector) = (0, 0, 0, 1)
        _EmitTex ("Emission texture", 2D) = "white" {}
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

            sampler2D _AlbedoTex;
            float4 _AlbedoTex_ST;
            float4 _Albedo;
            sampler2D _EmitTex;
            float4 _EmitTex_ST;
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
                // y is set for the emission atlas
                if (unity_MetaFragmentControl.y)
                {
                    return float4(tex2D(_EmitTex, i.uv * _EmitTex_ST.xy + _EmitTex_ST.zw).rgb * _Radiance.rgb, 1);
                }
                // black for Light Meshes, they don't reflect light
                return float4(tex2D(_AlbedoTex, i.uv * _AlbedoTex_ST.xy + _AlbedoTex_ST.zw).rgb * _Albedo.rgb, 1);
            }
            ENDCG
        }
    }
}
