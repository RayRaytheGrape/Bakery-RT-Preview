using System;
using System.Collections.Generic;
using System.Threading;
using Glim;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace BakeryGlimPreview
{
    /// <summary>Starts Glim's Scene view preview with Bakery's lights and keeps the two in sync.</summary>
    [InitializeOnLoad]
    public static class PreviewSession
    {
        const string Title = "Bakery Glim Preview";
        const string AutoRefreshKey = "BakeryGlimPreview.AutoRefresh";
        const double CheckInterval = 0.5;
        const double RestartDelay = 0.25;

        enum State { Idle, Running, Restarting }

        static State _state = State.Idle;
        static readonly List<LightProxy> Proxies = new List<LightProxy>();
        static double _nextCheck;
        static double _stoppedAt;
        static int _startedWith;
        static int _lastSeen;
        static uint? _userBounces;

        static PreviewSession()
        {
            EditorApplication.delayCall += DestroyLeftovers;
            AssemblyReloadEvents.beforeAssemblyReload += CloseAndWait;
            EditorApplication.quitting += CloseAndWait;
            EditorApplication.playModeStateChanged += delegate { Close(); };
            EditorSceneManager.activeSceneChangedInEditMode += delegate { Close(); };
        }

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

        public static void Open()
        {
            if (_state != State.Idle)
            {
                return;
            }

            if (Bake.IsPreviewing)
            {
                // Glim's own preview is open, or ours is still closing
                RestartWhenStopped();
                return;
            }
            Launch();
        }

        public static void Refresh()
        {
            if (_state == State.Running)
            {
                RestartWhenStopped();
            }
        }

        public static void Close()
        {
            if (_state == State.Idle)
            {
                return;
            }
            Finish();
            ScenePreview.Stop();
        }

        static void RestartWhenStopped()
        {
            _state = State.Restarting;
            _stoppedAt = -1;
            EditorApplication.update -= Update;
            EditorApplication.update += Update;
            ScenePreview.Stop();
        }

        // Glim renders on a background thread, which must not outlive a script reload
        static void CloseAndWait()
        {
            if (_state == State.Idle)
            {
                return;
            }
            Close();
            for (int i = 0; i < 300 && Bake.IsPreviewing; i++)
            {
                Thread.Sleep(10);
            }
        }

        static void Finish()
        {
            _state = State.Idle;
            EditorApplication.update -= Update;
            ExposureOverlay.Disable();
            DestroyProxies();
            if (_userBounces.HasValue)
            {
                ScenePreview.Bounces = _userBounces.Value;
                _userBounces = null;
            }
        }

        static void Fail(string message)
        {
            Finish();
            EditorUtility.DisplayDialog(Title, message, "OK");
        }

        static string FindProblem(Scene scene, SceneView view)
        {
            var pipeline = GraphicsSettings.currentRenderPipeline;
            if (pipeline != null && pipeline.GetType().Name.StartsWith("HDRender"))
            {
                return "HDRP isn't supported, because Glim only works with the Built-in pipeline and URP.";
            }
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                return "Exit Play mode first.";
            }
            if (Bake.IsBaking)
            {
                return "Glim is baking. Wait for it to finish first.";
            }
            if (BakeryReader.IsBakeryRendering)
            {
                return "Bakery is rendering. Wait for it to finish first.";
            }
            if (PrefabStageUtility.GetCurrentPrefabStage() != null)
            {
                return "Close Prefab Mode first.";
            }
            if (string.IsNullOrEmpty(scene.path))
            {
                return "Save the scene first.";
            }
            if (!view)
            {
                return "Open a Scene view first. The preview is drawn there.";
            }
            return null;
        }

        static void Launch()
        {
            DestroyProxies();
            BakeryReader.Notes.Clear();

            var scene = SceneManager.GetActiveScene();
            var sceneView = SceneView.lastActiveSceneView;

            var problem = FindProblem(scene, sceneView);
            if (problem != null)
            {
                Fail(problem);
                return;
            }

            var bakeryLights = BakeryReader.FindLights(scene);
            if (bakeryLights.Count == 0)
            {
                Fail("There are no active Bakery lights in the active scene.");
                return;
            }

            var settings = BakeryReader.FindSettings(scene);
            if (!_userBounces.HasValue)
            {
                _userBounces = ScenePreview.Bounces;
                ScenePreview.Bounces = (uint)Mathf.Clamp(
                    (int)BakeryReader.Setting(settings, "renderSettingsBounces", 5f), 0, 100);
            }

            float emissiveBoost = BakeryReader.Setting(settings, "renderSettingsHackEmissiveBoost", 1f);
            GameObject tempLightmapper = null;
            string error = null;
            bool needsSetup = false;
            try
            {
                var lightmapper = FindOrCreateLightmapper(scene, out tempLightmapper);
                if (!lightmapper)
                {
                    needsSetup = true;
                }
                else
                {
                    // Glim leaves this open for a moment after its thread exits, and would then
                    // reuse the old image size
                    ScenePreview.End();

                    using (new SkyFileGuard(scene))
                    using (new RendererGuard(scene))
                    using (new BakeryStorageGuard(scene))
                    using (new UnityLightGuard(scene))
                    using (new SkyOverride(bakeryLights))
                    using (new LightMeshProxies(bakeryLights, emissiveBoost))
                    {
                        // after UnityLightGuard, so the proxies stay baked
                        foreach (var light in bakeryLights)
                        {
                            var proxy = LightProxy.TryCreate(light);
                            if (proxy != null)
                            {
                                Proxies.Add(proxy);
                            }
                        }

                        Bake.Start(lightmapper, CreateConfig(lightmapper, sceneView.camera, PickFalloff(bakeryLights), emissiveBoost));
                    }
                }
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                error = "The preview couldn't start: " + e.Message + "\n\nYour scene was put back as it was. The Console has the details.";
            }
            finally
            {
                if (tempLightmapper)
                {
                    Object.DestroyImmediate(tempLightmapper);
                }
            }

            if (needsSetup)
            {
                Finish();
                OfferSetup(scene);
                return;
            }
            if (error != null)
            {
                Fail(error);
                return;
            }
            if (!Bake.IsPreviewing)
            {
                // cancelled while Glim was preparing the scene
                Finish();
                return;
            }

            foreach (var proxy in Proxies)
            {
                proxy.Hide();
            }

            ExposureOverlay.Enable();
            _startedWith = _lastSeen = SceneSignature(scene);
            _nextCheck = EditorApplication.timeSinceStartup + CheckInterval;
            _state = State.Running;
            EditorApplication.update -= Update;
            EditorApplication.update += Update;
        }

        static void OfferSetup(Scene scene)
        {
            bool ok = EditorUtility.DisplayDialog(Title,
                "Glim needs a settings object in this scene. Add a 'Glim Lightmapper' object and save the scene?\n\n" +
                "This only happens once per scene.", "Add and Save", "Cancel");
            if (!ok)
            {
                return;
            }

            GlimLightmapper.CreateLightmapBaker();
            if (EditorSceneManager.SaveScene(scene))
            {
                EditorUtility.DisplayDialog(Title, "Done. Click Open Preview again.", "OK");
            }
        }

        static void Update()
        {
            double time = EditorApplication.timeSinceStartup;

            if (_state == State.Restarting)
            {
                if (Bake.IsPreviewing)
                {
                    return;
                }
                // Glim's thread clears this flag slightly before it's completely done
                if (_stoppedAt < 0)
                {
                    _stoppedAt = time;
                }
                else if (time - _stoppedAt > RestartDelay)
                {
                    Launch();
                }
                return;
            }

            if (!Bake.IsPreviewing)
            {
                // closed from Glim, with Escape, or by an error
                Finish();
                return;
            }

            if (BakeryReader.IsBakeryRendering)
            {
                // leave the GPU to Bakery
                Close();
                return;
            }

            foreach (var proxy in Proxies)
            {
                proxy.Sync();
            }

            if (!AutoRefresh || time < _nextCheck)
            {
                return;
            }

            // Restart once a change has settled, not on every step of a drag
            int now = SceneSignature(SceneManager.GetActiveScene());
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

        static GlimLightmapper FindOrCreateLightmapper(Scene scene, out GameObject temporary)
        {
            temporary = null;
            foreach (var root in scene.GetRootGameObjects())
            {
                var existing = root.GetComponentInChildren<GlimLightmapper>(false);
                if (existing && CanGlimFind(existing))
                {
                    return existing;
                }
            }

            temporary = new GameObject(LightProxy.ObjectName);
            var created = temporary.AddComponent<GlimLightmapper>();
            return CanGlimFind(created) ? created : null;
        }

        // Glim looks its component up again by GlobalObjectId, which may not work for unsaved objects
        static bool CanGlimFind(GlimLightmapper lightmapper)
        {
            var id = GlobalObjectId.GetGlobalObjectIdSlow(lightmapper);
            return GlobalObjectId.GlobalObjectIdentifierToObjectSlow(id) == lightmapper;
        }

        // Bakery picks falloff per light, Glim has one setting for the whole scene
        static LightFalloffType PickFalloff(List<MonoBehaviour> lights)
        {
            int physical = 0;
            int legacy = 0;
            foreach (var l in lights)
            {
                if (BakeryReader.Kind(l) != BakeryReader.Point)
                {
                    continue;
                }
                if (BakeryReader.Bool(l, "realisticFalloff", false))
                {
                    physical++;
                }
                else
                {
                    legacy++;
                }
            }

            if (physical > 0 && legacy > 0)
            {
                BakeryReader.Note(
                    "Some point lights use physical falloff and some don't. Glim supports one per scene, so the more common one is used.");
            }
            return physical > legacy ? LightFalloffType.InverseSquare : LightFalloffType.LegacyBIRP;
        }

        // Same values as Glim's own Preview button, except for the falloff and emissive boost
        static Bindings.GlimConfig CreateConfig(GlimLightmapper s, Camera camera, LightFalloffType falloff, float emissiveBoost)
        {
            var size = new Bindings.LightmapSettings(
                ScenePreview.InitialWidth, ScenePreview.InitialHeight, false, false, false, false);

            return new Bindings.GlimConfig(
                Bindings.CoordinateSystem.Unity,
                ScenePreview.Samples,
                ScenePreview.Samples,
                ScenePreview.Samples,
                ScenePreview.Bounces,
                true,
                s.hardwareRayTracing,
                ScenePreview.ThrottleMs,
                size,
                camera.transform.position,
                camera.transform.forward,
                s.lightProbeSamples,
                falloff,
                s.lightTree,
                s.lightmapMode,
                SkyboxCapture.AmbientIntensity,
                s.indirectMultiplier,
                0.0f,
                emissiveBoost,
                s.ambientOcclusion,
                s.ambientOcclusionRange,
                s.coverageMaxSamples,
                s.coverageMinThreshold,
                s.antiAliasing,
                s.leakDetection);
        }

        /// <summary>Changes whenever something changes that Glim only reads at startup.</summary>
        static int SceneSignature(Scene scene)
        {
            unchecked
            {
                int hash = 17;

                foreach (var l in BakeryReader.FindLights(scene))
                {
                    var kind = BakeryReader.Kind(l);
                    hash = hash * 31 + l.GetHashCode();

                    if (kind == BakeryReader.Point)
                    {
                        var cookie = BakeryReader.Texture(l, "cookie");
                        hash = hash * 31 + BakeryReader.Int(l, "projMode", 0);
                        hash = hash * 31 + (BakeryReader.Bool(l, "realisticFalloff", false) ? 1 : 0);
                        hash = hash * 31 + (cookie ? cookie.GetHashCode() : 0);
                    }
                    else if (kind == BakeryReader.Sky)
                    {
                        var cubemap = BakeryReader.Texture(l, "cubemap");
                        hash = hash * 31 + BakeryReader.Color(l, "color").GetHashCode();
                        hash = hash * 31 + BakeryReader.Float(l, "intensity", 1f).GetHashCode();
                        hash = hash * 31 + (BakeryReader.Bool(l, "hemispherical", false) ? 1 : 0);
                        hash = hash * 31 + (cubemap ? cubemap.GetHashCode() : 0);
                    }
                    else if (kind == BakeryReader.LightMesh && !BakeryReader.AreaLight(l))
                    {
                        var texture = BakeryReader.OptionalTexture(l, "texture");
                        hash = hash * 31 + BakeryReader.Color(l, "color").GetHashCode();
                        hash = hash * 31 + BakeryReader.Float(l, "intensity", 1f).GetHashCode();
                        hash = hash * 31 + (texture ? texture.GetHashCode() : 0);
                        hash = hash * 31 + l.transform.localToWorldMatrix.GetHashCode();
                    }
                }

                var materials = new List<Material>();
                var materialHashes = new Dictionary<Material, int>();
                foreach (var root in scene.GetRootGameObjects())
                {
                    foreach (var r in root.GetComponentsInChildren<MeshRenderer>(false))
                    {
                        if (!r.enabled || !GameObjectUtility.AreStaticEditorFlagsSet(r.gameObject, StaticEditorFlags.ContributeGI))
                        {
                            continue;
                        }

                        var filter = r.GetComponent<MeshFilter>();
                        var mesh = filter ? filter.sharedMesh : null;
                        hash = hash * 31 + r.GetHashCode();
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
                                materialHashes.Add(m, mh);
                            }
                            hash = hash * 31 + mh;
                        }
                    }
                }
                return hash;
            }
        }

        static void DestroyProxies()
        {
            foreach (var proxy in Proxies)
            {
                proxy.Destroy();
            }
            Proxies.Clear();
        }

        // Hidden objects survive script reloads, so clear out anything an interrupted session left
        static void DestroyLeftovers()
        {
            if (_state != State.Idle)
            {
                return;
            }
            foreach (var go in Resources.FindObjectsOfTypeAll<GameObject>())
            {
                if (go && go.name == LightProxy.ObjectName && !EditorUtility.IsPersistent(go))
                {
                    Object.DestroyImmediate(go);
                }
            }
        }
    }
}
