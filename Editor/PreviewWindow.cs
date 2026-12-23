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
            window.minSize = new Vector2(260, 170);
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
            if (EditorGUI.EndChangeCheck())
            {
                SceneView.RepaintAll();
            }

            SceneImage.Scale = EditorGUILayout.Slider(
                new GUIContent("Resolution", "Above 1 smooths jagged edges, but is slower"), SceneImage.Scale, 0.25f, 2f);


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

            foreach (var note in BakeryReader.Notes)
            {
                EditorGUILayout.HelpBox(note, MessageType.Warning);
            }
        }
    }
}
