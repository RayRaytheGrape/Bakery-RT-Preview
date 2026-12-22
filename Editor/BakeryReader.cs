using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace BakeryGlimPreview
{
    /// <summary>
    /// Reads Bakery components by field name, so this package contains no Bakery code
    /// and doesn't need a reference to Bakery's assemblies.
    /// </summary>
    internal static class BakeryReader
    {
        public const string Direct = "BakeryDirectLight";
        public const string Point = "BakeryPointLight";
        public const string Sky = "BakerySkyLight";
        public const string LightMesh = "BakeryLightMesh";

        // BakeryPointLight.projMode
        public const int ProjOmni = 0;
        public const int ProjCookie = 1;
        public const int ProjCubemap = 2;
        public const int ProjIes = 3;
        public const int ProjCone = 4;

        /// <summary>Things the preview can't show for this scene, listed in the window.</summary>
        public static readonly List<string> Notes = new List<string>();

        public static void Note(string message)
        {
            if (!Notes.Contains(message))
            {
                Notes.Add(message);
            }
        }

        /// <summary>The Unity area light a Light Mesh is attached to, if that's how it's set up.</summary>
        public static Light AreaLight(MonoBehaviour source)
        {
            var light = source.GetComponent<Light>();
            return light && (light.type == LightType.Rectangle || light.type == LightType.Disc) ? light : null;
        }

        /// <summary>Active, enabled Bakery lights in the scene. Glim only looks at the active scene too.</summary>
        public static List<MonoBehaviour> FindLights(Scene scene)
        {
            var result = new List<MonoBehaviour>();
            foreach (var root in scene.GetRootGameObjects())
            {
                foreach (var mb in root.GetComponentsInChildren<MonoBehaviour>(false))
                {
                    // null when the script is missing
                    if (!mb || !mb.enabled)
                    {
                        continue;
                    }

                    var name = mb.GetType().Name;
                    if (name == Direct || name == Point || name == Sky || name == LightMesh)
                    {
                        result.Add(mb);
                    }
                }
            }
            return result;
        }

        public static string Kind(MonoBehaviour mb)
        {
            return mb.GetType().Name;
        }

        public static float Float(MonoBehaviour mb, string field, float fallback)
        {
            var v = Raw(mb, field);
            return v == null ? fallback : Convert.ToSingle(v);
        }

        public static int Int(MonoBehaviour mb, string field, int fallback)
        {
            // also converts enums
            var v = Raw(mb, field);
            return v == null ? fallback : Convert.ToInt32(v);
        }

        public static bool Bool(MonoBehaviour mb, string field, bool fallback)
        {
            var v = Raw(mb, field);
            return v is bool ? (bool)v : fallback;
        }

        public static Color Color(MonoBehaviour mb, string field)
        {
            var v = Raw(mb, field);
            return v is Color ? (Color)v : UnityEngine.Color.white;
        }

        public static Texture Texture(MonoBehaviour mb, string field)
        {
            var t = Raw(mb, field) as Texture;
            return t ? t : null;
        }

        public static Texture OptionalTexture(MonoBehaviour mb, string field)
        {
            var t = Get(mb, field) as Texture;
            return t ? t : null;
        }

        /// <summary>Finds Bakery's hidden settings object, which holds the bounce count and boosts.</summary>
        public static MonoBehaviour FindSettings(Scene scene)
        {
            foreach (var root in scene.GetRootGameObjects())
            {
                foreach (var mb in root.GetComponentsInChildren<MonoBehaviour>(true))
                {
                    if (mb && mb.GetType().Name == "ftLightmapsStorage")
                    {
                        return mb;
                    }
                }
            }
            return null;
        }

        public static float Setting(MonoBehaviour settings, string field, float fallback)
        {
            var v = settings ? Get(settings, field) : null;
            return v == null ? fallback : Convert.ToSingle(v);
        }

        static FieldInfo _bakeInProgress;
        static bool _searched;

        public static bool IsBakeryRendering
        {
            get
            {
                if (!_searched)
                {
                    _searched = true;
                    foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
                    {
                        var type = assembly.GetType("ftRenderLightmap", false);
                        if (type != null)
                        {
                            _bakeInProgress = type.GetField("bakeInProgress", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                            break;
                        }
                    }
                }
                return _bakeInProgress != null && _bakeInProgress.FieldType == typeof(bool) && (bool)_bakeInProgress.GetValue(null);
            }
        }

        static object Get(MonoBehaviour mb, string field)
        {
            var info = mb.GetType().GetField(field, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            return info == null ? null : info.GetValue(mb);
        }

        static object Raw(MonoBehaviour mb, string field)
        {
            var info = mb.GetType().GetField(field, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (info == null)
            {
                Note(Kind(mb) + " has no '" + field + "' setting in this Bakery version, so a default is used.");
                return null;
            }
            return info.GetValue(mb);
        }
    }
}
