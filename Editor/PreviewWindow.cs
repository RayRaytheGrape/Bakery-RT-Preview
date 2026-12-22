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
            window.minSize = new Vector2(260, 150);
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
                EditorGUILayout.HelpBox("Preview is active", MessageType.Info);
            }

            EditorGUI.BeginChangeCheck();
            ExposureOverlay.Value = EditorGUILayout.Slider("Exposure", ExposureOverlay.Value, 0f, 10f);
            if (EditorGUI.EndChangeCheck())
            {
                SceneView.RepaintAll();
            }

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
