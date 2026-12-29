using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace CardboardPets.EditorTools
{
    /// <summary>
    /// Build para el navegador (la que se sube a itch.io). Desde el menú o por consola:
    /// -batchmode -executeMethod CardboardPets.EditorTools.WebBuild.Build -webOut CARPETA
    /// </summary>
    public static class WebBuild
    {
        [MenuItem("Scraplings/Build web (itch.io)")]
        public static void Build()
        {
            var args = System.Environment.GetCommandLineArgs();
            int i = System.Array.IndexOf(args, "-webOut");
            string outDir = i >= 0 && i + 1 < args.Length ? args[i + 1] : Path.Combine("Builds", "Web");

            string company = PlayerSettings.companyName, product = PlayerSettings.productName;
            PlayerSettings.productName = "Scraplings";
            PlayerSettings.companyName = "Scraplings";
            PlayerSettings.WebGL.template = "PROJECT:Scraplings";
            PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Brotli;  // pesa menos que gzip (el ZIP queda bajo 10 MB)
            PlayerSettings.WebGL.decompressionFallback = false;     // itch.io reconoce los .br y los sirve como corresponde

            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray(),
                locationPathName = outDir,
                target = BuildTarget.WebGL,
            });

            PlayerSettings.productName = product;
            PlayerSettings.companyName = company;

            var r = report.summary;
            Debug.Log($"[WebBuild] {r.result} · {r.totalErrors} errores · {r.totalSize / (1024 * 1024)} MB · {outDir}");
            if (Application.isBatchMode) EditorApplication.Exit(r.result == BuildResult.Succeeded ? 0 : 1);
        }
    }
}
