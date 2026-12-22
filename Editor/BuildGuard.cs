using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine.SceneManagement;

namespace BakeryGlimPreview
{
    /// <summary>Closes the preview when a build starts, which includes building or uploading a VRChat world.</summary>
    internal sealed class BuildGuard : IProcessSceneWithReport
    {
        public int callbackOrder
        {
            get { return -1000; }
        }

        public void OnProcessScene(Scene scene, BuildReport report)
        {
            PreviewSession.CloseAndWait();
        }
    }
}
