using System;
using System.Collections.Generic;
using UnityEngine;

namespace CardboardPets.Core
{
    public enum UiIcon { Undo, Redo, Brush, Eraser, Picker, Fill, Move, Rotate, Scale, Copy, Trash, Pencil, Plus, Save, Import, Folder, Heart, Alert, Ball, Dizzy }

    /// <summary>
    /// Piezas de interfaz comunes a todas las escenas (IMGUI): escala ajustable, avisos breves, barra de pistas,
    /// diálogo de confirmación, iconos dibujados, botones con icono, indicador de pasos y zonas que bloquean el mouse.
    /// Se usa dentro de OnGUI, con la matriz de escala ya aplicada (coordenadas "de interfaz").
    /// </summary>
    public static class UiKit
    {
        // ------------------------------------------------------------------ Escala de la interfaz

        const string ScaleKey = "ui.scale";
        static float userScale = -1f;
        public const float MinScale = 0.8f, MaxScale = 1.6f;

        /// <summary>Tamaño elegido por el jugador (1 = normal). Se recuerda entre partidas.</summary>
        public static float UserScale
        {
            get { if (userScale < 0f) userScale = Mathf.Clamp(PlayerPrefs.GetFloat(ScaleKey, 1f), MinScale, MaxScale); return userScale; }
            set
            {
                userScale = Mathf.Clamp(Mathf.Round(value * 20f) / 20f, MinScale, MaxScale);
                PlayerPrefs.SetFloat(ScaleKey, userScale);
            }
        }

        /// <summary>Escala total: la de la resolución (referencia 720 px de alto) por la elegida por el jugador.</summary>
        public static float GuiScale => Mathf.Max(1f, Screen.height / 720f) * UserScale;

        /// <summary>Tamaño de la pantalla en unidades de interfaz.</summary>
        public static Vector2 ScreenGui => new Vector2(Screen.width, Screen.height) / GuiScale;

        // ------------------------------------------------------------------ Zonas que bloquean el mouse

        static readonly List<Rect> blocks = new List<Rect>();

        /// <summary>Marca una zona de la interfaz (coordenadas de interfaz) para que el mundo 3D no reciba clics ahí.</summary>
        public static void AddBlock(Rect r) { blocks.Add(r); }

        /// <summary>¿El mouse (en píxeles de pantalla) está sobre la interfaz marcada, o hay un diálogo abierto?</summary>
        public static bool PointerBlocked(Vector2 mousePixels)
        {
            if (ModalOpen) return true;
            Vector2 gui = new Vector2(mousePixels.x, Screen.height - mousePixels.y) / GuiScale;
            foreach (var r in blocks) if (r.Contains(gui)) return true;
            return false;
        }

        /// <summary>Al empezar OnGUI: aplica el tema, reinicia las zonas y desactiva lo de debajo si hay un diálogo.</summary>
        public static void BeginUi()
        {
            UiTheme.Begin();
            if (Event.current.type == EventType.Layout) blocks.Clear();
            GUI.enabled = !ModalOpen;
        }

        /// <summary>Al terminar OnGUI: avisos, barra de pistas y diálogo (siempre encima de todo).</summary>
        public static void EndUi()
        {
            GUI.enabled = true;
            Vector2 size = ScreenGui;
            DrawToasts(size.x, size.y);
            DrawHintBar(size.x, size.y);
            DrawModal(size.x, size.y);
        }

        // ------------------------------------------------------------------ Estilos propios

        static GUIStyle smallButton, barStyle, toastStyle, keyStyle, pillDone, pillNow, pillTodo, pillOff, modalBox, bannerStyle;
        static Texture2D[] iconTex;

        static void EnsureStyles()
        {
            if (barStyle != null) return;
            UiTheme.Begin();
            var kraft = new Color(0.74f, 0.55f, 0.34f);
            var dark = new Color(0.13f, 0.095f, 0.07f);

            barStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter, fontSize = 13, wordWrap = true, richText = true,
                border = new RectOffset(11, 11, 11, 11), padding = new RectOffset(16, 16, 5, 6),
            };
            barStyle.normal.background = UiTheme.Rounded(32, 11, new Color(dark.r, dark.g, dark.b, 0.88f), new Color(kraft.r, kraft.g, kraft.b, 0.65f), 2);
            barStyle.normal.textColor = UiTheme.Cream;
            UiTheme.Uniform(barStyle);

