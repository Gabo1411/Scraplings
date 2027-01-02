using System.Collections.Generic;
using CardboardPets.Core;
using CardboardPets.Table;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace CardboardPets.Menu
{
    /// <summary>
    /// Menú de inicio: la mesa de juegos de fondo, en tiempo real (criaturas deambulando, la pelota rodando, la cámara
    /// moviéndose sola), con el título encima y los botones abajo. Es provisorio (IMGUI con el tema común): la interfaz
    /// definitiva se hará aparte, pero el flujo ya queda armado.
    /// </summary>
    public class MainMenuController : MonoBehaviour
    {
        enum Page { Main, Options }
        Page page = Page.Main;

        Texture2D shade, titleArt;
        GUIStyle bigButton, mediumButton, subtitle, small;
        float time;

        // Entrada y salida con fundido.
        const float FadeIn = 1.0f, FadeOut = 0.5f;
        bool leaving;
        float leaveT;
        string leaveScene;

        void Awake()
        {
            // La mesa corre de fondo: el mismo código del juego, en modo menú (sin interfaz y sin tocar la partida). Se crea
            // desactivada para poder marcarla como "de menú" antes de que arranque.
            var back = new GameObject("MesaDeFondo");
            back.transform.SetParent(transform, false);
            back.SetActive(false);
            back.AddComponent<TableController>().menuMode = true;
            back.SetActive(true);

            // Sombreado suave arriba y abajo para que el título y los botones se lean sobre la escena.
            shade = Scenery.CreateVignette(new Color(0.04f, 0.025f, 0.015f, 0.8f), 0.55f, 1.15f);
            Cursor.visible = true;

            // El nombre en letras de cartón, el mismo de la cabecera de la página de itch.io (un PNG guardado como bytes,
            // para que Unity no lo reescale ni lo comprima al importarlo).
            var art = Resources.Load<TextAsset>("TituloScraplings");
            if (art != null)
            {
                titleArt = new Texture2D(2, 2, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear };
                titleArt.LoadImage(art.bytes);
            }
        }

        void OnDestroy()
        {
            if (shade != null) Scenery.Kill(shade);
            if (titleArt != null) Scenery.Kill(titleArt);
        }

        void Update()
        {
            time += Time.unscaledDeltaTime;
            if (leaving)
            {
                leaveT += Time.unscaledDeltaTime;
                if (leaveT >= FadeOut) SceneManager.LoadScene(leaveScene);
            }
            else if (page == Page.Main && !UiKit.ModalOpen && (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter))) Play();
        }

        /// <summary>Herramienta de pruebas: abre la página de opciones.</summary>
        public void ShowOptions() { page = Page.Options; }

        void Styles()
        {
            if (bigButton != null) return;
            bigButton = new GUIStyle(GUI.skin.button) { fontSize = 26, fontStyle = FontStyle.Bold };
            mediumButton = new GUIStyle(GUI.skin.button) { fontSize = 18, fontStyle = FontStyle.Bold };
            subtitle = new GUIStyle(GUI.skin.label) { fontSize = 22, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, richText = true };
            subtitle.normal.textColor = new Color(1f, 0.93f, 0.78f);
            small = new GUIStyle(GUI.skin.label) { fontSize = 13, alignment = TextAnchor.LowerLeft };
            small.normal.textColor = new Color(0.95f, 0.88f, 0.75f, 0.85f);
            foreach (var st in new[] { subtitle, small }) UiTheme.Uniform(st);       // sin esto el texto se ponía negro al pasar el mouse
        }

        void OnGUI()
        {
            // Sombreado de los bordes, en píxeles de pantalla.
            GUI.matrix = Matrix4x4.identity;
            if (Event.current.type == EventType.Repaint)
            {
                var prev = GUI.color;
                GUI.color = new Color(1f, 1f, 1f, page == Page.Options ? 1f : 0.85f);
                GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), shade, ScaleMode.StretchToFill, true);
                GUI.color = prev;
            }

            float s = UiKit.GuiScale;
            GUI.matrix = Matrix4x4.Scale(new Vector3(s, s, 1f));
            UiKit.BeginUi();
            Styles();
            Vector2 gs = UiKit.ScreenGui;
            GUI.enabled = !leaving && !UiKit.ModalOpen;

            if (page == Page.Options && Event.current.type == EventType.Repaint)
            {
                // La escena se oscurece un poco para que el panel se lea (el título queda por encima).
                var prev = GUI.color;
                GUI.color = new Color(0.04f, 0.025f, 0.015f, 0.45f);
                GUI.DrawTexture(new Rect(0, 0, gs.x, gs.y), Texture2D.whiteTexture);
                GUI.color = prev;
            }

            DrawTitle(gs);
            if (page == Page.Main) DrawMain(gs); else DrawOptions(gs);

            GUI.enabled = true;
            GUI.Label(new Rect(14f, gs.y - 30f, 300f, 22f), "v" + Application.version, small);
            UiKit.EndUi();

            // Fundido: entra desde negro y sale hacia negro al empezar.
            float fade = leaving ? Mathf.Clamp01(leaveT / FadeOut) : 1f - Mathf.Clamp01(time / FadeIn);
            if (fade > 0.001f && Event.current.type == EventType.Repaint)
            {
                GUI.matrix = Matrix4x4.identity;
                var prev = GUI.color;
                GUI.color = new Color(0.04f, 0.025f, 0.015f, fade);
                GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture);
                GUI.color = prev;
            }
        }

        /// <summary>El título arriba al centro, que se mece apenas como un cartel colgado.</summary>
        void DrawTitle(Vector2 gs)
        {
            float appear = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((time - 0.5f) / 0.7f));        // baja y aparece un instante después del fundido
            float bob = Mathf.Sin(time * 1.4f) * 3f + (1f - appear) * -40f;
            var pivot = new Vector2(gs.x * 0.5f, gs.y * 0.17f);
            var matrix = GUI.matrix;
            GUIUtility.RotateAroundPivot(Mathf.Sin(time * 0.9f) * 1.2f, pivot);
            var color = GUI.color;
            GUI.color = new Color(1f, 1f, 1f, appear);

            float w = Mathf.Min(760f, gs.x * 0.86f);
            float h = titleArt != null ? w * titleArt.height / titleArt.width : 120f;
            var tr = new Rect((gs.x - w) * 0.5f, gs.y * 0.17f - h * 0.5f + bob, w, h);
            if (titleArt != null) GUI.DrawTexture(tr, titleArt, ScaleMode.ScaleToFit, true);

            var sr = new Rect(0f, tr.yMax - 4f, gs.x, 34f);
            GUI.Label(new Rect(sr.x + 1.5f, sr.y + 2f, sr.width, sr.height), "criaturas de cartón hechas a mano", OutlineSmall());
            GUI.Label(sr, "criaturas de cartón hechas a mano", subtitle);

            GUI.color = color;
            GUI.matrix = matrix;
        }

        GUIStyle outlineSmall;
        GUIStyle OutlineSmall()
        {
            if (outlineSmall == null)
            {
                outlineSmall = new GUIStyle(subtitle);
                outlineSmall.normal.textColor = new Color(0.20f, 0.11f, 0.05f, 0.9f);
                UiTheme.Uniform(outlineSmall);
            }
            return outlineSmall;
        }

        void DrawMain(Vector2 gs)
        {
            float appear = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((time - 1.0f) / 0.6f));
            var color = GUI.color;
            GUI.color = new Color(1f, 1f, 1f, appear);

            const float w = 340f, h = 66f, gap = 12f;
            float x = (gs.x - w) * 0.5f, y = gs.y - 190f + (1f - appear) * 30f;

            int count = CreatureStore.Count;
            string playLabel = count > 0 ? "Jugar" : "Empezar";
            var play = new Rect(x, y, w, h);
            if (GUI.Button(play, playLabel, bigButton)) Play();
            if (play.Contains(Event.current.mousePosition))
                UiKit.Hint(count > 0 ? $"Volver a la mesa · {count} {(count == 1 ? "criatura te espera" : "criaturas te esperan")}" : "Hacer tu primera criatura en el taller");

            float half = WebBridge.IsWeb ? w : (w - gap) * 0.5f;           // en el navegador no hay "Salir": se cierra la pestaña
            if (GUI.Button(new Rect(x, y + h + gap, half, 48f), "Opciones", mediumButton)) page = Page.Options;
            if (!WebBridge.IsWeb && GUI.Button(new Rect(x + half + gap, y + h + gap, half, 48f), "Salir", mediumButton)) Quit();

            GUI.color = color;
        }

        void DrawOptions(Vector2 gs)
        {
            const float w = 420f, h = 270f;
            var panel = new Rect((gs.x - w) * 0.5f, gs.y * 0.5f - 40f, w, h);
            GUI.Box(panel, "Opciones");
            GUILayout.BeginArea(new Rect(panel.x + 16f, panel.y + 42f, panel.width - 32f, panel.height - 58f));

            GUILayout.BeginHorizontal();
            GUILayout.Label($"Tamaño de la interfaz: {UiKit.UserScale * 100f:0}%", GUILayout.Width(250f));
            if (GUILayout.Button(WebBridge.Safe("A−"), GUILayout.Width(44f), GUILayout.Height(30f))) UiKit.UserScale -= 0.1f;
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
                UiKit.Confirm("Borrar la partida", "Se borran todas tus criaturas, decoraciones y accesorios. No se puede deshacer.", "Borrar", EraseSave);

            GUILayout.FlexibleSpace();
            if (GUILayout.Button("Volver", GUILayout.Height(36f)) || (Event.current.type == EventType.KeyDown && Event.current.keyCode == KeyCode.Escape && !UiKit.ModalOpen))
                page = Page.Main;
            GUILayout.EndArea();
        }

        static void EraseSave()
        {
            CreatureStore.Clear();
            DecorationStore.Clear();
            AccessoryStore.Restore(new List<AccessoryData>());
            SaveSystem.DeleteSave();
            UiKit.Toast("Partida borrada");
        }

        /// <summary>Con criaturas guardadas va a la mesa; si no hay ninguna, a hacer la primera en el taller. Con un fundido a negro.</summary>
        void Play()
        {
            if (leaving) return;
            DecorationDraft.Active = false;
            if (CreatureStore.Count > 0 || DecorationStore.Count > 0) leaveScene = SceneNames.Mesa;
            else { ShapeStore.Clear(); leaveScene = SceneNames.Recorte; }
            leaving = true;
            leaveT = 0f;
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
