using System.IO;
using UnityEditor;
using UnityEngine;

namespace CardboardPets.EditorTools
{
    /// <summary>
    /// Herramienta de trabajo: deja en Temp/playmode_state.txt si el editor está en modo Play ("playing" / "edit") y
    /// detiene el modo Play cuando aparece el archivo Temp/stop_playmode.flag. Sirve para poder parar el juego antes de
    /// modificar archivos del proyecto (editar scripts con el juego en marcha obliga a recompilar y se pierde el progreso).
    /// No toca nada del juego; los archivos viven en Temp, que Unity y git ignoran.
    /// </summary>
    [InitializeOnLoad]
    public static class PlayModeGuard
    {
        static readonly string TempDir = Path.Combine(Path.GetDirectoryName(Application.dataPath), "Temp");
        static readonly string StateFile = Path.Combine(TempDir, "playmode_state.txt");
        static readonly string StopFlag = Path.Combine(TempDir, "stop_playmode.flag");

        static string lastWritten;

        static PlayModeGuard()
        {
            EditorApplication.update += Poll;
            Poll();
        }

        /// <summary>Estado actual: "playing" si el juego corre (o está por arrancar), "edit" si no.</summary>
        static string CurrentState() => EditorApplication.isPlaying || EditorApplication.isPlayingOrWillChangePlaymode ? "playing" : "edit";

        static void WriteState()
        {
            string state = CurrentState();
            if (state == lastWritten) return;
            try
            {
                Directory.CreateDirectory(TempDir);
                File.WriteAllText(StateFile, state);
                lastWritten = state;
            }
            catch (IOException) { /* se reintenta en el próximo cuadro */ }
        }

        static void Poll()
        {
            if (File.Exists(StopFlag))
            {
                try { File.Delete(StopFlag); } catch (IOException) { return; }
                if (EditorApplication.isPlaying) EditorApplication.isPlaying = false;
            }
            WriteState();                              // se comprueba en cada tic: no depende de eventos que pueden perderse al recargar
        }
    }
}
