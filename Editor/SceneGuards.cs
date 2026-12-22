using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace BakeryGlimPreview
{
    // Everything here changes the scene only while Bake.Start runs. Glim copies the scene
    // synchronously in that call, so each guard is undone as soon as it returns or throws.

    /// <summary>
    /// Glim repacks lightmap UVs even for a preview and writes them to the renderers,
    /// which would scramble an existing Bakery bake.
    /// </summary>
    internal sealed class RendererGuard : IDisposable
    {
        struct State
        {
            public MeshRenderer renderer;
            public int index;
            public Vector4 scaleOffset;
            public Mesh additional;
            public Mesh enlighten;
        }

        readonly List<State> _states = new List<State>();
        readonly List<KeyValuePair<Terrain, Vector4>> _terrains = new List<KeyValuePair<Terrain, Vector4>>();

        public RendererGuard(Scene scene)
        {
            foreach (var root in scene.GetRootGameObjects())
            {
                foreach (var t in root.GetComponentsInChildren<Terrain>(true))
                {
                    _terrains.Add(new KeyValuePair<Terrain, Vector4>(t, t.lightmapScaleOffset));
                }
                foreach (var r in root.GetComponentsInChildren<MeshRenderer>(true))
                {
                    _states.Add(new State
                    {
                        renderer = r,
                        index = r.lightmapIndex,
                        scaleOffset = r.lightmapScaleOffset,
                        additional = r.additionalVertexStreams,
                        enlighten = r.enlightenVertexStream,
                    });
                }
            }
        }

        public void Dispose()
        {
            foreach (var pair in _terrains)
            {
                if (pair.Key)
                {
                    pair.Key.lightmapScaleOffset = pair.Value;
                }
            }

            foreach (var s in _states)
            {
                var r = s.renderer;
                if (!r)
                {
                    continue;
                }

                var current = r.enlightenVertexStream;
                if (current != s.enlighten)
                {
                    r.enlightenVertexStream = s.enlighten;

                    // Glim's temporary split-chart mesh, nothing else uses it
                    if (current && current.name.StartsWith("GlimUV_") && !EditorUtility.IsPersistent(current))
                    {
                        Object.DestroyImmediate(current);
                    }
                }
                if (r.additionalVertexStreams != s.additional)
                {
                    r.additionalVertexStreams = s.additional;
                }
                if (r.lightmapIndex != s.index)
                {
                    r.lightmapIndex = s.index;
                }
                if (r.lightmapScaleOffset != s.scaleOffset)
                {
                    r.lightmapScaleOffset = s.scaleOffset;
                }
            }
        }
    }

    /// <summary>Bakery ignores plain Unity lights, so Glim has to skip them as well.</summary>
    internal sealed class UnityLightGuard : IDisposable
    {
        readonly List<KeyValuePair<Light, LightmapBakeType>> _lights = new List<KeyValuePair<Light, LightmapBakeType>>();

        public UnityLightGuard(Scene scene)
        {
            foreach (var root in scene.GetRootGameObjects())
            {
                foreach (var l in root.GetComponentsInChildren<Light>(false))
                {
                    if (l.lightmapBakeType == LightmapBakeType.Realtime)
                    {
                        continue;
                    }
                    _lights.Add(new KeyValuePair<Light, LightmapBakeType>(l, l.lightmapBakeType));
                    l.lightmapBakeType = LightmapBakeType.Realtime;
                }
            }
        }

        public void Dispose()
        {
            foreach (var pair in _lights)
            {
                if (pair.Key)
                {
                    pair.Key.lightmapBakeType = pair.Value;
                }
            }
        }
    }

    /// <summary>
    /// Glim offers to delete Bakery's hidden storage object, which it finds by name.
    /// Renaming it for a moment keeps it safe.
    /// </summary>
    internal sealed class BakeryStorageGuard : IDisposable
    {
        const string StorageName = "!ftraceLightmaps";
        readonly List<GameObject> _objects = new List<GameObject>();

        public BakeryStorageGuard(Scene scene)
        {
            foreach (var root in scene.GetRootGameObjects())
            {
                if (root.name == StorageName)
                {
                    _objects.Add(root);
                    root.name = StorageName + " (preview starting)";
                }
            }
        }

        public void Dispose()
        {
            foreach (var go in _objects)
            {
                if (go)
                {
                    go.name = StorageName;
                }
            }
        }
    }

    /// <summary>Glim reads the sky from the Lighting window, so Bakery's Sky Light is put there briefly.</summary>
    internal sealed class SkyOverride : IDisposable
    {
        readonly AmbientMode _mode = RenderSettings.ambientMode;
        readonly Color _sky = RenderSettings.ambientSkyColor;
        readonly Color _equator = RenderSettings.ambientEquatorColor;
        readonly Color _ground = RenderSettings.ambientGroundColor;
        readonly float _intensity = RenderSettings.ambientIntensity;
        readonly Material _skybox = RenderSettings.skybox;
        // Unity recalculates this when the settings above change and doesn't bring the old one back
        readonly SphericalHarmonicsL2 _probe = RenderSettings.ambientProbe;
        Material _temp;

        public SkyOverride(List<MonoBehaviour> bakeryLights)
        {
            MonoBehaviour source = null;
            foreach (var l in bakeryLights)
            {
                if (BakeryReader.Kind(l) != BakeryReader.Sky)
                {
                    continue;
                }
                if (source)
                {
                    BakeryReader.Note("Only the first Bakery Sky Light is previewed.");
                    break;
                }
                source = l;
            }

            if (!source)
            {
                // Bakery adds no sky lighting without a Sky Light
                SetGradient(Color.black, Color.black);
                return;
            }

            var color = BakeryReader.Color(source, "color");
            float intensity = BakeryReader.Float(source, "intensity", 1f);
            var cubemap = BakeryReader.Texture(source, "cubemap") as Cubemap;
            var shader = cubemap ? Shader.Find("Skybox/Cubemap") : null;

            if (shader)
            {
                _temp = new Material(shader);
                _temp.hideFlags = HideFlags.HideAndDontSave;
                _temp.SetTexture("_Tex", cubemap);
                _temp.SetColor("_Tint", new Color(color.r * 0.5f, color.g * 0.5f, color.b * 0.5f, 0.5f));
                _temp.SetFloat("_Exposure", intensity);
                RenderSettings.skybox = _temp;
                RenderSettings.ambientMode = AmbientMode.Skybox;
                RenderSettings.ambientIntensity = 1f;
                if (source.transform.rotation != Quaternion.identity)
                {
                    BakeryReader.Note("The Sky Light's rotation is not previewed.");
                };
                return;
            }

            bool linear = QualitySettings.activeColorSpace == ColorSpace.Linear;
            var scaled = linear ? (color.linear * intensity).gamma : color * intensity;
            SetGradient(scaled, BakeryReader.Bool(source, "hemispherical", false) ? Color.black : scaled);
        }

        static void SetGradient(Color sky, Color ground)
        {
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = sky;
            RenderSettings.ambientEquatorColor = sky;
            RenderSettings.ambientGroundColor = ground;
        }

        public void Dispose()
        {
            RenderSettings.skybox = _skybox;
            RenderSettings.ambientMode = _mode;
            RenderSettings.ambientSkyColor = _sky;
            RenderSettings.ambientEquatorColor = _equator;
            RenderSettings.ambientGroundColor = _ground;
            RenderSettings.ambientIntensity = _intensity;
            RenderSettings.ambientProbe = _probe;
            if (_temp)
            {
                Object.DestroyImmediate(_temp);
            }
        }
    }

    /// <summary>Glim writes SkyboxReflection.exr next to the scene. Puts back or removes that file.</summary>
    internal sealed class SkyFileGuard : IDisposable
    {
        readonly string _folder;
        readonly string _file;
        readonly bool _folderExisted;
        readonly byte[] _previous;

        public SkyFileGuard(Scene scene)
        {
            _folder = Path.GetDirectoryName(scene.path).Replace('\\', '/') + "/" + scene.name;
            _file = _folder + "/SkyboxReflection.exr";
            _folderExisted = AssetDatabase.IsValidFolder(_folder);
            _previous = File.Exists(_file) ? File.ReadAllBytes(_file) : null;
        }

        public void Dispose()
        {
            if (_previous != null)
            {
                File.WriteAllBytes(_file, _previous);
                AssetDatabase.ImportAsset(_file);
                return;
            }

            if (File.Exists(_file))
            {
                AssetDatabase.DeleteAsset(_file);
            }
            if (!_folderExisted && Directory.Exists(_folder) && Directory.GetFileSystemEntries(_folder).Length == 0)
            {
                AssetDatabase.DeleteAsset(_folder);
            }
        }
    }
}