            toastStyle = new GUIStyle(barStyle) { fontSize = 14, fontStyle = FontStyle.Bold, wordWrap = false };
            toastStyle.normal.background = UiTheme.Rounded(32, 11, new Color(dark.r, dark.g, dark.b, 0.95f), kraft, 2);
            toastStyle.padding = new RectOffset(18, 18, 7, 8);
            UiTheme.Uniform(toastStyle);

            keyStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.LowerRight, fontSize = 9, fontStyle = FontStyle.Bold, wordWrap = false,
                padding = new RectOffset(0, 4, 0, 2),
            };
            keyStyle.normal.textColor = new Color(0.20f, 0.12f, 0.07f, 0.75f);
            UiTheme.Uniform(keyStyle);

            pillDone = PillStyle(new Color(0.74f, 0.55f, 0.34f), new Color(0.46f, 0.31f, 0.18f), UiTheme.Ink, new Color(0.84f, 0.65f, 0.42f));
            pillNow = PillStyle(new Color(0.95f, 0.62f, 0.22f), new Color(0.55f, 0.30f, 0.10f), UiTheme.Ink, new Color(0.95f, 0.62f, 0.22f));
            pillTodo = PillStyle(new Color(0.16f, 0.12f, 0.085f, 0.92f), new Color(0.74f, 0.55f, 0.34f), UiTheme.Cream, new Color(0.26f, 0.19f, 0.13f, 0.95f));
            pillOff = PillStyle(new Color(0.12f, 0.09f, 0.07f, 0.75f), new Color(0.35f, 0.26f, 0.17f), new Color(0.62f, 0.55f, 0.46f), new Color(0.12f, 0.09f, 0.07f, 0.75f));

            bannerStyle = new GUIStyle(pillNow) { fontSize = 13 };
            smallButton = new GUIStyle(GUI.skin.button) { wordWrap = false, padding = new RectOffset(2, 2, 2, 3), fontSize = 14 };

