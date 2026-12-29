using System;
#if UNITY_WEBGL && !UNITY_EDITOR
using System.Runtime.InteropServices;
#endif
using UnityEngine;

namespace CardboardPets
{
    /// <summary>
    /// Lo que cambia cuando el juego corre en el navegador: dónde se guarda y cómo salen y entran los archivos.
    /// La parte en JavaScript está en Assets/Plugins/WebGL/WebBridge.jslib.
    /// </summary>
    public class WebBridge : MonoBehaviour
    {
#if UNITY_WEBGL && !UNITY_EDITOR
        public static bool IsWeb => true;

        /// <summary>La fuente de la web solo trae los caracteres básicos: flechas y signos se cambian por parecidos.</summary>
        public static string Safe(string s) => s.Replace("\u25b6", "\u00bb").Replace("\u25c0", "\u00ab").Replace("\u25ba", "+").Replace("\u25bc", "-")
                                                .Replace("\u2212", "-").Replace("\u2026", "...").Replace("\u2192", ">");

        // Carpeta fija: la normal cambia con cada dirección, y en itch.io cada versión subida tiene la suya (se perdería la partida).
        public static string DataRoot => "/idbfs/Scraplings";

        [DllImport("__Internal")] static extern void ScrapSync();
        [DllImport("__Internal")] static extern void ScrapDownload(string fileName, byte[] data, int length);
        [DllImport("__Internal")] static extern void ScrapPickFile(string target, string accept, int maxBytes);

        /// <summary>Lleva al navegador lo recién escrito (si no, se pierde al cerrar la pestaña).</summary>
        public static void Flush() => ScrapSync();

        public static void Download(string fileName, byte[] data) => ScrapDownload(fileName, data, data.Length);

        public static void PickFile(string accept, int maxBytes, Action<string, byte[]> done)
        {
            onFile = done;
            ScrapPickFile(Ensure(), accept, maxBytes);
        }

        static WebBridge instance;
        static Action<string, byte[]> onFile;

        static string Ensure()
        {
            if (instance == null)
            {
                var go = new GameObject("WebBridge");
                DontDestroyOnLoad(go);
                instance = go.AddComponent<WebBridge>();
            }
            return instance.name;
        }

        // Los llama la página. payload = "contenido en base64|nombre del archivo".
        void OnFile(string payload)
        {
            var done = onFile;
            onFile = null;
            int cut = payload.IndexOf('|');
            if (done == null || cut < 0) return;
            done(payload.Substring(cut + 1), Convert.FromBase64String(payload.Substring(0, cut)));
        }
#else
        public static bool IsWeb => false;
        public static string Safe(string s) => s;
        public static string DataRoot => Application.persistentDataPath;
        public static void Flush() { }
        public static void Download(string fileName, byte[] data) { }
        public static void PickFile(string accept, int maxBytes, Action<string, byte[]> done) { }
#endif
    }
}
