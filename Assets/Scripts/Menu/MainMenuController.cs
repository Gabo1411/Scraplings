using System.Collections.Generic;
using CardboardPets.Core;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace CardboardPets.Menu
{
    /// <summary>
    /// Menú de inicio: el título en el centro y los botones Jugar, Opciones y Salir. Es provisorio (IMGUI con el tema
    /// común): la interfaz definitiva se hará aparte, pero el flujo ya queda armado.
    /// </summary>
    public class MainMenuController : MonoBehaviour
    {
        enum Page { Main, Options }
        Page page = Page.Main;

        Texture2D kraft, vignette;
        GUIStyle bigButton, titleStyle, titleShadow, subtitle, small;
        float time;

        void Awake()
        {
            var cam = Camera.main;
            if (cam != null)
            {
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.16f, 0.11f, 0.08f);
            }
            kraft = CardboardTextures.CreateFace(512, 3);
            kraft.wrapMode = TextureWrapMode.Repeat;
            vignette = Scenery.CreateVignette(new Color(0.05f, 0.03f, 0.02f, 0.9f), 0.3f, 1.05f);
            Cursor.visible = true;
        }

        void OnDestroy()
        {
            if (kraft != null) Scenery.Kill(kraft);
            if (vignette != null) Scenery.Kill(vignette);
        }

        void Update() { time += Time.unscaledDeltaTime; }

        /// <summary>Herramienta de pruebas: abre la página de opciones.</summary>
        public void ShowOptions() { page = Page.Options; }

        void Styles()
        {
            if (bigButton != null) return;
            bigButton = new GUIStyle(GUI.skin.button) { fontSize = 22, fontStyle = FontStyle.Bold };
            titleStyle = new GUIStyle(GUI.skin.label) { fontSize = 96, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, wordWrap = false };
            titleStyle.normal.textColor = UiTheme.Cream;
            titleShadow = new GUIStyle(titleStyle);
            titleShadow.normal.textColor = new Color(0.12f, 0.07f, 0.03f, 0.9f);
            subtitle = new GUIStyle(GUI.skin.label) { fontSize = 22, alignment = TextAnchor.MiddleCenter, richText = true };
            subtitle.normal.textColor = new Color(0.93f, 0.82f, 0.62f);
            small = new GUIStyle(GUI.skin.label) { fontSize = 13, alignment = TextAnchor.LowerLeft };
            small.normal.textColor = new Color(0.8f, 0.7f, 0.55f, 0.8f);
        }

        void OnGUI()
        {
            // Fondo en píxeles: cartón oscurecido con una viñeta.
            GUI.matrix = Matrix4x4.identity;
            if (Event.current.type == EventType.Repaint)
            {
                var prev = GUI.color;
                GUI.color = new Color(0.42f, 0.33f, 0.25f, 1f);
                float tile = Mathf.Max(Screen.width, Screen.height) / 2.2f;
                GUI.DrawTextureWithTexCoords(new Rect(0, 0, Screen.width, Screen.height), kraft,
                                             new Rect(0f, 0f, Screen.width / tile, Screen.height / tile));
                GUI.color = Color.white;
                GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), vignette, ScaleMode.StretchToFill, true);
                GUI.color = prev;
            }

            float s = UiKit.GuiScale;
            GUI.matrix = Matrix4x4.Scale(new Vector3(s, s, 1f));
            UiKit.BeginUi();
            Styles();
            Vector2 gs = UiKit.ScreenGui;

            // Título: sube y baja apenas, como un cartel colgado.
            float bob = Mathf.Sin(time * 1.6f) * 3f;
            var tr = new Rect(0f, gs.y * 0.14f + bob, gs.x, 120f);
            GUI.Label(new Rect(tr.x + 4f, tr.y + 5f, tr.width, tr.height), "Scraplings", titleShadow);
            GUI.Label(tr, "Scraplings", titleStyle);
            GUI.Label(new Rect(0f, tr.yMax - 4f, gs.x, 34f), "criaturas de cartón hechas a mano", subtitle);

            if (page == Page.Main) DrawMain(gs); else DrawOptions(gs);

            GUI.Label(new Rect(14f, gs.y - 30f, 300f, 22f), "v" + Application.version, small);
            UiKit.EndUi();
        }

        void DrawMain(Vector2 gs)
        {
            const float w = 300f, h = 56f, gap = 14f;
            float x = (gs.x - w) * 0.5f, y = gs.y * 0.5f + 40f;

            int count = CreatureStore.Count;
            string playLabel = count > 0 ? "Jugar" : "Empezar";
            if (GUI.Button(new Rect(x, y, w, h), playLabel, bigButton)) Play();
            if (new Rect(x, y, w, h).Contains(Event.current.mousePosition))
                UiKit.Hint(count > 0 ? $"Volver a la mesa · {count} {(count == 1 ? "criatura te espera" : "criaturas te esperan")}" : "Hacer tu primera criatura en el taller");

            if (GUI.Button(new Rect(x, y + (h + gap), w, h), "Opciones", bigButton)) page = Page.Options;
            if (GUI.Button(new Rect(x, y + 2 * (h + gap), w, h), "Salir", bigButton)) Quit();
        }

        void DrawOptions(Vector2 gs)
        {
            const float w = 420f, h = 270f;
            var panel = new Rect((gs.x - w) * 0.5f, gs.y * 0.5f + 10f, w, h);
            GUI.Box(panel, "Opciones");
            GUILayout.BeginArea(new Rect(panel.x + 16f, panel.y + 42f, panel.width - 32f, panel.height - 58f));

            GUILayout.BeginHorizontal();
            GUILayout.Label($"Tamaño de la interfaz: {UiKit.UserScale * 100f:0}%", GUILayout.Width(250f));
            if (GUILayout.Button("A−", GUILayout.Width(44f), GUILayout.Height(30f))) UiKit.UserScale -= 0.1f;
            if (GUILayout.Button("A+", GUILayout.Width(44f), GUILayout.Height(30f))) UiKit.UserScale += 0.1f;
            GUILayout.EndHorizontal();

            GUILayout.Space(8f);
            bool full = Screen.fullScreen;
            if (GUILayout.Button(full ? "Pantalla completa: sí" : "Pantalla completa: no", GUILayout.Height(32f)))
            {
                if (full) Screen.fullScreenMode = FullScreenMode.Windowed;
                else Screen.SetResolution(Screen.currentResolution.width, Screen.currentResolution.height, FullScreenMode.FullScreenWindow);
            }

            GUILayout.Space(8f);
            if (GUILayout.Button("Borrar la partida guardada", GUILayout.Height(32f)))
                UiKit.Confirm("Borrar la partida", "Se borran todas tus criaturas y accesorios. No se puede deshacer.", "Borrar", EraseSave);

            GUILayout.FlexibleSpace();
            if (GUILayout.Button("Volver", GUILayout.Height(36f)) || (Event.current.type == EventType.KeyDown && Event.current.keyCode == KeyCode.Escape && !UiKit.ModalOpen))
                page = Page.Main;
            GUILayout.EndArea();
        }

        static void EraseSave()
        {
            CreatureStore.Clear();
            AccessoryStore.Restore(new List<AccessoryData>());
            SaveSystem.DeleteSave();
            UiKit.Toast("Partida borrada");
        }

        /// <summary>Con criaturas guardadas va a la mesa; si no hay ninguna, a hacer la primera en el taller.</summary>
        void Play()
        {
            if (CreatureStore.Count > 0) SceneManager.LoadScene(SceneNames.Mesa);
            else { ShapeStore.Clear(); SceneManager.LoadScene(SceneNames.Recorte); }
        }

        static void Quit()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }
    }
}
