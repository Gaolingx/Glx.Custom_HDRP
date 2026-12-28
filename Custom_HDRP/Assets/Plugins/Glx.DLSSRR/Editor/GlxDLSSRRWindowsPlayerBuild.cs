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

            Build(outputDirectory, BuildOptions.Development);
        }

        [MenuItem("Tools/DLSS-RR/Build Windows Release Player")]
        private static void BuildWindowsReleasePlayer()
        {
            var outputDirectory = EditorUtility.SaveFolderPanel("Build Windows Release Player", "", "DLSSRR-Windows");
            if (string.IsNullOrEmpty(outputDirectory))
                return;

            Build(outputDirectory, BuildOptions.None);
        }

        public static void BuildBatch()
        {
            var output = System.Environment.GetEnvironmentVariable("DLSSRR_BUILD_DIR");
            if (string.IsNullOrWhiteSpace(output) || !System.IO.Path.IsPathRooted(output))
                throw new UnityEditor.Build.BuildFailedException("Set DLSSRR_BUILD_DIR to a new absolute directory outside the repository.");
            output = System.IO.Path.GetFullPath(output);
            var repo = System.IO.Directory.GetParent(Application.dataPath).Parent.FullName;
            if ((output + "\\").StartsWith(repo + "\\", System.StringComparison.OrdinalIgnoreCase) || System.IO.Directory.Exists(output))
                throw new UnityEditor.Build.BuildFailedException("Expected a new external build directory: " + output);
            var configuration = System.Environment.GetEnvironmentVariable("DLSSRR_BUILD_CONFIG");
            BuildOptions options;
            if (configuration == "Development")
                options = BuildOptions.Development;
            else if (configuration == "Release" || configuration == "NonDevelopment")
                options = BuildOptions.None;
            else
                throw new UnityEditor.Build.BuildFailedException("DLSSRR_BUILD_CONFIG must be Development or Release.");
            System.IO.Directory.CreateDirectory(output);
            Build(output, options);
        }

        private static void Build(string outputDirectory, BuildOptions flags)
        {
            var options = new BuildPlayerOptions
            {
                scenes = EditorBuildSettings.scenes.Where(scene => scene.enabled).Select(scene => scene.path).ToArray(),
                locationPathName = System.IO.Path.Combine(outputDirectory, "GlxDLSSRR.exe"),
                target = BuildTarget.StandaloneWindows64,
                options = flags
            };
            if (options.scenes.Length == 0)
                throw new UnityEditor.Build.BuildFailedException("No enabled build scenes.");
            Debug.Log($"DLSS-RR Windows Player: {flags}, {options.locationPathName}, scenes={string.Join(",", options.scenes)}");
            BuildReport report = BuildPipeline.BuildPlayer(options);
            Debug.Log($"DLSS-RR Windows Player build result: {report.summary.result}");
            if (report.summary.result != BuildResult.Succeeded)
                throw new UnityEditor.Build.BuildFailedException(report.summary.result.ToString());
        }
    }
}
