// The structs and imports match Glim's own bindings (z3y, MIT license). See ThirdParty/README.md
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using UnityEngine;

namespace BakeryGlimPreview
{
    /// <summary>Runs Glim's renderer from this package's own DLL, on a background thread.</summary>
    internal static class NativeRenderer
    {
        const string Dll = "bakery_glim_preview";
        const CallingConvention Cdecl = CallingConvention.Cdecl;

        [StructLayout(LayoutKind.Sequential)]
        public struct ImageSettings
        {
            public uint width;
            public uint height;
            [MarshalAs(UnmanagedType.I1)] public bool dilate;
            [MarshalAs(UnmanagedType.I1)] public bool denoise;
            [MarshalAs(UnmanagedType.I1)] public bool fixSeams;
            [MarshalAs(UnmanagedType.I1)] public bool discard;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct NativeString
        {
            public IntPtr raw;
            public uint length;

            public override string ToString()
            {
                return raw == IntPtr.Zero || length == 0 ? "" : Marshal.PtrToStringAnsi(raw, (int)length);
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        struct LogMessage
        {
            public uint type; // 0 info, 1 error, 2 progress
            public float progress;
            public NativeString text;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct ProbeData
        {
            public IntPtr probes;
            public uint count;
        }

        [UnmanagedFunctionPointer(Cdecl)] delegate void LogCallback(LogMessage message);
        [UnmanagedFunctionPointer(Cdecl)] delegate void ProbeCallback(ProbeData data);

        [StructLayout(LayoutKind.Sequential)]
        struct Config
        {
            public uint coordinateSystem;
            [MarshalAs(UnmanagedType.I1)] public bool isPreview;
            [MarshalAs(UnmanagedType.I1)] public bool validationLayers;
            [MarshalAs(UnmanagedType.I1)] public bool seamsDebug;
            [MarshalAs(UnmanagedType.I1)] public bool hardwareRayTracing;
            public uint throttleMs;
            public int deviceIndex;
            public ImageSettings previewSettings;
            public Vector3 cameraPosition;
            public Vector3 cameraForward;
            public LogCallback log;
            public ProbeCallback probes;
            public uint probeSamples;
            public uint falloff;
            [MarshalAs(UnmanagedType.I1)] public bool lightTree;
            public uint directSamples;
            public uint emissionSamples;
            public uint indirectSamples;
            public uint bounces;
            public uint lightmapMode;
            public float skyIntensity;
            public float indirectIntensity;
            public float probeDeringing;
            public float emissiveMultiplier;
            public float aoIntensity;
            public float aoRange;
            public uint coverageMaxSamples;
            public float coverageMinThreshold;
            [MarshalAs(UnmanagedType.I1)] public bool antialiasing;
            [MarshalAs(UnmanagedType.I1)] public bool leakDetection;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct NativeMesh
        {
            public IntPtr vertices;
            public IntPtr normals;
            public IntPtr atlasUVs;
            public IntPtr mainUVs;
            public IntPtr tangents;
            public IntPtr indices;
            public uint vertexCount;
            public uint indexCount;
            public uint page;
            [MarshalAs(UnmanagedType.I1)] public bool backfaceGI;
            [MarshalAs(UnmanagedType.I1)] public bool emissive;
            [MarshalAs(UnmanagedType.I1)] public bool fixSeams;
            [MarshalAs(UnmanagedType.I1)] public bool transparent;
            [MarshalAs(UnmanagedType.I1)] public bool noShadows;
            public int alphaIndex;
            [MarshalAs(UnmanagedType.I1)] public bool alphaWrap;
            public float cutoff;
            [MarshalAs(UnmanagedType.I1)] public bool alphaBlend;
            public float alphaIntensity;
            public float transmission;
            public float emissionMultiplier;
            [MarshalAs(UnmanagedType.I1)] public bool shadowTerminator;
        }

        public const byte Directional = 0;
        public const byte Point = 1;
        public const byte Spot = 2;
        public const byte Area = 3;
        public const byte Disc = 4;
        public const uint NoCookie = uint.MaxValue;

        [StructLayout(LayoutKind.Sequential)]
        public struct LightData
        {
            public Vector3 position;
            public byte type;
            public byte castShadows;
            public byte mixed;
            public sbyte occlusionChannel;
            public Vector3 direction;
            public float range;
            public Vector3 color;
            public float radiusOrAngle;
            public float innerPercent;
            public float outerAngle;
            public Vector2 size;
            public Vector3 up;
            public uint cookie;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct ViewSettings
        {
            public uint samples;
            public uint bounces;
            public uint throttleMs;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct View
        {
            public Vector3 position;
            public Vector3 forward;
            public Vector3 up;
            public float fieldOfView;
            public float orthographicSize; // 0 means perspective
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct Frame
        {
            public IntPtr pixels; // RGBA16F, linear, top row first
            public uint width;
            public uint height;
            public ulong id;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct Stats
        {
            public uint sample;
            public uint samples;
            public uint width;
            public uint height;
            public uint lights;
            [MarshalAs(UnmanagedType.I1)] public bool hardwareRayTracing;
        }

        [DllImport(Dll, CallingConvention = Cdecl)] static extern IntPtr app_new(Config config, NativeString outputFolder);
        [DllImport(Dll, CallingConvention = Cdecl)] static extern void app_run(IntPtr app);
        [DllImport(Dll, CallingConvention = Cdecl)] static extern void app_request_cancel();
        [DllImport(Dll, CallingConvention = Cdecl)] static extern void app_destroy(IntPtr app);
        [DllImport(Dll, CallingConvention = Cdecl)] static extern void app_add_mesh(IntPtr app, NativeMesh mesh);
        [DllImport(Dll, CallingConvention = Cdecl)] static extern void app_add_light(IntPtr app, LightData light);
        [DllImport(Dll, CallingConvention = Cdecl)] static extern void app_upload_lights(IntPtr app);
        [DllImport(Dll, CallingConvention = Cdecl)] [return: MarshalAs(UnmanagedType.I1)] static extern bool app_clear_lights(IntPtr app);
        [DllImport(Dll, CallingConvention = Cdecl)] static extern void app_add_light_cookie(IntPtr app, Color32[] pixels, uint bytes, uint width, uint height);
        [DllImport(Dll, CallingConvention = Cdecl)] static extern void app_add_alpha_texture(IntPtr app, byte[] pixels, uint bytes, uint width, uint height);
        [DllImport(Dll, CallingConvention = Cdecl)] static extern void app_set_skybox(IntPtr app, Color[] pixels, uint floats, uint width, uint height);
        [DllImport(Dll, CallingConvention = Cdecl)] static extern void app_add_lightmap_group(IntPtr app, ImageSettings settings,
            byte[] albedo, uint albedoBytes, byte[] emission, uint emissionBytes, NativeString a, NativeString b, NativeString c);
        [DllImport(Dll, CallingConvention = Cdecl)] static extern void app_preview_set_settings(ViewSettings settings);
        [DllImport(Dll, CallingConvention = Cdecl)] static extern void app_preview_set_camera(View view);
        [DllImport(Dll, CallingConvention = Cdecl)] static extern void app_preview_resize(uint width, uint height);
        [DllImport(Dll, CallingConvention = Cdecl)] [return: MarshalAs(UnmanagedType.I1)] static extern bool app_preview_acquire_frame(out Frame frame);
        [DllImport(Dll, CallingConvention = Cdecl)] static extern void app_preview_release_frame();
        [DllImport(Dll, CallingConvention = Cdecl)] static extern void app_preview_get_stats(out Stats stats);

        // the renderer keeps these for as long as it runs, so they must never be collected
        static readonly LogCallback OnLog = Log;
        static readonly ProbeCallback OnProbes = delegate { };

        static readonly object Gate = new object();
        static Thread _thread;
        static IntPtr _app;
        static volatile bool _cancel;
        static volatile string _error;

        /// <summary>True until the background thread has completely finished.</summary>
        public static bool IsAlive
        {
            get { return _thread != null && _thread.IsAlive; }
        }

        /// <summary>The first error of the last run, or null.</summary>
        public static string Error
        {
            get { return _error; }
        }

        public static void Start(SceneData scene, ViewSettings settings)
        {
            if (IsAlive)
            {
                throw new InvalidOperationException("The renderer is already running.");
            }

            _cancel = false;
            _error = null;
            var config = new Config
            {
                coordinateSystem = 1, // Unity
                isPreview = true,
                hardwareRayTracing = true, // falls back to compute shaders by itself
                throttleMs = settings.throttleMs,
                deviceIndex = -1, // best device
                previewSettings = new ImageSettings { width = 512, height = 512 },
                cameraForward = Vector3.forward,
                log = OnLog,
                probes = OnProbes,
                probeSamples = 1,
                falloff = scene.unityFalloff ? 1u : 0u,
                lightTree = true,
                directSamples = settings.samples,
                emissionSamples = settings.samples,
                indirectSamples = settings.samples,
                bounces = settings.bounces,
                skyIntensity = 1f,
                indirectIntensity = 1f,
                emissiveMultiplier = scene.emissiveBoost,
                aoRange = 1f,
                coverageMaxSamples = 4,
                coverageMinThreshold = 0.05f,
                antialiasing = true,
                leakDetection = true,
            };

            _thread = new Thread(delegate () { Run(scene, config); });
            _thread.IsBackground = true;
            _thread.Name = "Bakery Glim Preview";
            _thread.Start();
        }

        /// <summary>Asks the renderer to stop, and optionally waits until it has.</summary>
        public static void Stop(int waitMs)
        {
            if (!IsAlive)
            {
                return;
            }

            // The flag comes first: the renderer clears its own cancel request while it starts up
            _cancel = true;
            try
            {
                app_request_cancel();
            }
            catch (Exception e)
            {
                Fail(e.Message);
            }

            if (waitMs > 0 && !_thread.Join(waitMs))
            {
                Debug.LogError("Bakery Glim Preview: the renderer is taking too long to stop.");
            }
        }

        /// <summary>Sends lights to the running renderer. The number of lights must stay the same.</summary>
        public static void UpdateLights(List<LightData> lights)
        {
            lock (Gate)
            {
                if (_app == IntPtr.Zero || !app_clear_lights(_app))
                {
                    return; // still starting, or still reading the previous lights
                }
                foreach (var light in lights)
                {
                    app_add_light(_app, light);
                }
                app_upload_lights(_app);
            }
        }

        public delegate void FrameHandler(Frame frame);

        /// <summary>Sends the camera, then passes on the newest image if there is one.</summary>
        public static bool Exchange(ViewSettings settings, View view, uint width, uint height, out Stats stats, FrameHandler onFrame)
        {
            stats = new Stats();
            lock (Gate)
            {
                if (_app == IntPtr.Zero)
                {
                    return false;
                }

                app_preview_set_settings(settings);
                app_preview_set_camera(view);
                app_preview_resize(width, height);
                app_preview_get_stats(out stats);

                Frame frame;
                if (!app_preview_acquire_frame(out frame))
                {
                    return false;
                }
                try
                {
                    onFrame(frame);
                }
                finally
                {
                    app_preview_release_frame();
                }
                return true;
            }
        }

        static void Run(SceneData scene, Config config)
        {
            IntPtr app = IntPtr.Zero;
            try
            {
                app = app_new(config, new NativeString());
                if (app == IntPtr.Zero)
                {
                    Fail("The renderer couldn't start. Check that your graphics driver is up to date.");
                    return;
                }

                Upload(app, scene);
                if (_cancel || _error != null)
                {
                    return;
                }

                lock (Gate)
                {
                    _app = app;
                }
                app_run(app);
            }
            catch (Exception e)
            {
                Fail(e.Message);
            }
            finally
            {
                // the main thread only uses the app while it holds the lock
                lock (Gate)
                {
                    _app = IntPtr.Zero;
                }
                if (app != IntPtr.Zero)
                {
                    app_destroy(app);
                }
            }
        }

        static void Upload(IntPtr app, SceneData scene)
        {
            foreach (var page in scene.pages)
            {
                var settings = new ImageSettings { width = (uint)page.size, height = (uint)page.size };
                app_add_lightmap_group(app, settings, page.albedo, (uint)page.albedo.Length, page.emission, (uint)page.emission.Length,
                    new NativeString(), new NativeString(), new NativeString());
                page.albedo = null;
                page.emission = null;
            }

            foreach (var mesh in scene.meshes)
            {
                AddMesh(app, mesh);
            }
            scene.meshes.Clear();

            foreach (var light in scene.lights)
            {
                app_add_light(app, light);
            }
            foreach (var cookie in scene.cookies)
            {
                app_add_light_cookie(app, cookie.pixels, (uint)cookie.pixels.Length * 4, (uint)cookie.width, (uint)cookie.height);
            }
            foreach (var alpha in scene.alphas)
            {
                app_add_alpha_texture(app, alpha.pixels, (uint)alpha.pixels.Length, (uint)alpha.width, (uint)alpha.height);
            }
            app_set_skybox(app, scene.sky, (uint)scene.sky.Length * 4, (uint)scene.skySize, (uint)scene.skySize);
        }

        static void AddMesh(IntPtr app, MeshData mesh)
        {
            var pins = new List<GCHandle>(6);
            try
            {
                app_add_mesh(app, new NativeMesh
                {
                    vertices = Pin(pins, mesh.vertices),
                    normals = Pin(pins, mesh.normals),
                    atlasUVs = Pin(pins, mesh.atlasUVs),
                    mainUVs = Pin(pins, mesh.mainUVs),
                    tangents = Pin(pins, mesh.tangents),
                    indices = Pin(pins, mesh.indices),
                    vertexCount = (uint)mesh.vertices.Length,
                    indexCount = (uint)mesh.indices.Length,
                    page = (uint)mesh.page,
                    backfaceGI = mesh.backfaceGI,
                    emissive = mesh.emissive,
                    transparent = mesh.transparent,
                    noShadows = mesh.noShadows,
                    alphaIndex = mesh.alphaIndex,
                    alphaWrap = mesh.alphaWrap,
                    cutoff = mesh.cutoff,
                    alphaBlend = mesh.alphaBlend,
                    alphaIntensity = mesh.alphaIntensity,
                    emissionMultiplier = 1f,
                    shadowTerminator = true,
                });
            }
            finally
            {
                foreach (var pin in pins)
                {
                    pin.Free();
                }
            }
        }

        static IntPtr Pin(List<GCHandle> pins, Array array)
        {
            var handle = GCHandle.Alloc(array, GCHandleType.Pinned);
            pins.Add(handle);
            return handle.AddrOfPinnedObject();
        }

        static void Log(LogMessage message)
        {
            if (message.type == 1)
            {
                Fail(message.text.ToString());
            }
        }

        static void Fail(string error)
        {
            if (_error == null)
            {
                _error = error;
            }
            Debug.LogError("Bakery Glim Preview: " + error);
        }
    }
}
