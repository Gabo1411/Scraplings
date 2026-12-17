using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace CardboardPets.EditorTools
{
    /// <summary>
    /// Compila una versión de escritorio de prueba (solo para revisar la interfaz con capturas de UiShotRunner).
    /// Uso: -executeMethod CardboardPets.EditorTools.UiShot.Build -uiShotOut carpeta
    /// </summary>
    public static class UiShot
    {
        public static void Build()
        {
            string outDir = null;
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++) if (args[i] == "-uiShotOut") outDir = args[i + 1];
            if (outDir == null) throw new Exception("falta -uiShotOut");
            Directory.CreateDirectory(outDir);

            var opts = new BuildPlayerOptions
            {
                scenes = new[]
                {
                    "Assets/Scenes/P0_Menu.unity", "Assets/Scenes/P1_Recorte.unity", "Assets/Scenes/P2_Extrusion.unity", "Assets/Scenes/P3_Personalizar.unity",
                    "Assets/Scenes/P3_Accesorios.unity", "Assets/Scenes/P4_Mesa.unity",
                },
                locationPathName = Path.Combine(outDir, "Scraplings.exe"),
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.None,
            };
            var report = BuildPipeline.BuildPlayer(opts);
            Debug.Log("[UiShotBuild] " + report.summary.result + " " + report.summary.totalSize / 1024 + " KB, " + report.summary.totalTime);
            EditorApplication.Exit(report.summary.result == BuildResult.Succeeded ? 0 : 1);
        }
    }
}
