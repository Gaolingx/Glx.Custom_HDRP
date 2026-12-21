using UnityEditor;
using System.Linq;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Glx.DLSSRR.Editor
{
    internal static class GlxDLSSRRWindowsPlayerBuild
    {
        [MenuItem("Tools/DLSS-RR/Build Windows Development Player")]
        private static void BuildWindowsDevelopmentPlayer()
        {
            var outputDirectory = EditorUtility.SaveFolderPanel("Build Windows Development Player", "", "DLSSRR-Windows");
            if (string.IsNullOrEmpty(outputDirectory))
                return;

            var options = new BuildPlayerOptions
            {
                scenes = EditorBuildSettings.scenes.Where(scene => scene.enabled).Select(scene => scene.path).ToArray(),
                locationPathName = System.IO.Path.Combine(outputDirectory, "GlxDLSSRR.exe"),
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.Development
            };
            BuildReport report = BuildPipeline.BuildPlayer(options);
            Debug.Log($"DLSS-RR Windows Player build result: {report.summary.result}");
        }
    }
}
