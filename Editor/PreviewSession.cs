using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace BakeryGlimPreview
{
    /// <summary>What the preview shows. Turning parts off helps to see where light comes from.</summary>
    [Flags]
    public enum Parts
    {
        Textures = 1,
        Lights = 2,
        Sky = 4,
        GlowingMaterials = 8
    }

    /// <summary>
    /// Opens and closes the preview and keeps it in sync with the Bakery lights.
    /// Nothing runs until Open is called, and the scene is only ever read.
    /// </summary>
    public static class PreviewSession
    {
        const string Title = "Bakery Glim Preview";
        const string AutoRefreshKey = "BakeryGlimPreview.AutoRefresh";
        const string QualityKey = "BakeryGlimPreview.Quality";
        public const Parts Everything = Parts.Textures | Parts.Lights | Parts.Sky | Parts.GlowingMaterials;
        const double CheckInterval = 0.5;
        const int StopTimeoutMs = 10000;

        enum State { Idle, Running, Restarting }

        static State _state = State.Idle;
        static LightReader _lights;
        static MonoBehaviour _settings;
        static Parts _show = Everything;
        static double _nextCheck;
        static int _startedWith;
        static int _lastSeen;

        public static bool IsOpen
        {
            get { return _state != State.Idle; }
        }

        public static bool AutoRefresh
        {
            get { return EditorPrefs.GetBool(AutoRefreshKey, true); }
            set
            {
                if (value != AutoRefresh)
                {
                    EditorPrefs.SetBool(AutoRefreshKey, value);
                }
            }
        }

        public static Quality Quality
        {
            get { return (Quality)Mathf.Clamp(EditorPrefs.GetInt(QualityKey, (int)Quality.Medium), 0, (int)Quality.High); }
            set
            {
                if (value != Quality)
                {
                    EditorPrefs.SetInt(QualityKey, (int)value);
                    Refresh();
                }
            }
        }

        /// <summary>Not remembered on purpose, so nobody wonders later why something is missing.</summary>
        public static Parts Show
        {
            get { return _show; }
            set
            {
                value &= Everything;
                if (value != _show)
                {
                    _show = value;
                    Refresh();
                }
            }
        }

        static uint Bounces
        {
            get { return (uint)Mathf.Clamp((int)BakeryReader.Setting(_settings, "renderSettingsBounces", 5f), 0, 100); }
        }

        public static void Open()
        {
            if (_state != State.Idle)
            {
                return;
            }
            Listen(true);
            _state = State.Restarting;
            if (!NativeRenderer.IsAlive)
            {
                Launch(); // otherwise Update does it once the last one has closed
            }
        }

        public static void Refresh()
        {
            if (_state == State.Running)
            {
                // the old image stays up until the new one is ready
                _state = State.Restarting;
                NativeRenderer.Stop(0);
            }
        }

        public static void Close()
        {
            Close(0);
        }

        static void Close(int waitMs)
        {
            if (_state == State.Idle)
            {
                return;
            }
            _state = State.Idle;
            Listen(false);
            SceneImage.End();
            _lights = null;
            _settings = null;
            NativeRenderer.Stop(waitMs);
        }

        // The renderer works on its own thread, which must be gone before scripts reload or Bakery needs the GPU
        internal static void CloseAndWait()
        {
            Close(StopTimeoutMs);
        }

        static readonly EventHandler BeforeBakeryRender = delegate { CloseAndWait(); };

        static void OnPlayModeChanged(PlayModeStateChange change)
        {
            CloseAndWait();
        }

        static void OnSceneChanged(Scene from, Scene to)
        {
            Close();
        }

        static void Listen(bool on)
        {
            // removing first means nothing can be added twice
            EditorApplication.update -= Update;
            EditorApplication.quitting -= CloseAndWait;
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            AssemblyReloadEvents.beforeAssemblyReload -= CloseAndWait;
            EditorSceneManager.activeSceneChangedInEditMode -= OnSceneChanged;
            BakeryReader.OnBeforeRender(BeforeBakeryRender, on);
            if (on)
            {
                EditorApplication.update += Update;
                EditorApplication.quitting += CloseAndWait;
                EditorApplication.playModeStateChanged += OnPlayModeChanged;
                AssemblyReloadEvents.beforeAssemblyReload += CloseAndWait;
                EditorSceneManager.activeSceneChangedInEditMode += OnSceneChanged;
            }
        }

        static void Fail(string message)
        {
            Close();
            EditorUtility.DisplayDialog(Title, message, "OK");
        }

        static string FindProblem()
        {
            var pipeline = GraphicsSettings.currentRenderPipeline;
            if (pipeline != null && pipeline.GetType().Name.StartsWith("HDRender"))
            {
                return "HDRP isn't supported, only the Built-in pipeline and URP.";
            }
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                return "Exit Play mode first.";
            }
            if (BakeryReader.IsBakeryRendering)
            {
                return "Bakery is rendering. Wait for it to finish first.";
            }
            if (PrefabStageUtility.GetCurrentPrefabStage() != null)
            {
                return "Close Prefab Mode first.";
            }
            if (!SceneView.lastActiveSceneView)
            {
                return "Open a Scene view first. The preview is drawn there.";
            }
            return null;
        }

        static void Launch()
        {
            BakeryReader.Notes.Clear();
            var problem = FindProblem();
            if (problem != null)
            {
                Fail(problem);
                return;
            }

            var bakeryLights = BakeryReader.FindLights();
            try
            {
                _settings = BakeryReader.FindSettings();
                _lights = new LightReader(bakeryLights);

                var data = new SceneData();
                data.emissiveBoost = BakeryReader.Setting(_settings, "renderSettingsHackEmissiveBoost", 1f);
                data.unityFalloff = _lights.UnityFalloff;
                data.lights = new List<NativeRenderer.LightData>(_lights.Read());
                NoteUnsupportedSettings();
                data.cookies.AddRange(_lights.Cookies);
                SkyReader.Read(bakeryLights, data);
                if ((Show & Parts.Sky) == 0)
                {
                    Array.Clear(data.sky, 0, data.sky.Length);
                }
                using (var export = new SceneExport(bakeryLights, data.emissiveBoost,
                    BakeryReader.SettingLike(_settings, "dither", 0f) > 0f,
                    AtlasBudget.For(Quality, SystemInfo.graphicsMemorySize), Show))
                {
                    export.Write(data);
                }
                if (bakeryLights.Count == 0 && !data.meshes.Exists(m => m.emissive))
                {
                    throw new PreviewException("Nothing in the scene gives off light that Bakery would bake. Add a Bakery light or a static object with a glowing material.");
                }
                NativeRenderer.Start(data, SceneImage.Settings(Bounces));
            }
            catch (PreviewException e)
            {
                Fail(e.Message);
                return;
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                Fail("The preview couldn't start: " + e.Message + "\n\nYour scene wasn't changed. The Console has the details.");
                return;
            }

            SceneImage.Begin(Close);
            _startedWith = _lastSeen = SceneSignature();
            _nextCheck = EditorApplication.timeSinceStartup + CheckInterval;
            _state = State.Running;
        }

        static void Update()
        {
            if (_state == State.Restarting)
            {
                if (!NativeRenderer.IsAlive)
                {
                    Launch();
                }
                return;
            }

            if (!NativeRenderer.IsAlive)
            {
                Fail("The preview stopped: " + (NativeRenderer.Error ?? "unknown reason") + "\n\nYour scene wasn't changed." +
                    (Quality == Quality.Low ? "" : " If this keeps happening, set Quality to Low, it uses less graphics memory."));
                return;
            }

            if (BakeryReader.IsBakeryRendering || PrefabStageUtility.GetCurrentPrefabStage() != null)
            {
                CloseAndWait();
                return;
            }

            NativeRenderer.UpdateLights(_lights.Read());
            if (!SceneImage.Update(Bounces))
            {
                Close(); // every Scene view was closed
                return;
            }

            double time = EditorApplication.timeSinceStartup;
            if (!AutoRefresh || time < _nextCheck)
            {
                return;
            }

            // Restart once a change has settled, not on every step of a drag
            int now = SceneSignature();
            bool settled = now == _lastSeen;
            _lastSeen = now;

            // check less often in scenes where checking is slow
            double cost = EditorApplication.timeSinceStartup - time;
            _nextCheck = time + Math.Max(CheckInterval, cost * 20);

            if (now != _startedWith && settled)
            {
                Refresh();
            }
        }

        /// <summary>Changes whenever something changes that can't be updated while the renderer runs.</summary>
        static int SceneSignature()
        {
            unchecked
            {
                int hash = 17;
                hash = hash * 31 + BakeryReader.Setting(_settings, "renderSettingsHackEmissiveBoost", 1f).GetHashCode();
                hash = hash * 31 + BakeryReader.SettingLike(_settings, "dither", 0f).GetHashCode();

                var lights = BakeryReader.FindLights();
                hash = hash * 31 + (int)LightReader.PickFalloff(lights);
                foreach (var l in lights)
                {
                    var kind = BakeryReader.Kind(l);
                    hash = hash * 31 + l.GetHashCode();

                    if (kind == BakeryReader.Point)
                    {
                        var mask = LightReader.MaskSource(l);
                        hash = hash * 31 + BakeryReader.Int(l, "projMode", 0);
                        hash = hash * 31 + (BakeryReader.Bool(l, "realisticFalloff", false) ? 1 : 0);
                        hash = hash * 31 + (mask ? mask.GetHashCode() : 0);
                    }
                    else if (kind == BakeryReader.Sky)
                    {
                        var cubemap = BakeryReader.Texture(l, "cubemap");
                        hash = hash * 31 + BakeryReader.Color(l, "color").GetHashCode();
                        hash = hash * 31 + BakeryReader.Float(l, "intensity", 1f).GetHashCode();
                        hash = hash * 31 + (BakeryReader.Bool(l, "hemispherical", false) ? 1 : 0);
                        hash = hash * 31 + (cubemap ? cubemap.GetHashCode() : 0);
                        hash = hash * 31 + (cubemap ? l.transform.localToWorldMatrix.GetHashCode() : 0);
                    }
                    else if (kind == BakeryReader.LightMesh && !BakeryReader.AreaLight(l))
                    {
                        var texture = BakeryReader.OptionalTexture(l, "texture");
                        hash = hash * 31 + BakeryReader.Color(l, "color").GetHashCode();
                        hash = hash * 31 + BakeryReader.Float(l, "intensity", 1f).GetHashCode();
                        hash = hash * 31 + (texture ? texture.GetHashCode() : 0);
                        hash = hash * 31 + (BakeryReader.OptionalBool(l, "selfShadow", true) ? 1 : 0);
                        hash = hash * 31 + l.transform.localToWorldMatrix.GetHashCode();
                    }
                }

                var materials = new List<Material>();
                var materialHashes = new Dictionary<Material, int>();
                foreach (var r in SceneExport.FindRenderers())
                {
                    var filter = r.GetComponent<MeshFilter>();
                    var mesh = filter ? filter.sharedMesh : null;
                    hash = hash * 31 + r.GetHashCode();
                    hash = hash * 31 + (int)r.shadowCastingMode;
                    hash = hash * 31 + r.transform.localToWorldMatrix.GetHashCode();
                    hash = hash * 31 + (mesh ? mesh.GetHashCode() : 0);

                    r.GetSharedMaterials(materials);
                    foreach (var m in materials)
                    {
                        if (!m)
                        {
                            continue;
                        }
                        int mh;
                        if (!materialHashes.TryGetValue(m, out mh))
                        {
                            mh = m.GetHashCode() * 31 + m.ComputeCRC();
                            mh = mh * 31 + (int)m.globalIlluminationFlags;
                            materialHashes.Add(m, mh);
                        }
                        hash = hash * 31 + mh;
                    }
                }

                foreach (var t in SceneExport.FindTerrains())
                {
                    hash = hash * 31 + t.terrainData.GetHashCode();
                    hash = hash * 31 + t.transform.localToWorldMatrix.GetHashCode();
                }
                return hash;
            }
        }

        static void NoteUnsupportedSettings()
        {
            if (!Mathf.Approximately(BakeryReader.SettingLike(_settings, "indirectBoost", 1f), 1f))
            {
                BakeryReader.Note("Indirect boost isn't previewed.");
            }
            if (BakeryReader.SettingLike(_settings, "backfaceGI", 0f) > 0f)
            {
                BakeryReader.Note("Backface GI isn't previewed.");
            }
            if (BakeryReader.SettingLike(_settings, "AOIntensity", 0f) > 0f)
            {
                BakeryReader.Note("Ambient occlusion isn't previewed.");
            }
        }
    }
}
