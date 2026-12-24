// Alpha handling and terrain sampling follow Glim's (z3y, MIT license). See ThirdParty/README.md
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace BakeryGlimPreview
{
    /// <summary>
    /// Copies the static geometry out of the scene. Lightmap UVs, renderers and materials are only read:
    /// the preview has its own atlas layout, which exists nowhere but in the copy.
    /// </summary>
    internal sealed class SceneExport : IDisposable
    {
        const int MinPageSize = 1024;
        const int Padding = 4;
        const int MinTile = 8;
        const float MaxEmptySpace = 16f;
        const int TerrainPageSize = 1024;
        const int TerrainCells = 256;

        /// <summary>One renderer, with where its materials go in the atlas.</summary>
        public sealed class Item
        {
            public Renderer renderer;
            public Mesh mesh;
            public Matrix4x4 matrix;
            public Material[] materials;
            public Material[] captured; // the same, except for stand-ins
            public bool noShadows;
            public bool lightMesh;
            public Rect uvBounds;
            public Vector2 extent; // meters
            public int page;
            public Vector4 atlasST;
        }

        readonly List<MonoBehaviour> _lights;
        readonly float _emissiveBoost;
        readonly bool _dither;
        readonly AtlasBudget _budget;
        readonly Parts _show;
        readonly Dictionary<Material, Material> _standIns = new Dictionary<Material, Material>();
        readonly List<Item> _items = new List<Item>();
        readonly List<Object> _temporary = new List<Object>();
        readonly Dictionary<Mesh, Mesh> _prepared = new Dictionary<Mesh, Mesh>();
        readonly Dictionary<Texture, int> _alphaIndices = new Dictionary<Texture, int>();

        public SceneExport(List<MonoBehaviour> bakeryLights, float emissiveBoost, bool ditherTransparency, AtlasBudget budget, Parts show)
        {
            _lights = bakeryLights;
            _emissiveBoost = emissiveBoost;
            _dither = ditherTransparency;
            _budget = budget;
            _show = show;
        }

        public void Write(SceneData result)
        {
            CollectItems();
            int pageSize;
            int pages = AssignAtlas(_items, _budget, out pageSize);

            using (var capture = new MaterialCapture())
            {
                for (int i = 0; i < pages; i++)
                {
                    int page = i;
                    result.pages.Add(capture.Capture(_items.FindAll(item => item.page == page), pageSize, _show));
                }

                foreach (var item in _items)
                {
                    AddMeshes(item, result);
                }

                foreach (var terrain in FindTerrains())
                {
                    AddTerrain(terrain, capture, result);
                }
            }

            if (result.meshes.Count == 0)
            {
                throw new PreviewException("There's nothing to show. Mark your objects as Contribute GI (static) first, like for a Bakery bake.");
            }
        }

        public void Dispose()
        {
            foreach (var o in _temporary)
            {
                if (o)
                {
                    Object.DestroyImmediate(o);
                }
            }
            _temporary.Clear();
        }

        /// <summary>The renderers Bakery would bake: static, enabled, and only the first level of each LOD Group.</summary>
        public static List<MeshRenderer> FindRenderers()
        {
            var result = new List<MeshRenderer>();
            var skipped = new HashSet<Renderer>();
            var roots = BakeryReader.Roots();

            foreach (var root in roots)
            {
                foreach (var group in root.GetComponentsInChildren<LODGroup>(false))
                {
                    var levels = group.GetLODs();
                    for (int i = 1; i < levels.Length; i++)
                    {
                        foreach (var r in levels[i].renderers)
                        {
                            if (r && Array.IndexOf(levels[0].renderers, r) < 0)
                            {
                                skipped.Add(r);
                            }
                        }
                    }
                }
            }

            foreach (var root in roots)
            {
                foreach (var r in root.GetComponentsInChildren<MeshRenderer>(false))
                {
                    if (r.enabled && IsStatic(r.gameObject) && !skipped.Contains(r))
                    {
                        result.Add(r);
                    }
                }
            }
            return result;
        }

        public static List<Terrain> FindTerrains()
        {
            var result = new List<Terrain>();
            foreach (var root in BakeryReader.Roots())
            {
                foreach (var t in root.GetComponentsInChildren<Terrain>(false))
                {
                    if (t.enabled && t.terrainData && IsStatic(t.gameObject))
                    {
                        result.Add(t);
                    }
                }
            }
            return result;
        }

        static bool IsStatic(GameObject go)
        {
            return GameObjectUtility.AreStaticEditorFlagsSet(go, StaticEditorFlags.ContributeGI);
        }

        void CollectItems()
        {
            var lightMeshes = new HashSet<Renderer>();
            foreach (var light in _lights)
            {
                if (BakeryReader.Kind(light) != BakeryReader.LightMesh || BakeryReader.AreaLight(light))
                {
                    continue;
                }

                var renderer = light.GetComponent<MeshRenderer>();
                if (!renderer || !AddItem(renderer, LightMeshMaterial(light)))
                {
                    BakeryReader.Note("'" + light.name + "' has no mesh or area light, so it isn't previewed.");
                    continue;
                }
                lightMeshes.Add(renderer);
                _items[_items.Count - 1].lightMesh = true;
                if (!BakeryReader.OptionalBool(light, "selfShadow", true))
                {
                    _items[_items.Count - 1].noShadows = true;
                }
            }

            foreach (var renderer in FindRenderers())
            {
                if (!lightMeshes.Contains(renderer))
                {
                    AddItem(renderer, null);
                }
            }
            NoteUnbakedGlow(lightMeshes);
        }

        /// <summary>Bakery only bakes light from some glowing objects. Says which ones are left out, and why.</summary>
        static void NoteUnbakedGlow(HashSet<Renderer> lightMeshes)
        {
            var notBaked = new List<string>();
            var notStatic = new List<string>();
            var noShadows = new List<string>();
            foreach (var root in BakeryReader.Roots())
            {
                foreach (var r in root.GetComponentsInChildren<MeshRenderer>(false))
                {
                    if (!r.enabled || lightMeshes.Contains(r))
                    {
                        continue;
                    }
                    foreach (var material in r.sharedMaterials)
                    {
                        if (!material || !Glows(material))
                        {
                            continue;
                        }
                        if (!IsStatic(r.gameObject))
                        {
                            AddOnce(notStatic, r.name);
                        }
                        else if (!MaterialCapture.IsEmissive(material))
                        {
                            AddOnce(notBaked, material.name);
                        }
                        else if (r.shadowCastingMode == ShadowCastingMode.Off)
                        {
                            AddOnce(noShadows, r.name);
                        }
                    }
                }
            }

            if (notBaked.Count > 0)
            {
                BakeryReader.Note("These materials glow, but Bakery won't bake light from them until their emission's Global Illumination is set to Baked: " + Names(notBaked));
            }
            if (notStatic.Count > 0)
            {
                BakeryReader.Note("These objects glow, but Bakery won't bake light from them until they're marked Contribute GI (static): " + Names(notStatic));
            }
            if (noShadows.Count > 0)
            {
                BakeryReader.Note("These objects glow, but Bakery needs Cast Shadows turned on to bake light from them: " + Names(noShadows));
            }
        }

        static void AddOnce(List<string> names, string name)
        {
            if (!names.Contains(name))
            {
                names.Add(name);
            }
        }

        static string Names(List<string> names)
        {
            const int shown = 5;
            return names.Count <= shown
                ? string.Join(", ", names.ToArray())
                : string.Join(", ", names.GetRange(0, shown).ToArray()) + " and " + (names.Count - shown) + " more";
        }

        /// <summary>Whether a material has its emission turned on, for the common ways shaders do that.</summary>
        static bool Glows(Material material)
        {
            if (!material.HasProperty("_EmissionColor") || material.GetColor("_EmissionColor").maxColorComponent <= 0f)
            {
                return false;
            }
            return material.IsKeywordEnabled("_EMISSION") || IsOn(material, "_EnableEmission") || IsOn(material, "_UseEmission");
        }

        static bool IsOn(Material material, string property)
        {
            return material.HasProperty(property) && material.GetFloat(property) > 0f;
        }

        /// <summary>A Light Mesh emits its Bakery color, whatever its own material looks like.</summary>
        Material LightMeshMaterial(MonoBehaviour light)
        {
            // The boost applies to every emissive surface, but Bakery's leaves Light Meshes alone
            float scale = _emissiveBoost > 0f ? 1f / _emissiveBoost : 1f;
            var color = BakeryReader.Color(light, "color").linear * (BakeryReader.Float(light, "intensity", 1f) * scale);

            var material = NewMaterial();
            material.SetVector("_Radiance", new Vector4(color.r, color.g, color.b, 1f));
            var texture = BakeryReader.OptionalTexture(light, "texture");
            if (texture)
            {
                material.SetTexture("_EmitTex", texture);
            }
            material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.BakedEmissive;
            return material;
        }

        Material NewMaterial()
        {
            var shader = Shader.Find("Hidden/BakeryGlimPreview/LightMesh");
            if (!shader)
            {
                throw new PreviewException("A shader is missing from this package. Try installing it again.");
            }
            var material = new Material(shader);
            _temporary.Add(material);
            return material;
        }

        /// <summary>What Bakery's manual says it assumes for materials without a META pass.</summary>
        Material Capturable(Material material)
        {
            if (!material || MaterialCapture.MetaPass(material) >= 0)
            {
                return material;
            }

            Material standIn;
            if (_standIns.TryGetValue(material, out standIn))
            {
                return standIn;
            }

            standIn = NewMaterial();
            _standIns.Add(material, standIn);
            standIn.globalIlluminationFlags = material.globalIlluminationFlags;

            var albedo = Color.white;
            if (!CopyTexture(material, "_MainTex", standIn, "_AlbedoTex") &&
                !CopyTexture(material, "_BaseColorMap", standIn, "_AlbedoTex") &&
                material.HasProperty("_Color"))
            {
                albedo = material.GetColor("_Color").linear;
            }
            standIn.SetVector("_Albedo", new Vector4(albedo.r, albedo.g, albedo.b, 1f));

            CopyTexture(material, "_EmissionMap", standIn, "_EmitTex");
            var emission = material.HasProperty("_EmissionColor") ? material.GetColor("_EmissionColor") : Color.black;
            standIn.SetVector("_Radiance", new Vector4(emission.r, emission.g, emission.b, 1f));
            return standIn;
        }

        static bool CopyTexture(Material from, string source, Material to, string target)
        {
            var texture = from.HasProperty(source) ? from.GetTexture(source) : null;
            if (!texture)
            {
                return false;
            }
            to.SetTexture(target, texture);
            to.SetTextureScale(target, from.GetTextureScale(source));
            to.SetTextureOffset(target, from.GetTextureOffset(source));
            return true;
        }

        bool AddItem(MeshRenderer renderer, Material replacement)
        {
            var filter = renderer.GetComponent<MeshFilter>();
            var source = filter ? filter.sharedMesh : null;
            if (!source || source.vertexCount == 0)
            {
                return false;
            }

            var mesh = Prepare(source);
            var materials = renderer.sharedMaterials;
            if (replacement)
            {
                materials = new Material[Mathf.Max(1, mesh.subMeshCount)];
                for (int i = 0; i < materials.Length; i++)
                {
                    materials[i] = replacement;
                }
            }

            var uvs = GetUVs(mesh, 1);
            var item = new Item
            {
                renderer = renderer,
                mesh = mesh,
                matrix = renderer.transform.localToWorldMatrix,
                materials = materials,
                captured = Array.ConvertAll(materials, m => Capturable(m)),
                noShadows = renderer.shadowCastingMode == ShadowCastingMode.Off,
                uvBounds = Bounds(uvs),
            };
            item.extent = Extent(mesh, item.matrix, uvs, item.uvBounds);
            _items.Add(item);
            return true;
        }

        /// <summary>The mesh itself, or a temporary copy if it has no normals or no unique UVs.</summary>
        Mesh Prepare(Mesh source)
        {
            Mesh mesh;
            if (_prepared.TryGetValue(source, out mesh))
            {
                return mesh;
            }

            bool hasNormals = source.HasVertexAttribute(VertexAttribute.Normal);
            bool hasUV2 = source.HasVertexAttribute(VertexAttribute.TexCoord1);
            mesh = source;
            if (!hasNormals || !hasUV2)
            {
                mesh = Object.Instantiate(source);
                mesh.hideFlags = HideFlags.HideAndDontSave;
                _temporary.Add(mesh);

                if (!hasNormals)
                {
                    mesh.RecalculateNormals();
                }
                if (!hasUV2)
                {
                    var uvs = GetUVs(source, 0);
                    var bounds = Bounds(uvs);
                    bool tiled = bounds.xMin < -0.01f || bounds.yMin < -0.01f || bounds.xMax > 1.01f || bounds.yMax > 1.01f;
                    if (uvs.Count == 0 || tiled)
                    {
                        Unwrapping.GenerateSecondaryUVSet(mesh);
                    }
                    if (!mesh.HasVertexAttribute(VertexAttribute.TexCoord1))
                    {
                        mesh.uv2 = uvs.Count == mesh.vertexCount ? uvs.ToArray() : new Vector2[mesh.vertexCount];
                    }
                }
            }
            _prepared.Add(source, mesh);
            return mesh;
        }

        static List<Vector2> GetUVs(Mesh mesh, int channel)
        {
            var uvs = new List<Vector2>();
            mesh.GetUVs(channel, uvs);
            return uvs;
        }

        static Rect Bounds(List<Vector2> uvs)
        {
            if (uvs.Count == 0)
            {
                return new Rect(0f, 0f, 1f, 1f);
            }

            float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
            foreach (var uv in uvs)
            {
                minX = Mathf.Min(minX, uv.x);
                minY = Mathf.Min(minY, uv.y);
                maxX = Mathf.Max(maxX, uv.x);
                maxY = Mathf.Max(maxY, uv.y);
            }
            return new Rect(minX, minY, maxX - minX, maxY - minY);
        }

        /// <summary>
        /// How many meters the UV bounds span in each direction. Going by this instead of the surface area keeps
        /// long walls and badly packed UVs as sharp as everything else.
        /// </summary>
        static Vector2 Extent(Mesh mesh, Matrix4x4 matrix, List<Vector2> uvs, Rect bounds)
        {
            var vertices = new List<Vector3>();
            mesh.GetVertices(vertices);
            float area = 0f;
            float mapped = 0f;
            float alongU = 0f;
            float alongV = 0f;
            for (int s = 0; s < mesh.subMeshCount; s++)
            {
                var indices = Triangles(mesh, s);
                for (int i = 0; indices != null && i + 2 < indices.Count; i += 3)
                {
                    int a = indices[i];
                    int b = indices[i + 1];
                    int c = indices[i + 2];
                    var ab = matrix.MultiplyVector(vertices[b] - vertices[a]);
                    var ac = matrix.MultiplyVector(vertices[c] - vertices[a]);
                    float triangle = Vector3.Cross(ab, ac).magnitude * 0.5f;
                    area += triangle;

                    float u1 = uvs[b].x - uvs[a].x;
                    float v1 = uvs[b].y - uvs[a].y;
                    float u2 = uvs[c].x - uvs[a].x;
                    float v2 = uvs[c].y - uvs[a].y;
                    float determinant = u1 * v2 - v1 * u2;
                    if (Mathf.Abs(determinant) < 1e-12f)
                    {
                        continue;
                    }
                    mapped += triangle;
                    alongU += triangle * ((ab * v2 - ac * v1) * (1f / determinant)).magnitude;
                    alongV += triangle * ((ac * u1 - ab * u2) * (1f / determinant)).magnitude;
                }
            }

            if (mapped <= 0f)
            {
                float side = Mathf.Sqrt(area);
                return new Vector2(side, side);
            }

            float width = alongU / mapped * bounds.width;
            float height = alongV / mapped * bounds.height;

            // UVs that are nearly empty shouldn't take the space of everything else
            float limit = area * MaxEmptySpace;
            float shrink = width * height > limit ? Mathf.Sqrt(limit / (width * height)) : 1f;
            return new Vector2(width * shrink, height * shrink);
        }

        /// <summary>Gives every item its own rectangle, as detailed as fits. Returns the number of pages.</summary>
        internal static int AssignAtlas(List<Item> items, AtlasBudget budget, out int pageSize)
        {
            pageSize = budget.pageSize;
            if (items.Count == 0)
            {
                return 0;
            }

            var order = new List<Item>(items);
            order.Sort((a, b) => b.extent.y.CompareTo(a.extent.y));

            // small scenes don't need the big pages
            float longest = 0f;
            foreach (var item in items)
            {
                longest = Mathf.Max(longest, Mathf.Max(item.extent.x, item.extent.y));
            }
            for (int size = MinPageSize; size < budget.pageSize; size *= 2)
            {
                if (longest * budget.texelsPerUnit <= size - Padding && TryAssign(order, budget.texelsPerUnit, size, 1) > 0)
                {
                    pageSize = size;
                    return 1;
                }
            }

            for (float density = budget.texelsPerUnit; density > 0.01f; density *= 0.9f)
            {
                int pages = TryAssign(order, density, budget.pageSize, budget.maxPages);
                if (pages > 0)
                {
                    return pages;
                }
            }
            throw new PreviewException("This scene has too many static objects to preview.");
        }

        static int TryAssign(List<Item> order, float density, int pageSize, int maxPages)
        {
            int page = 0;
            int x = 0;
            int y = 0;
            int rowHeight = 0;
            foreach (var item in order)
            {
                int width = Mathf.Clamp(Mathf.CeilToInt(item.extent.x * density), MinTile, pageSize - Padding);
                int height = Mathf.Clamp(Mathf.CeilToInt(item.extent.y * density), MinTile, pageSize - Padding);

                if (x + width + Padding > pageSize)
                {
                    x = 0;
                    y += rowHeight;
                    rowHeight = 0;
                }
                if (y + height + Padding > pageSize)
                {
                    if (++page >= maxPages)
                    {
                        return 0;
                    }
                    x = 0;
                    y = 0;
                    rowHeight = 0;
                }

                float scaleX = (float)width / pageSize / Mathf.Max(item.uvBounds.width, 1e-6f);
                float scaleY = (float)height / pageSize / Mathf.Max(item.uvBounds.height, 1e-6f);
                item.page = page;
                item.atlasST = new Vector4(scaleX, scaleY,
                    (x + Padding * 0.5f) / pageSize - item.uvBounds.x * scaleX,
                    (y + Padding * 0.5f) / pageSize - item.uvBounds.y * scaleY);

                x += width + Padding;
                rowHeight = Mathf.Max(rowHeight, height + Padding);
            }
            return page + 1;
        }

        /// <summary>The triangles of a submesh, or null for lines and points.</summary>
        static List<int> Triangles(Mesh mesh, int submesh)
        {
            var topology = mesh.GetTopology(submesh);
            if (topology != MeshTopology.Triangles && topology != MeshTopology.Quads)
            {
                return null;
            }

            var indices = new List<int>();
            mesh.GetIndices(indices, submesh);
            if (topology == MeshTopology.Triangles)
            {
                return indices;
            }

            var triangles = new List<int>(indices.Count / 4 * 6);
            for (int i = 0; i + 3 < indices.Count; i += 4)
            {
                triangles.Add(indices[i]);
                triangles.Add(indices[i + 1]);
                triangles.Add(indices[i + 2]);
                triangles.Add(indices[i]);
                triangles.Add(indices[i + 2]);
                triangles.Add(indices[i + 3]);
            }
            return triangles;
        }

        void AddMeshes(Item item, SceneData result)
        {
            var mesh = item.mesh;
            var vertices = new List<Vector3>();
            var normals = new List<Vector3>();
            var tangents = new List<Vector4>();
            mesh.GetVertices(vertices);
            mesh.GetNormals(normals);
            mesh.GetTangents(tangents);
            var uv = GetUVs(mesh, 0);
            var uv2 = GetUVs(mesh, 1);

            var normalMatrix = item.matrix.inverse.transpose;
            float determinant = item.matrix.determinant;

            int count = Mathf.Min(item.materials.Length, mesh.subMeshCount);
            for (int submesh = 0; submesh < count; submesh++)
            {
                var material = item.materials[submesh];
                var indices = Triangles(mesh, submesh);
                if (!material || indices == null || indices.Count == 0)
                {
                    continue;
                }

                var data = new MeshData
                {
                    page = item.page,
                    noShadows = item.noShadows,
                    backfaceGI = material.doubleSidedGI,
                    emissive = MaterialCapture.IsEmissive(material),
                };
                var tiling = new Vector4(1f, 1f, 0f, 0f);
                if (IsTransparent(material))
                {
                    AddTransparency(material, data, result, ref tiling);
                }

                // only the vertices this submesh uses
                var remap = new Dictionary<int, int>();
                var used = new List<int>();
                data.indices = new int[indices.Count];
                for (int i = 0; i < indices.Count; i++)
                {
                    int local;
                    if (!remap.TryGetValue(indices[i], out local))
                    {
                        local = used.Count;
                        remap.Add(indices[i], local);
                        used.Add(indices[i]);
                    }
                    data.indices[i] = local;
                }

                if (determinant < 0f)
                {
                    for (int i = 0; i + 2 < data.indices.Length; i += 3)
                    {
                        int swap = data.indices[i];
                        data.indices[i] = data.indices[i + 1];
                        data.indices[i + 1] = swap;
                    }
                }

                data.vertices = new Vector3[used.Count];
                data.normals = new Vector3[used.Count];
                data.tangents = new Vector4[used.Count];
                data.mainUVs = new Vector2[used.Count];
                data.atlasUVs = new Vector2[used.Count];
                for (int i = 0; i < used.Count; i++)
                {
                    int v = used[i];
                    data.vertices[i] = item.matrix.MultiplyPoint3x4(vertices[v]);
                    data.normals[i] = normalMatrix.MultiplyVector(normals[v]).normalized;
                    data.atlasUVs[i] = Transform(uv2[v], item.atlasST);
                    if (v < uv.Count)
                    {
                        data.mainUVs[i] = Transform(uv[v], tiling);
                    }
                    if (v < tangents.Count)
                    {
                        var t = item.matrix.MultiplyVector(new Vector3(tangents[v].x, tangents[v].y, tangents[v].z)).normalized;
                        data.tangents[i] = new Vector4(t.x, t.y, t.z, tangents[v].w * Mathf.Sign(determinant));
                    }
                }
                result.meshes.Add(data);
            }
        }

        static Vector2 Transform(Vector2 uv, Vector4 st)
        {
            return new Vector2(uv.x * st.x + st.z, uv.y * st.y + st.w);
        }

        static readonly HashSet<string> TransparentTags = new HashSet<string>
        {
            "Transparent", "TransparentCutout", "TreeLeaf"
        };

        static bool IsTransparent(Material material)
        {
            return TransparentTags.Contains(material.GetTag("RenderType", false, ""));
        }

        void AddTransparency(Material material, MeshData data, SceneData result, ref Vector4 tiling)
        {
            var renderType = material.GetTag("RenderType", false, "");
            data.transparent = true;

            // Bakery's documented rules: every texel is either solid or a hole, unless Dither Transparency is on
            data.cutoff = material.HasProperty("_Cutoff") ? material.GetFloat("_Cutoff") : 0.5f;
            if (renderType != "TransparentCutout")
            {
                float alpha = material.HasProperty("_Color") ? material.GetColor("_Color").a : 1f;
                if (_dither)
                {
                    data.alphaBlend = true;
                    data.alphaIntensity = alpha;
                }
                else
                {
                    data.cutoff = 1f - (1f - data.cutoff) * alpha;
                }
            }

            var textureName = material.HasProperty("_MainTex") ? "_MainTex" : material.HasProperty("_BaseColorMap") ? "_BaseColorMap" : "_BaseMap";
            var texture = material.HasProperty(textureName) ? material.GetTexture(textureName) as Texture2D : null;
            if (texture)
            {
                var scale = material.GetTextureScale(textureName);
                var offset = material.GetTextureOffset(textureName);
                tiling = new Vector4(scale.x, scale.y, offset.x, offset.y);
            }
            if (!texture || (texture.format != TextureFormat.Alpha8 && GraphicsFormatUtility.GetComponentCount(texture.graphicsFormat) != 4))
            {
                texture = Texture2D.whiteTexture; // no alpha channel
            }

            data.alphaWrap = texture.wrapMode != TextureWrapMode.Clamp;
            int index;
            if (!_alphaIndices.TryGetValue(texture, out index))
            {
                index = result.alphas.Count;
                _alphaIndices.Add(texture, index);

                var colors = MaterialCapture.ReadLinear(texture);
                var alpha = new byte[colors.Length];
                for (int i = 0; i < alpha.Length; i++)
                {
                    alpha[i] = (byte)Mathf.RoundToInt(Mathf.Clamp01(colors[i].a) * 255f);
                }
                result.alphas.Add(new AlphaTexture { pixels = alpha, width = texture.width, height = texture.height });
            }
            data.alphaIndex = index;
        }

        void AddTerrain(Terrain terrain, MaterialCapture capture, SceneData result)
        {
            var data = terrain.terrainData;
            int resolution = data.heightmapResolution;
            var heights = data.GetHeights(0, 0, resolution, resolution); // [z, x]
            int holeResolution = data.holesResolution;
            var holes = data.GetHoles(0, 0, holeResolution, holeResolution); // [z, x], true is solid
            int step = Mathf.Max(1, (resolution - 1) / TerrainCells);
            int cells = (resolution - 1) / step;
            int side = cells + 1;

            var size = data.size;
            var origin = terrain.transform.position;
            var vertices = new Vector3[side * side];
            var uvs = new Vector2[side * side];
            for (int z = 0; z < side; z++)
            {
                for (int x = 0; x < side; x++)
                {
                    float u = (float)(x * step) / (resolution - 1);
                    float v = (float)(z * step) / (resolution - 1);
                    vertices[z * side + x] = origin + new Vector3(u * size.x, heights[z * step, x * step] * size.y, v * size.z);
                    uvs[z * side + x] = new Vector2(u, v);
                }
            }

            var indices = new List<int>(cells * cells * 6);
            for (int z = 0; z < cells; z++)
            {
                for (int x = 0; x < cells; x++)
                {
                    int holeX = Mathf.Min((int)((x + 0.5f) / cells * holeResolution), holeResolution - 1);
                    int holeZ = Mathf.Min((int)((z + 0.5f) / cells * holeResolution), holeResolution - 1);
                    if (!holes[holeZ, holeX])
                    {
                        continue;
                    }
                    int i = z * side + x;
                    indices.Add(i);
                    indices.Add(i + side);
                    indices.Add(i + 1);
                    indices.Add(i + 1);
                    indices.Add(i + side);
                    indices.Add(i + side + 1);
                }
            }
            if (indices.Count == 0)
            {
                return;
            }

            var mesh = new Mesh { hideFlags = HideFlags.HideAndDontSave, indexFormat = IndexFormat.UInt32 };
            _temporary.Add(mesh);
            mesh.vertices = vertices;
            mesh.triangles = indices.ToArray();
            mesh.RecalculateNormals();

            result.meshes.Add(new MeshData
            {
                vertices = vertices,
                normals = mesh.normals,
                atlasUVs = uvs,
                mainUVs = uvs,
                tangents = new Vector4[vertices.Length],
                indices = indices.ToArray(),
                page = result.pages.Count,
            });
            result.pages.Add(capture.CaptureTerrain(data, TerrainPageSize, (_show & Parts.Textures) == 0));
        }
    }

    /// <summary>A problem the user can do something about, shown as it is.</summary>
    internal sealed class PreviewException : Exception
    {
        public PreviewException(string message) : base(message)
        {
        }
    }
}
