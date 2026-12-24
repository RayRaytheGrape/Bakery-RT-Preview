using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace BakeryGlimPreview
{
    public class PreviewWindow : EditorWindow
    {
        [MenuItem("Bakery/Glim Preview", false, 200)]
        static void Open()
        {
            var window = GetWindow<PreviewWindow>("Glim Preview");
            window.minSize = new Vector2(260, 260);
        }

        void OnInspectorUpdate()
        {
            // keeps the button in step when the preview is closed with Escape
            Repaint();
        }

        void OnGUI()
        {
            GUILayout.Space(4);
            bool open = PreviewSession.IsOpen;

            if (GUILayout.Button(open ? "Close Preview" : "Open Preview", GUILayout.Height(28)))
            {
                if (open)
                {
                    PreviewSession.Close();
                }
                else
                {
                    PreviewSession.Open();
                }
                GUIUtility.ExitGUI();
            }

            if (open)
            {
                var stats = SceneImage.Stats;
                EditorGUILayout.HelpBox(stats.samples == 0
                    ? "Starting..."
                    : "Preview is active (" + stats.sample + "/" + stats.samples + " samples)", MessageType.Info);
            }

            PreviewSession.Quality = (Quality)EditorGUILayout.EnumPopup(
                new GUIContent("Quality", "Higher has sharper textures and less grain, but takes longer and uses more graphics memory"),
                PreviewSession.Quality);

            EditorGUI.BeginChangeCheck();
            SceneImage.Exposure = EditorGUILayout.Slider("Exposure", SceneImage.Exposure, 0f, 10f);
            SceneImage.Compare = EditorGUILayout.Slider(
                new GUIContent("Compare", "Slides the preview away to show the scene with its last bake"), SceneImage.Compare, 0f, 1f);
            if (EditorGUI.EndChangeCheck())
            {
                SceneView.RepaintAll();
            }

            SceneImage.Scale = EditorGUILayout.Slider(
                new GUIContent("Resolution", "Above 1 smooths jagged edges, but is slower"), SceneImage.Scale, 0.25f, 2f);

            PreviewSession.Show = (Parts)EditorGUILayout.EnumFlagsField(
                new GUIContent("Show", "Turn off textures to see only the lighting, or lights, sky or glowing materials to see what each one adds"),
                PreviewSession.Show);

            PreviewSession.AutoRefresh = EditorGUILayout.Toggle(
                new GUIContent("Auto refresh", "Restarts the preview when geometry, materials, the sky or Light Meshes change"),
                PreviewSession.AutoRefresh);

            using (new EditorGUI.DisabledScope(!open))
            {
                if (GUILayout.Button("Refresh"))
                {
                    PreviewSession.Refresh();
                }
            }
            using (new EditorGUI.DisabledScope(!open || !SceneImage.HasImage))
            {
                if (GUILayout.Button("Save Picture"))
                {
                    SavePicture();
                    GUIUtility.ExitGUI();
                }
            }

            if (PreviewSession.Show != PreviewSession.Everything)
            {
                EditorGUILayout.HelpBox("Some parts are turned off under Show, so this isn't the full lighting.", MessageType.Info);
            }

            foreach (var note in BakeryReader.Notes)
            {
                EditorGUILayout.HelpBox(note, MessageType.Warning);
            }
        }

        static void SavePicture()
        {
            var png = SceneImage.ToPng();
            var path = EditorUtility.SaveFilePanel("Save Picture",
                Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Bakery preview", "png");
            if (string.IsNullOrEmpty(path))
            {
                return;
            }
            try
            {
                File.WriteAllBytes(path, png);
            }
            catch (Exception e)
            {
                EditorUtility.DisplayDialog("Save Picture", "The picture couldn't be saved: " + e.Message, "OK");
            }
        }
    }
}