            modalBox = new GUIStyle(GUI.skin.box);
        }

        static GUIStyle PillStyle(Color fill, Color border, Color text, Color hoverFill)
        {
            var st = new GUIStyle(GUI.skin.button)
            {
                alignment = TextAnchor.MiddleCenter, fontSize = 12, fontStyle = FontStyle.Bold, wordWrap = false,
                border = new RectOffset(11, 11, 11, 11), padding = new RectOffset(6, 6, 3, 4), margin = new RectOffset(0, 0, 0, 0),
            };
            var bg = UiTheme.Rounded(32, 13, fill, border, 2);
            var hv = UiTheme.Rounded(32, 13, hoverFill, border, 2);
            st.normal.background = bg; st.hover.background = hv; st.active.background = hv; st.focused.background = bg;
            st.onNormal.background = bg; st.onHover.background = hv;
            st.normal.textColor = text;
            return UiTheme.Uniform(st);
        }

        // ------------------------------------------------------------------ Avisos

        class ToastItem { public string text; public float t0, dur; }
        static readonly List<ToastItem> toasts = new List<ToastItem>();

        /// <summary>Aviso breve abajo en el centro (se desvanece solo). Repetir el mismo texto lo reinicia.</summary>
        public static void Toast(string text, float seconds = 2.4f)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            toasts.RemoveAll(t => t.text == text);
            toasts.Add(new ToastItem { text = text, t0 = Time.unscaledTime, dur = seconds });
            if (toasts.Count > 3) toasts.RemoveAt(0);
        }

        public static int ToastCount => toasts.Count;
        public static void ClearToasts() => toasts.Clear();

        static void DrawToasts(float W, float H)
        {
            toasts.RemoveAll(t => Time.unscaledTime - t.t0 > t.dur);
            if (toasts.Count == 0 || Event.current.type != EventType.Repaint) return;
            EnsureStyles();
            var prev = GUI.color;
            float y = H - 78f;
            for (int i = toasts.Count - 1; i >= 0; i--)
            {
                var t = toasts[i];
                float age = Time.unscaledTime - t.t0;
                float a = Mathf.Clamp01(age / 0.15f) * Mathf.Clamp01((t.dur - age) / 0.45f);
                var size = toastStyle.CalcSize(new GUIContent(t.text));
                float w = Mathf.Min(size.x, W - 40f), h = size.y;
                float rise = (1f - Mathf.Clamp01(age / 0.15f)) * 8f;
                GUI.color = new Color(1f, 1f, 1f, a);
                GUI.Label(new Rect((W - w) * 0.5f, y - h + rise, w, h), t.text, toastStyle);
                y -= h + 6f;
            }
            GUI.color = prev;
        }

        // ------------------------------------------------------------------ Barra de pistas

        static string hint;

        /// <summary>Texto de ayuda de ahora mismo (admite &lt;b&gt;negrita&lt;/b&gt; para las teclas). Se muestra abajo y se borra solo.</summary>
        public static void Hint(string text) { hint = text; }

        static void DrawHintBar(float W, float H)
        {
            string text = hint;
            hint = null;
            if (string.IsNullOrEmpty(text) || Event.current.type != EventType.Repaint) return;
            EnsureStyles();
            float maxW = Mathf.Min(W - 40f, 900f);
            float w = Mathf.Min(barStyle.CalcSize(new GUIContent(text)).x + 6f, maxW);
            float h = Mathf.Max(28f, barStyle.CalcHeight(new GUIContent(text), w));
            GUI.Label(new Rect((W - w) * 0.5f, H - h - 10f, w, h), text, barStyle);
        }

        // ------------------------------------------------------------------ Diálogo de confirmación

        static string mTitle, mMessage, mYes;
        static Action mOnYes;

        public static bool ModalOpen => mOnYes != null;

        /// <summary>Pide confirmar una acción (con el mismo estilo en todas las pantallas). Mientras está abierto, lo demás no responde.</summary>
        public static void Confirm(string title, string message, string yesLabel, Action onYes)
        {
            mTitle = title; mMessage = message; mYes = yesLabel; mOnYes = onYes;
        }

        public static void CancelModal() { mOnYes = null; }

        static void DrawModal(float W, float H)
        {
            if (!ModalOpen) return;
            EnsureStyles();
            Event e = Event.current;
            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape) { mOnYes = null; e.Use(); return; }

            var prev = GUI.color;
            if (e.type == EventType.Repaint)
            {
                GUI.color = new Color(0f, 0f, 0f, 0.55f);
                GUI.DrawTexture(new Rect(0, 0, W, H), Texture2D.whiteTexture);
                GUI.color = prev;
            }

            float w = 380f, h = 176f;
            var r = new Rect((W - w) * 0.5f, (H - h) * 0.5f - 20f, w, h);
            GUI.Box(r, mTitle);
            var msg = new Rect(r.x + 22f, r.y + 46f, w - 44f, 64f);
            GUI.Label(msg, mMessage);
            var no = new Rect(r.x + 22f, r.yMax - 52f, 150f, 36f);
            var yes = new Rect(r.xMax - 22f - 170f, r.yMax - 52f, 170f, 36f);
            if (GUI.Button(no, "Cancelar")) mOnYes = null;
            else if (GUI.Button(yes, mYes))
            {
                var act = mOnYes;
                mOnYes = null;
                act?.Invoke();
            }
        }

        // ------------------------------------------------------------------ Iconos dibujados

        const int IconSize = 64;

        public static Texture2D Icon(UiIcon id)
        {
            if (iconTex == null) iconTex = new Texture2D[Enum.GetValues(typeof(UiIcon)).Length];
            if (iconTex[(int)id] == null) iconTex[(int)id] = BuildIcon(id);
            return iconTex[(int)id];
        }

        static Texture2D BuildIcon(UiIcon id)
        {
            Func<Vector2, float> sdf = Sdf(id);
            var tex = new Texture2D(IconSize, IconSize, TextureFormat.RGBA32, true)
            {
                hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, name = "Icon" + id,
            };
            var px = new Color32[IconSize * IconSize];
            for (int y = 0; y < IconSize; y++)
                for (int x = 0; x < IconSize; x++)
                {
                    float cov = 0f;
                    for (int sy = 0; sy < 2; sy++)
                        for (int sx = 0; sx < 2; sx++)
                        {
                            var p = new Vector2((x + (sx + 0.5f) * 0.5f) / IconSize, (y + (sy + 0.5f) * 0.5f) / IconSize);
                            cov += Mathf.Clamp01(0.5f - sdf(p) * IconSize);
                        }
                    px[y * IconSize + x] = new Color32(255, 255, 255, (byte)Mathf.Clamp(cov * 255f / 4f + 0.5f, 0f, 255f));
                }
            tex.SetPixels32(px);
            tex.Apply(true);
            return tex;
        }

        // Distancias con signo (negativa = dentro). Coordenadas 0..1 con y hacia arriba.
        static float Cap(Vector2 p, Vector2 a, Vector2 b, float r)
        {
            Vector2 pa = p - a, ba = b - a;
            float h = Mathf.Clamp01(Vector2.Dot(pa, ba) / Mathf.Max(Vector2.Dot(ba, ba), 1e-6f));
            return (pa - ba * h).magnitude - r;
        }

        static float Disc(Vector2 p, Vector2 c, float r) => (p - c).magnitude - r;

        static float Poly(Vector2 p, params Vector2[] v)
        {
            float d = float.MaxValue;
            bool inside = false;
            for (int i = 0, j = v.Length - 1; i < v.Length; j = i++)
            {
                d = Mathf.Min(d, Cap(p, v[i], v[j], 0f));
                if ((v[i].y > p.y) != (v[j].y > p.y) && p.x < (v[j].x - v[i].x) * (p.y - v[i].y) / (v[j].y - v[i].y) + v[i].x) inside = !inside;
            }
            return inside ? -d : d;
        }

        static float Outline(float sd, float w) => Mathf.Abs(sd) - w * 0.5f;

        static float Arc(Vector2 p, Vector2 c, float R, float w, float a0, float a1)
        {
            Vector2 q = p - c;
            float rel = Mathf.Repeat(Mathf.Atan2(q.y, q.x) - a0, Mathf.PI * 2f);
            if (rel <= a1 - a0) return Mathf.Abs(q.magnitude - R) - w * 0.5f;
            Vector2 e0 = c + new Vector2(Mathf.Cos(a0), Mathf.Sin(a0)) * R, e1 = c + new Vector2(Mathf.Cos(a1), Mathf.Sin(a1)) * R;
            return Mathf.Min(Disc(p, e0, w * 0.5f), Disc(p, e1, w * 0.5f));
        }

        /// <summary>Flecha circular: arco de a0 a a1 (en sentido antihorario) con punta al final.</summary>
        static float CurvedArrow(Vector2 p, Vector2 c, float R, float w, float a0, float a1)
        {
            float d = Arc(p, c, R, w, a0, a1 - 0.12f);
            Vector2 e = c + new Vector2(Mathf.Cos(a1), Mathf.Sin(a1)) * R;
            Vector2 t = new Vector2(-Mathf.Sin(a1), Mathf.Cos(a1)), n = new Vector2(Mathf.Cos(a1), Mathf.Sin(a1));
            return Mathf.Min(d, Poly(p, e + t * 0.17f, e + n * 0.14f, e - n * 0.14f));
        }

        static float Deg(float a) => a * Mathf.Deg2Rad;

        static Func<Vector2, float> Sdf(UiIcon id)
        {
            switch (id)
            {
                case UiIcon.Undo: return p => CurvedArrow(p, new Vector2(0.5f, 0.40f), 0.27f, 0.11f, Deg(15f), Deg(220f));
                case UiIcon.Redo: return p => CurvedArrow(new Vector2(1f - p.x, p.y), new Vector2(0.5f, 0.40f), 0.27f, 0.11f, Deg(15f), Deg(220f));
                case UiIcon.Rotate: return p => CurvedArrow(p, new Vector2(0.5f, 0.5f), 0.30f, 0.10f, Deg(50f), Deg(335f));
                case UiIcon.Brush:
                    return p => Mathf.Min(Cap(p, new Vector2(0.84f, 0.84f), new Vector2(0.48f, 0.48f), 0.07f),
                                Mathf.Min(Cap(p, new Vector2(0.50f, 0.50f), new Vector2(0.40f, 0.40f), 0.105f), Disc(p, new Vector2(0.30f, 0.30f), 0.15f)));
                case UiIcon.Eraser:
                    {
                        // Rectángulo girado 40° con una línea de suelo.
                        Vector2 c = new Vector2(0.5f, 0.52f);
                        Vector2[] v = new Vector2[4];
                        float a = Deg(40f), ca = Mathf.Cos(a), sa = Mathf.Sin(a);
                        Vector2[] corners = { new Vector2(-0.33f, -0.16f), new Vector2(0.33f, -0.16f), new Vector2(0.33f, 0.16f), new Vector2(-0.33f, 0.16f) };
                        for (int i = 0; i < 4; i++) v[i] = c + new Vector2(corners[i].x * ca - corners[i].y * sa, corners[i].x * sa + corners[i].y * ca);
                        return p => Mathf.Min(Poly(p, v), Cap(p, new Vector2(0.14f, 0.12f), new Vector2(0.86f, 0.12f), 0.035f));
                    }
                case UiIcon.Picker:
                    return p => Mathf.Min(Mathf.Min(Cap(p, new Vector2(0.64f, 0.64f), new Vector2(0.30f, 0.30f), 0.085f), Disc(p, new Vector2(0.74f, 0.74f), 0.13f)),
                                Mathf.Min(Cap(p, new Vector2(0.30f, 0.30f), new Vector2(0.17f, 0.17f), 0.035f), Disc(p, new Vector2(0.14f, 0.14f), 0.045f)));
                case UiIcon.Fill:
                    return p => Mathf.Min(Poly(p, new Vector2(0.14f, 0.52f), new Vector2(0.44f, 0.82f), new Vector2(0.74f, 0.52f), new Vector2(0.44f, 0.22f)),
                                Mathf.Min(Disc(p, new Vector2(0.84f, 0.26f), 0.075f), Poly(p, new Vector2(0.84f, 0.42f), new Vector2(0.77f, 0.27f), new Vector2(0.91f, 0.27f))));
                case UiIcon.Move:
                    return p => Mathf.Min(Mathf.Min(Cap(p, new Vector2(0.14f, 0.5f), new Vector2(0.86f, 0.5f), 0.035f), Cap(p, new Vector2(0.5f, 0.14f), new Vector2(0.5f, 0.86f), 0.035f)),
                                Mathf.Min(Mathf.Min(Poly(p, new Vector2(0.96f, 0.5f), new Vector2(0.78f, 0.63f), new Vector2(0.78f, 0.37f)), Poly(p, new Vector2(0.04f, 0.5f), new Vector2(0.22f, 0.63f), new Vector2(0.22f, 0.37f))),
                                          Mathf.Min(Poly(p, new Vector2(0.5f, 0.96f), new Vector2(0.37f, 0.78f), new Vector2(0.63f, 0.78f)), Poly(p, new Vector2(0.5f, 0.04f), new Vector2(0.37f, 0.22f), new Vector2(0.63f, 0.22f)))));
                case UiIcon.Scale:
                    return p => Mathf.Min(Outline(Poly(p, new Vector2(0.12f, 0.12f), new Vector2(0.58f, 0.12f), new Vector2(0.58f, 0.58f), new Vector2(0.12f, 0.58f)), 0.075f),
                                Mathf.Min(Cap(p, new Vector2(0.42f, 0.42f), new Vector2(0.78f, 0.78f), 0.045f), Poly(p, new Vector2(0.92f, 0.92f), new Vector2(0.66f, 0.84f), new Vector2(0.84f, 0.66f))));
                case UiIcon.Copy:
                    return p => Mathf.Min(Outline(Poly(p, new Vector2(0.10f, 0.10f), new Vector2(0.60f, 0.10f), new Vector2(0.60f, 0.62f), new Vector2(0.10f, 0.62f)), 0.075f),
                                          Outline(Poly(p, new Vector2(0.40f, 0.38f), new Vector2(0.90f, 0.38f), new Vector2(0.90f, 0.90f), new Vector2(0.40f, 0.90f)), 0.075f));
                case UiIcon.Trash:
                    return p => Mathf.Min(Poly(p, new Vector2(0.24f, 0.72f), new Vector2(0.76f, 0.72f), new Vector2(0.69f, 0.10f), new Vector2(0.31f, 0.10f)),
                                Mathf.Min(Cap(p, new Vector2(0.16f, 0.82f), new Vector2(0.84f, 0.82f), 0.045f), Cap(p, new Vector2(0.40f, 0.90f), new Vector2(0.60f, 0.90f), 0.04f)));
                case UiIcon.Pencil:
                    return p => Mathf.Min(Cap(p, new Vector2(0.78f, 0.78f), new Vector2(0.38f, 0.38f), 0.095f), Poly(p, new Vector2(0.28f, 0.28f), new Vector2(0.45f, 0.27f), new Vector2(0.27f, 0.45f)));
                case UiIcon.Save:
                    // Un disquete: el cuerpo con la esquina cortada, el hueco de arriba con su pestaña y la etiqueta.
                    return p =>
                    {
                        float body = Poly(p, new Vector2(0.12f, 0.12f), new Vector2(0.88f, 0.12f), new Vector2(0.88f, 0.71f), new Vector2(0.71f, 0.88f), new Vector2(0.12f, 0.88f));
                        float shutter = Poly(p, new Vector2(0.28f, 0.60f), new Vector2(0.68f, 0.60f), new Vector2(0.68f, 0.90f), new Vector2(0.28f, 0.90f));
                        float tab = Poly(p, new Vector2(0.52f, 0.66f), new Vector2(0.62f, 0.66f), new Vector2(0.62f, 0.88f), new Vector2(0.52f, 0.88f));
                        float label = Poly(p, new Vector2(0.25f, 0.20f), new Vector2(0.75f, 0.20f), new Vector2(0.75f, 0.47f), new Vector2(0.25f, 0.47f));
                        return Mathf.Max(Mathf.Min(Mathf.Max(body, -shutter), tab), -label);
                    };
                case UiIcon.Import:
                    return p => Mathf.Min(Mathf.Min(Cap(p, new Vector2(0.14f, 0.12f), new Vector2(0.86f, 0.12f), 0.05f),
                                          Mathf.Min(Cap(p, new Vector2(0.14f, 0.12f), new Vector2(0.14f, 0.34f), 0.05f), Cap(p, new Vector2(0.86f, 0.12f), new Vector2(0.86f, 0.34f), 0.05f))),
                                Mathf.Min(Cap(p, new Vector2(0.5f, 0.90f), new Vector2(0.5f, 0.42f), 0.055f), Poly(p, new Vector2(0.5f, 0.28f), new Vector2(0.28f, 0.52f), new Vector2(0.72f, 0.52f))));
                case UiIcon.Folder:
                    return p => Mathf.Min(Poly(p, new Vector2(0.08f, 0.16f), new Vector2(0.92f, 0.16f), new Vector2(0.92f, 0.70f), new Vector2(0.08f, 0.70f)),
                                          Poly(p, new Vector2(0.08f, 0.66f), new Vector2(0.08f, 0.84f), new Vector2(0.40f, 0.84f), new Vector2(0.50f, 0.70f)));
                case UiIcon.Heart:
                    return p => Mathf.Min(Mathf.Min(Disc(p, new Vector2(0.33f, 0.64f), 0.22f), Disc(p, new Vector2(0.67f, 0.64f), 0.22f)),
                                          Poly(p, new Vector2(0.13f, 0.56f), new Vector2(0.87f, 0.56f), new Vector2(0.5f, 0.08f)));
                case UiIcon.Alert:
                    return p => Mathf.Min(Poly(p, new Vector2(0.40f, 0.92f), new Vector2(0.60f, 0.92f), new Vector2(0.56f, 0.38f), new Vector2(0.44f, 0.38f)),
                                          Disc(p, new Vector2(0.5f, 0.15f), 0.11f));
                case UiIcon.Ball:
                    // Bola de papel arrugado: un disco con unas rayas (arrugas) recortadas.
                    return p => Mathf.Max(Disc(p, new Vector2(0.5f, 0.5f), 0.40f),
                                -Mathf.Min(Cap(p, new Vector2(0.24f, 0.66f), new Vector2(0.50f, 0.50f), 0.03f),
                                 Mathf.Min(Cap(p, new Vector2(0.50f, 0.50f), new Vector2(0.78f, 0.60f), 0.03f),
                                           Cap(p, new Vector2(0.50f, 0.50f), new Vector2(0.44f, 0.20f), 0.03f))));
                case UiIcon.Dizzy:
                    {
                        // Una estrella con una órbita: "mareado".
                        var star = new Vector2[10];
                        for (int i = 0; i < 10; i++)
                        {
                            float a = Mathf.PI * 0.5f + i * Mathf.PI / 5f, r = i % 2 == 0 ? 0.26f : 0.11f;
                            star[i] = new Vector2(0.5f + Mathf.Cos(a) * r, 0.5f + Mathf.Sin(a) * r);
                        }
                        return p => Mathf.Min(Poly(p, star), Arc(p, new Vector2(0.5f, 0.5f), 0.40f, 0.07f, Deg(-20f), Deg(250f)));
                    }
                case UiIcon.Plus:
                    return p => Mathf.Min(Cap(p, new Vector2(0.16f, 0.5f), new Vector2(0.84f, 0.5f), 0.06f), Cap(p, new Vector2(0.5f, 0.16f), new Vector2(0.5f, 0.84f), 0.06f));
            }
            return p => 1f;
        }

        // ------------------------------------------------------------------ Botones con icono

        /// <summary>Botón cuadrado con icono. Devuelve true al hacer clic. El texto de ayuda sale en la barra de pistas al pasar el mouse.</summary>
        public static bool IconButton(Rect r, UiIcon icon, bool active, string tooltip, string key = null, bool enabled = true)
        {
            EnsureStyles();
            bool prevEnabled = GUI.enabled;
            if (!enabled) GUI.enabled = false;
            bool now = GUI.Toggle(r, active, GUIContent.none, GUI.skin.button);
            GUI.enabled = prevEnabled;

            Event e = Event.current;
            if (e.type == EventType.Repaint)
            {
                float s = Mathf.Min(r.width, r.height) * 0.62f;
                var prev = GUI.color;
                GUI.color = enabled && prevEnabled ? UiTheme.Ink : new Color(UiTheme.Ink.r, UiTheme.Ink.g, UiTheme.Ink.b, 0.35f);
                GUI.DrawTexture(new Rect(r.center.x - s * 0.5f, r.center.y - s * 0.5f - 1f, s, s), Icon(icon));
                GUI.color = prev;
                if (!string.IsNullOrEmpty(key) && key.Length == 1) GUI.Label(r, key, keyStyle);       // solo atajos de una tecla caben en el botón
            }
            if (prevEnabled && r.Contains(e.mousePosition) && !string.IsNullOrEmpty(tooltip))
                Hint(string.IsNullOrEmpty(key) ? tooltip : $"{tooltip}  <b>[{key}]</b>");
            return enabled && now != active;
        }

        public static bool IconButtonLayout(UiIcon icon, bool active, string tooltip, string key = null, float size = 42f, bool enabled = true)
        {
            Rect r = GUILayoutUtility.GetRect(size, size, GUILayout.Width(size), GUILayout.Height(size));
            return IconButton(r, icon, active, tooltip, key, enabled);
        }

        // ------------------------------------------------------------------ Indicador de pasos

        public static readonly string[] StepNames = { "Crear", "Extruir", "Pintar", "Mesa" };
        public const int StepCreate = 0, StepExtrude = 1, StepPaint = 2, StepTable = 3, StepMenu = 4;       // "Crear" = dibujar y recortar (una sola escena)

        /// <summary>Escena a la que lleva cada paso (Crear = dibujar y recortar, en el taller).</summary>
        public static string SceneForStep(int step)
        {
            switch (step)
            {
                case StepCreate: return SceneNames.Recorte;
                case StepExtrude: return SceneNames.Extrusion;
                case StepPaint: return SceneNames.Personalizar;
                case StepMenu: return SceneNames.Menu;
                default: return SceneNames.Mesa;
            }
        }

        /// <summary>
        /// Qué pasos se pueden elegir desde el paso actual: la mesa y "Crear" siempre; el resto, solo si ya
        /// hay una pieza recortada.
        /// </summary>
        public static bool StepEnabled(int step, int current)
        {
            if (step == current) return false;
            if (step == StepTable || step == StepCreate || step == StepMenu) return true;
            return ShapeStore.HasShape;
        }

        /// <summary>Dibuja el indicador arriba al centro. Devuelve el paso elegido con un clic (o -1).</summary>
        public static int Stepper(float W, int current)
        {
            EnsureStyles();
            const float pillW = 84f, pillH = 28f, gap = 16f, y = 8f;
            int n = StepNames.Length;
            float total = n * pillW + (n - 1) * gap;
            float x0 = Mathf.Max((W - total) * 0.5f, 10f + 335f * UiTheme.PanelOpenAmount);
            int clicked = -1;

            for (int i = 0; i < n; i++)
            {
                float x = x0 + i * (pillW + gap);
                var r = new Rect(x, y, pillW, pillH);
                if (i > 0 && Event.current.type == EventType.Repaint)
                {
                    var prev = GUI.color;
                    GUI.color = new Color(0.74f, 0.55f, 0.34f, i <= current ? 0.95f : 0.4f);
                    GUI.DrawTexture(new Rect(x - gap + 2f, y + pillH * 0.5f - 1f, gap - 4f, 2f), Texture2D.whiteTexture);
                    GUI.color = prev;
                }

                bool enabled = StepEnabled(i, current);
                var style = i == current ? pillNow : i < current ? pillDone : enabled ? pillTodo : pillOff;
                if (i < current && !enabled) style = pillDone;
                bool pressed = GUI.Button(r, StepNames[i], style);
                if (pressed && enabled) clicked = i;
                if (r.Contains(Event.current.mousePosition))
                    Hint(i == current ? "Estás en este paso" : enabled ? $"Ir a <b>{StepNames[i]}</b>" : "Todavía no hay una pieza recortada");
            }
            AddBlock(new Rect(x0 - 6f, y - 4f, total + 12f, pillH + 8f));

            // "Inicio": vuelve al menú principal.
            var home = new Rect(10f, y, 66f, pillH);
            if (GUI.Button(home, "Inicio", pillTodo)) clicked = StepMenu;
            if (home.Contains(Event.current.mousePosition)) Hint("Volver al menú principal");
            AddBlock(new Rect(home.x - 4f, home.y - 4f, home.width + 8f, home.height + 8f));
            return clicked;
        }

        /// <summary>Etiqueta en el lugar del indicador cuando no hay pasos (editando una criatura o haciendo un accesorio).</summary>
        public static void ModeBanner(float W, string text)
        {
            EnsureStyles();
            var content = new GUIContent(text);
            float w = Mathf.Min(bannerStyle.CalcSize(content).x + 36f, W - 40f), h = 28f;
            float x = Mathf.Max((W - w) * 0.5f, 10f + 335f * UiTheme.PanelOpenAmount);
            var r = new Rect(x, 8f, w, h);
            GUI.Label(r, text, bannerStyle);
            AddBlock(new Rect(r.x - 4f, r.y - 4f, r.width + 8f, r.height + 8f));
        }

        static GUIStyle topTabStyle;

        /// <summary>
        /// Dos pestañas grandes bajo la etiqueta de arriba, bien a la vista. Devuelve la que se acaba de pulsar (0 o 1)
        /// si no era la activa, o -1.
        /// </summary>
        public static int TopTabs(float W, string first, string second, int active, out Rect secondRect)
        {
            EnsureStyles();
            if (topTabStyle == null) topTabStyle = new GUIStyle(GUI.skin.button) { fontSize = 17, fontStyle = FontStyle.Bold };
            const float w = 168f, h = 38f, y = 42f;
            float x = Mathf.Max((W - w * 2f - 4f) * 0.5f, 10f + 335f * UiTheme.PanelOpenAmount);
            var a = new Rect(x, y, w, h);
            secondRect = new Rect(x + w + 4f, y, w, h);
            AddBlock(new Rect(x - 4f, y - 4f, w * 2f + 12f, h + 8f));
            int picked = -1;
            if (GUI.Toggle(a, active == 0, first, topTabStyle) && active != 0) picked = 0;
            if (GUI.Toggle(secondRect, active == 1, second, topTabStyle) && active != 1) picked = 1;
            return picked;
        }

        // ------------------------------------------------------------------ Esquina superior derecha: tamaño de la interfaz

        /// <summary>Botones A− / A+ para el tamaño de la interfaz. Devuelve su rectángulo (se marca solo como zona de bloqueo).</summary>
        public static Rect ScaleButtons(float W)
        {
            EnsureStyles();
            var minus = new Rect(W - 82f, 8f, 34f, 28f);
            var plus = new Rect(W - 44f, 8f, 34f, 28f);
            if (GUI.Button(minus, WebBridge.Safe("A−"), smallButton)) { UserScale = UserScale - 0.1f; Toast($"Tamaño de la interfaz: {UserScale * 100f:0}%", 1.4f); }
            if (GUI.Button(plus, "A+", smallButton)) { UserScale = UserScale + 0.1f; Toast($"Tamaño de la interfaz: {UserScale * 100f:0}%", 1.4f); }
            if (minus.Contains(Event.current.mousePosition) || plus.Contains(Event.current.mousePosition)) Hint("Tamaño de la interfaz (letra y botones)");
            var all = new Rect(minus.x - 4f, 4f, 84f, 36f);
            AddBlock(all);
            return all;
        }

        /// <summary>Deshacer / rehacer como iconos debajo de los botones de tamaño. Devuelve -1, 0 (deshacer) o 1 (rehacer).</summary>
        public static int UndoRedoButtons(float W, bool canUndo, bool canRedo)
        {
            int result = -1;
            var undo = new Rect(W - 90f, 46f, 40f, 40f);
            var redo = new Rect(W - 48f, 46f, 40f, 40f);
            if (IconButton(undo, UiIcon.Undo, false, "Deshacer", "Ctrl+Z", canUndo)) result = 0;
            if (IconButton(redo, UiIcon.Redo, false, "Rehacer", "Ctrl+Y", canRedo)) result = 1;
            AddBlock(new Rect(undo.x - 4f, undo.y - 4f, 96f, 48f));
            return result;
        }
    }
}
