using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace BakeryGlimPreview
{
    /// <summary>
    /// Stands in for Bakery Light Meshes that use a Mesh Renderer. Glim gets an emissive copy, and the
    /// original is switched off so it isn't counted twice. Only exists while Bake.Start runs.
    /// </summary>
    internal sealed class LightMeshProxies : IDisposable
    {
        const string ShaderPath = "Packages/com.community.bakery-glim-preview/Editor/LightMeshEmission.shader";

        readonly List<Object> _created = new List<Object>();
        readonly List<MeshRenderer> _disabled = new List<MeshRenderer>();

        public LightMeshProxies(List<MonoBehaviour> bakeryLights, float emissiveBoost)
        {
            // Glim's boost applies to every emissive surface, Bakery's leaves Light Meshes alone
            float scale = emissiveBoost > 0f ? 1f / emissiveBoost : 1f;
            try
            {
                foreach (var light in bakeryLights)
                {
                    if (BakeryReader.Kind(light) == BakeryReader.LightMesh && !BakeryReader.AreaLight(light))
                    {
                        Add(light, scale);
                    }
                }
            }
            catch
            {
                // a constructor that throws never reaches the using block
                Dispose();
                throw;
            }
        }

        void Add(MonoBehaviour light, float scale)
        {
            var renderer = light.GetComponent<MeshRenderer>();
            var filter = light.GetComponent<MeshFilter>();
            var mesh = filter ? filter.sharedMesh : null;
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(ShaderPath);
            if (!renderer || !mesh || !shader)
            {
                BakeryReader.Note("'" + light.name + "' has no mesh or area light, so it isn't previewed.");
                return;
            }

            // Glim draws the emission through the lightmap UVs
            if (!mesh.HasVertexAttribute(VertexAttribute.TexCoord1))
            {
                if (!mesh.HasVertexAttribute(VertexAttribute.TexCoord0))
                {
                    BakeryReader.Note("The Light Mesh '" + light.name + "' has no UVs, so it isn't previewed.");
                    return;
                }
                mesh = Object.Instantiate(mesh);
                _created.Add(mesh);
                mesh.uv2 = mesh.uv;
            }

            var material = new Material(shader);
            _created.Add(material);
            var color = BakeryReader.Color(light, "color").linear * BakeryReader.Float(light, "intensity", 1f) * scale;
            material.SetVector("_Radiance", new Vector4(color.r, color.g, color.b, 1f));
            var texture = BakeryReader.OptionalTexture(light, "texture");
            if (texture)
            {
                material.SetTexture("_MainTex", texture);
            }
            material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.BakedEmissive;

            var go = new GameObject(LightProxy.ObjectName);
            _created.Add(go);
            go.transform.SetPositionAndRotation(light.transform.position, light.transform.rotation);
            go.transform.localScale = light.transform.lossyScale;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;

            var copy = go.AddComponent<MeshRenderer>();
            var materials = new Material[Mathf.Max(1, mesh.subMeshCount)];
            for (int i = 0; i < materials.Length; i++)
            {
                materials[i] = material;
            }
            copy.sharedMaterials = materials;
            GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.ContributeGI);
            copy.receiveGI = ReceiveGI.Lightmaps;

            if (renderer.enabled)
            {
                _disabled.Add(renderer);
                renderer.enabled = false;
            }
        }

        public void Dispose()
        {
            foreach (var r in _disabled)
            {
                if (r)
                {
                    r.enabled = true;
                }
            }
            for (int i = _created.Count - 1; i >= 0; i--)
            {
                if (_created[i])
                {
                    Object.DestroyImmediate(_created[i]);
                }
            }
        }
    }
}
