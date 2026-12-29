using UnityEngine;

namespace CardboardPets.Core
{
    /// <summary>
    /// Aspecto común de la interfaz (IMGUI): paneles de madera oscura con borde de cartón,
    /// botones kraft, sliders y etiquetas crema. Se aplica con UiTheme.Begin() al inicio de OnGUI.
    /// </summary>
    public static class UiTheme
    {
        public static readonly Color Cream = new Color(0.96f, 0.91f, 0.80f);
        public static readonly Color Kraft = new Color(0.74f, 0.55f, 0.34f);
        public static readonly Color Orange = new Color(0.95f, 0.58f, 0.18f);
        public static readonly Color Ink = new Color(0.20f, 0.12f, 0.07f);

        static GUISkin skin;
        static GUIStyle title, swatch, heading, hint, centered, tag, slot, slotHot, sliderTrack, sliderFill, valueText, placeholder;
        static Texture2D thumbTex, thumbHotTex, thumbShadowTex;
        static Font font, fontBold;

        /// <summary>Aplica el tema. Llamar al comienzo de OnGUI.</summary>
        public static void Begin()
        {
            if (skin == null) Build();
            GUI.skin = skin;
        }

        /// <summary>Estilo para recuadros de color (la tinta se aplica con GUI.backgroundColor).</summary>
        public static GUIStyle Swatch { get { if (skin == null) Build(); return swatch; } }
        public static GUIStyle Title { get { if (skin == null) Build(); return title; } }
        public static GUIStyle Heading { get { if (skin == null) Build(); return heading; } }
        public static GUIStyle Hint { get { if (skin == null) Build(); return hint; } }
        public static GUIStyle Centered { get { if (skin == null) Build(); return centered; } }
        /// <summary>Etiqueta flotante con el nombre de una criatura (fondo oscuro, borde de cartón).</summary>
        public static GUIStyle Tag { get { if (skin == null) Build(); return tag; } }
        /// <summary>Casilla de la bandeja de accesorios (miniatura sobre fondo oscuro) y su versión resaltada.</summary>
        public static GUIStyle Slot { get { if (skin == null) Build(); return slot; } }
        public static GUIStyle SlotHot { get { if (skin == null) Build(); return slotHot; } }
        /// <summary>
        /// Campo de texto con texto de ayuda gris mientras está vacío (el texto de ayuda no es parte del valor).
        /// </summary>
        public static string NameField(Rect r, string text, string hint, int maxLength, string controlName)
        {
            if (skin == null) Build();
            GUI.SetNextControlName(controlName);
            text = GUI.TextField(r, text ?? "", maxLength, GUI.skin.textField);
            if (string.IsNullOrEmpty(text)) GUI.Label(r, hint, placeholder);
            return text;
        }

        /// <summary>Igual que NameField, pero se coloca solo dentro de un GUILayout.</summary>
        public static string NameFieldLayout(string text, string hint, int maxLength, string controlName, float height = 32f)
        {
            Rect r = GUILayoutUtility.GetRect(10f, height, GUILayout.ExpandWidth(true), GUILayout.Height(height));
            return NameField(r, text, hint, maxLength, controlName);
        }

        /// <summary>Texto del valor de un slider (a la derecha, en negrita).</summary>
        public static GUIStyle Value { get { if (skin == null) Build(); return valueText; } }

        // ------------------------------------------------------------------ Slider propio

        /// <summary>Slider con riel hundido, tramo relleno en naranja y pulgar redondo (se agranda al tocarlo).</summary>
        public static float Slider(float value, float min, float max, float height = 24f)
        {
            if (skin == null) Build();
            Rect r = GUILayoutUtility.GetRect(10f, height, GUILayout.ExpandWidth(true), GUILayout.Height(height));
            return Slider(r, value, min, max);
        }

        public static float Slider(Rect r, float value, float min, float max)
        {
            if (skin == null) Build();
            int id = GUIUtility.GetControlID(FocusType.Passive, r);
            Event e = Event.current;
            const float pad = 11f;                                         // radio del pulgar
            var track = new Rect(r.x + pad, r.center.y - 4.5f, r.width - pad * 2f, 9f);

            switch (e.GetTypeForControl(id))
            {
                case EventType.MouseDown:
                    if (e.button == 0 && r.Contains(e.mousePosition))
                    {
                        GUIUtility.hotControl = id;
                        value = FromMouse(e.mousePosition.x, track, min, max);
                        GUI.changed = true;
                        e.Use();
                    }
                    break;
                case EventType.MouseDrag:
                    if (GUIUtility.hotControl == id)
                    {
                        value = FromMouse(e.mousePosition.x, track, min, max);
                        GUI.changed = true;
                        e.Use();
                    }
                    break;
                case EventType.MouseUp:
                    if (GUIUtility.hotControl == id) { GUIUtility.hotControl = 0; e.Use(); }
                    break;
                case EventType.Repaint:
                {
                    bool active = GUIUtility.hotControl == id;
                    bool hover = r.Contains(e.mousePosition);
                    float t = Mathf.InverseLerp(min, max, value);
                    sliderTrack.Draw(track, GUIContent.none, false, false, false, false);
                    float fillW = Mathf.Max(track.height, track.width * t);
                    sliderFill.Draw(new Rect(track.x, track.y, fillW, track.height), GUIContent.none, false, false, false, false);

                    float cx = track.x + track.width * t, cy = track.center.y;
                    float size = active ? 26f : hover ? 24f : 22f;
                    var prev = GUI.color;
                    GUI.color = new Color(0f, 0f, 0f, 0.35f);
                    GUI.DrawTexture(new Rect(cx - size * 0.5f - 2f, cy - size * 0.5f + 2f, size + 4f, size + 4f), thumbShadowTex);
                    GUI.color = Color.white;
                    GUI.DrawTexture(new Rect(cx - size * 0.5f, cy - size * 0.5f, size, size), active || hover ? thumbHotTex : thumbTex);
                    GUI.color = prev;
                    break;
                }
            }
            return Mathf.Clamp(value, min, max);
        }

        static float FromMouse(float mouseX, Rect track, float min, float max)
        {
            return Mathf.Lerp(min, max, Mathf.Clamp01((mouseX - track.x) / Mathf.Max(1f, track.width)));
        }

        /// <summary>Etiqueta a la izquierda, slider y valor a la derecha (texto ya formateado por quien llama).</summary>
        public static float LabeledSlider(string label, float value, float min, float max, string valueText, float labelWidth = 86f)
        {
            if (skin == null) Build();
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, GUILayout.Width(labelWidth));
            value = Slider(value, min, max);
            GUILayout.Label(valueText ?? "", Value, GUILayout.Width(46f));
            GUILayout.EndHorizontal();
            return value;
        }

        // ------------------------------------------------------------------ Paneles plegables

        const string CollapsePref = "ui.panelsCollapsed";
        static bool collapsed = PlayerPrefs.GetInt(CollapsePref, 0) == 1;
        static float slide = collapsed ? 0f : 1f;            // 1 = abierto, 0 = plegado (con animación)

        /// <summary>0 = menús plegados, 1 = abiertos (con la animación). Sirve para recentrar la vista cuando el panel se pliega.</summary>
        public static float PanelOpenAmount => slide * slide * (3f - 2f * slide);

        /// <summary>Los menús laterales están plegados. Se recuerda entre escenas y entre sesiones.</summary>
        public static bool PanelsCollapsed
        {
            get => collapsed;
            set { collapsed = value; PlayerPrefs.SetInt(CollapsePref, value ? 1 : 0); }
        }

        /// <summary>
        /// Panel lateral plegable. Dibuja el panel con su título y un botón "◀" para plegarlo; plegado queda solo
        /// una pestaña "▶ Menú" en la esquina. También se pliega y se abre con la tecla Tab. Desliza al cambiar.
        /// Abre además el área de GUILayout del contenido (fuera de pantalla si está plegado): quien llama
        /// cierra con GUILayout.EndArea(). panel se actualiza con el rectángulo que ocupa ahora (para bloquear
        /// el mouse sobre la interfaz). Devuelve true si el menú está abierto.
        /// </summary>
        public static bool BeginPanel(ref Rect panel, string title, float padX = 12f, float padTop = 36f, float padVertical = 46f)
        {
            Begin();
            Event e = Event.current;

            // Tab pliega o abre (salvo que se esté escribiendo en un campo de texto).
            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.Tab && GUIUtility.keyboardControl == 0)
            {
                PanelsCollapsed = !collapsed;
                e.Use();
            }
            // El deslizamiento avanza una sola vez por cuadro (en el evento Layout), así todos los eventos ven lo mismo.
            if (e.type == EventType.Layout)
                slide = Mathf.MoveTowards(slide, collapsed ? 0f : 1f, Mathf.Min(Time.unscaledDeltaTime, 0.05f) * 6f);

            float t = slide * slide * (3f - 2f * slide);                       // suavizado
            Rect full = panel;
            Rect drawn = new Rect(full.x - (1f - t) * (full.width + 24f), full.y, full.width, full.height);
            var tab = new Rect(full.x, full.y, 86f, 36f);

            if (t > 0.001f)
            {
                GUI.Box(drawn, title);
                // La flecha se dibuja (no es un carácter de la fuente): así queda siempre centrada en el botón.
                var closeBtn = new Rect(drawn.xMax - 38f, drawn.y + 7f, 30f, 24f);
                if (GUI.Button(closeBtn, GUIContent.none)) PanelsCollapsed = true;
                DrawArrow(closeBtn, true);
            }
            if (t < 0.999f)
            {
                var prev = GUI.color;
                GUI.color = new Color(1f, 1f, 1f, 1f - t);
                if (GUI.Button(tab, "Menú") && t < 0.5f) PanelsCollapsed = false;
                DrawArrow(new Rect(tab.x + 6f, tab.y, 26f, tab.height), false);
                GUI.color = prev;
            }

            Rect area = t > 0.001f
                ? new Rect(drawn.x + padX, drawn.y + padTop, drawn.width - padX * 2f, drawn.height - padVertical)
                : new Rect(-20000f, -20000f, full.width - padX * 2f, full.height - padVertical);     // plegado: sin ver ni tocar nada
            GUILayout.BeginArea(area);

            panel = t > 0.02f ? drawn : tab;                                    // lo que bloquea al mouse
            return t > 0.5f;
        }

        static Texture2D arrowLeft, arrowRight;

        /// <summary>Triángulo suavizado (apunta a la izquierda o a la derecha), generado una sola vez.</summary>
        static Texture2D ArrowTexture(bool left)
        {
            const int N = 32;
            var tex = new Texture2D(N, N, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.HideAndDontSave };
            var px = new Color32[N * N];
            // Triángulo con la punta a la izquierda: vértices (4,16), (26,4), (26,28); se supermuestrea para suavizar el borde.
            Vector2 a = new Vector2(4f, 16f), b = new Vector2(26f, 4f), c = new Vector2(26f, 28f);
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    int hits = 0;
                    for (int sy = 0; sy < 4; sy++)
                        for (int sx = 0; sx < 4; sx++)
                        {
                            float fx = x + (sx + 0.5f) / 4f, fy = y + (sy + 0.5f) / 4f;
                            if (left ? InTriangle(new Vector2(fx, fy), a, b, c) : InTriangle(new Vector2(N - fx, fy), a, b, c)) hits++;
                        }
                    px[y * N + x] = new Color32(255, 255, 255, (byte)(hits * 255 / 16));
                }
            tex.SetPixels32(px);
            tex.Apply(false);
            return tex;
        }

        static bool InTriangle(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
        {
            float d1 = (p.x - b.x) * (a.y - b.y) - (a.x - b.x) * (p.y - b.y);
            float d2 = (p.x - c.x) * (b.y - c.y) - (b.x - c.x) * (p.y - c.y);
            float d3 = (p.x - a.x) * (c.y - a.y) - (c.x - a.x) * (p.y - a.y);
            bool neg = d1 < 0 || d2 < 0 || d3 < 0, pos = d1 > 0 || d2 > 0 || d3 > 0;
            return !(neg && pos);
        }

        /// <summary>Flecha pequeña centrada en el rectángulo, del color del texto de los botones.</summary>
        public static void DrawArrow(Rect r, bool left)
        {
            if (Event.current.type != EventType.Repaint) return;
            if (arrowLeft == null) { arrowLeft = ArrowTexture(true); arrowRight = ArrowTexture(false); }
            const float size = 13f;
            var box = new Rect(r.center.x - size * 0.5f, r.center.y - size * 0.5f, size, size);
            var prev = GUI.color;
            GUI.color = new Color(0.20f, 0.12f, 0.06f, prev.a);
            GUI.DrawTexture(box, left ? arrowLeft : arrowRight);
            GUI.color = prev;
        }

        /// <summary>Panel con título, dibujado con el estilo del tema.</summary>
        public static void Panel(Rect r, string text)
        {
            Begin();
            GUI.Box(r, text);
        }

        // ------------------------------------------------------------------ Construcción

        static void Build()
        {
            if (WebBridge.IsWeb)                                              // el navegador no presta las fuentes del sistema
                font = fontBold = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            else
            {
                font = Font.CreateDynamicFontFromOSFont(new[] { "Segoe UI", "Calibri", "Arial" }, 14);
                fontBold = Font.CreateDynamicFontFromOSFont(new[] { "Georgia", "Cambria", "Times New Roman" }, 16);
            }

            skin = ScriptableObject.CreateInstance<GUISkin>();
            skin.hideFlags = HideFlags.HideAndDontSave;
            skin.font = font;

            var panelTex = Rounded(48, 14, new Color(0.13f, 0.095f, 0.07f, 0.93f), new Color(0.74f, 0.55f, 0.34f, 1f), 2);
            var btn = Rounded(32, 9, new Color(0.74f, 0.55f, 0.34f), new Color(0.46f, 0.31f, 0.18f), 2);
            var btnHover = Rounded(32, 9, new Color(0.84f, 0.65f, 0.42f), new Color(0.46f, 0.31f, 0.18f), 2);
            var btnActive = Rounded(32, 9, new Color(0.58f, 0.42f, 0.26f), new Color(0.35f, 0.23f, 0.13f), 2);
            var btnOn = Rounded(32, 9, new Color(0.95f, 0.62f, 0.22f), new Color(0.55f, 0.30f, 0.10f), 2);
            var btnOff = Rounded(32, 9, new Color(0.45f, 0.36f, 0.28f), new Color(0.30f, 0.22f, 0.15f), 2);
            var white = Rounded(32, 9, Color.white, new Color(0.25f, 0.18f, 0.12f), 2);

            // --- Panel
            var box = new GUIStyle(skin.box)
            {
                alignment = TextAnchor.UpperCenter,
                font = fontBold, fontSize = 16, fontStyle = FontStyle.Bold,
                padding = new RectOffset(10, 10, 8, 10),
                border = new RectOffset(14, 14, 14, 14),
            };
            SetAll(box, panelTex, Cream);
            skin.box = box;

            // --- Etiqueta
            var label = new GUIStyle(skin.label) { wordWrap = true, fontSize = 13, richText = true };
            label.normal.textColor = Cream;
            skin.label = label;

            // --- Botón
            var button = new GUIStyle(skin.button)
            {
                alignment = TextAnchor.MiddleCenter, fontSize = 13, fontStyle = FontStyle.Bold,
                border = new RectOffset(9, 9, 9, 9),
                padding = new RectOffset(8, 8, 5, 6),
                margin = new RectOffset(3, 3, 3, 3),
                wordWrap = true,
            };
            button.normal.background = btn; button.hover.background = btnHover;
            button.active.background = btnActive; button.focused.background = btn;
            button.onNormal.background = btnOn; button.onHover.background = btnOn;
            button.onActive.background = btnActive; button.onFocused.background = btnOn;
            foreach (var st in new[] { button.normal, button.hover, button.active, button.focused,
                                       button.onNormal, button.onHover, button.onActive, button.onFocused })
                st.textColor = Ink;
            skin.button = button;

            // --- Toggle (casilla)
            var toggle = new GUIStyle(skin.toggle) { fontSize = 13, wordWrap = true, padding = new RectOffset(24, 0, 2, 2) };
            toggle.normal.background = Rounded(20, 6, new Color(0.25f, 0.19f, 0.14f), Kraft, 2);
            toggle.hover.background = Rounded(20, 6, new Color(0.34f, 0.26f, 0.18f), Kraft, 2);
            toggle.active.background = toggle.hover.background;
            toggle.onNormal.background = Rounded(20, 6, Orange, Kraft, 2);
            toggle.onHover.background = Rounded(20, 6, new Color(1f, 0.70f, 0.30f), Kraft, 2);
            toggle.onActive.background = toggle.onHover.background;
            toggle.border = new RectOffset(6, 6, 6, 6);
            foreach (var st in new[] { toggle.normal, toggle.hover, toggle.active, toggle.onNormal, toggle.onHover, toggle.onActive })
                st.textColor = Cream;
            skin.toggle = toggle;

            // --- Sliders
            var track = Rounded(16, 6, new Color(0.07f, 0.05f, 0.04f), new Color(0.46f, 0.31f, 0.18f), 1);
            var thumb = Rounded(24, 11, Orange, new Color(0.55f, 0.30f, 0.10f), 2);
            var thumbH = Rounded(24, 11, new Color(1f, 0.72f, 0.34f), new Color(0.55f, 0.30f, 0.10f), 2);
            var hs = new GUIStyle(skin.horizontalSlider)
            {
                fixedHeight = 10, border = new RectOffset(5, 5, 5, 5),
                margin = new RectOffset(4, 4, 8, 8),
            };
            hs.normal.background = track;
            skin.horizontalSlider = hs;
            var ht = new GUIStyle(skin.horizontalSliderThumb) { fixedWidth = 16, fixedHeight = 16, border = new RectOffset(7, 7, 7, 7) };
            ht.normal.background = thumb; ht.hover.background = thumbH; ht.active.background = thumbH;
            skin.horizontalSliderThumb = ht;

            // --- Scroll
            var vs = new GUIStyle(skin.verticalScrollbar) { fixedWidth = 8, border = new RectOffset(3, 3, 3, 3) };
            vs.normal.background = Rounded(8, 3, new Color(0.07f, 0.05f, 0.04f, 0.6f), new Color(0, 0, 0, 0), 0);
            skin.verticalScrollbar = vs;
            var vt = new GUIStyle(skin.verticalScrollbarThumb) { fixedWidth = 8, border = new RectOffset(3, 3, 3, 3) };
            vt.normal.background = Rounded(8, 3, new Color(0.74f, 0.55f, 0.34f), new Color(0, 0, 0, 0), 0);
            skin.verticalScrollbarThumb = vt;
            skin.verticalScrollbarUpButton = new GUIStyle { fixedHeight = 0, fixedWidth = 0 };
            skin.verticalScrollbarDownButton = new GUIStyle { fixedHeight = 0, fixedWidth = 0 };

            // --- Estilos extra
            swatch = new GUIStyle(button) { border = new RectOffset(9, 9, 9, 9) };
            foreach (var st in new[] { swatch.normal, swatch.hover, swatch.active, swatch.focused,
                                       swatch.onNormal, swatch.onHover, swatch.onActive, swatch.onFocused })
                st.background = white;

            title = new GUIStyle(label)
            {
                font = fontBold, fontSize = 24, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, wordWrap = false,
            };
            title.normal.textColor = Cream;

            heading = new GUIStyle(label) { font = fontBold, fontSize = 15, fontStyle = FontStyle.Bold };
            heading.normal.textColor = new Color(0.98f, 0.78f, 0.45f);

            var field = new GUIStyle(skin.textField)
            {
                alignment = TextAnchor.MiddleCenter, fontSize = 16, fontStyle = FontStyle.Bold,
                border = new RectOffset(9, 9, 9, 9), padding = new RectOffset(8, 8, 4, 4),
            };
            var fieldBg = Rounded(32, 9, new Color(0.10f, 0.075f, 0.055f), Kraft, 2);
            var fieldFocus = Rounded(32, 9, new Color(0.16f, 0.12f, 0.085f), Orange, 2);
            field.normal.background = fieldBg; field.hover.background = fieldBg;
            field.focused.background = fieldFocus; field.active.background = fieldFocus;
            foreach (var st in new[] { field.normal, field.hover, field.focused, field.active }) st.textColor = Cream;
            skin.textField = field;

            centered = new GUIStyle(label) { alignment = TextAnchor.MiddleCenter, wordWrap = false };
            centered.normal.textColor = new Color(0.98f, 0.82f, 0.55f);

            tag = new GUIStyle(label)
            {
                alignment = TextAnchor.MiddleCenter, font = fontBold, fontSize = 17, fontStyle = FontStyle.Bold,
                border = new RectOffset(12, 12, 12, 12), padding = new RectOffset(14, 14, 5, 7), wordWrap = false,
            };
            var tagBg = Rounded(32, 11, new Color(0.13f, 0.095f, 0.07f, 0.92f), Kraft, 2);
            tag.normal.background = tagBg;
            tag.normal.textColor = Cream;

            // --- Slider propio
            sliderTrack = new GUIStyle { border = new RectOffset(5, 5, 5, 5) };
            sliderTrack.normal.background = Rounded(18, 8, new Color(0.06f, 0.045f, 0.035f), new Color(0.40f, 0.27f, 0.16f), 1);
            sliderFill = new GUIStyle { border = new RectOffset(5, 5, 5, 5) };
            sliderFill.normal.background = Rounded(18, 8, new Color(0.96f, 0.60f, 0.20f), new Color(0.72f, 0.38f, 0.10f), 1);
            thumbTex = Disc(40, new Color(1f, 0.78f, 0.42f), new Color(0.96f, 0.96f, 0.94f), 0.20f);
            thumbHotTex = Disc(40, new Color(1f, 0.88f, 0.55f), Color.white, 0.20f);
            thumbShadowTex = CardboardTextures.CreateRadialSoft(32);
            placeholder = new GUIStyle(label) { alignment = TextAnchor.MiddleCenter, fontSize = 15, fontStyle = FontStyle.Italic, wordWrap = false };
            placeholder.normal.textColor = new Color(0.72f, 0.64f, 0.52f, 0.65f);
            valueText = new GUIStyle(label) { alignment = TextAnchor.MiddleRight, fontStyle = FontStyle.Bold, wordWrap = false };
            valueText.normal.textColor = new Color(1f, 0.86f, 0.62f);

            slot = new GUIStyle(label)
            {
                alignment = TextAnchor.MiddleCenter, imagePosition = ImagePosition.ImageOnly,
                border = new RectOffset(9, 9, 9, 9), padding = new RectOffset(5, 5, 5, 5), margin = new RectOffset(3, 3, 3, 3),
            };
            slot.normal.background = Rounded(32, 9, new Color(0.10f, 0.075f, 0.055f), new Color(0.46f, 0.31f, 0.18f), 2);
            slotHot = new GUIStyle(slot);
            slotHot.normal.background = Rounded(32, 9, new Color(0.17f, 0.12f, 0.08f), Orange, 2);

            // Pistas: más claras y sin cursiva, para que se lean bien sobre el fondo oscuro.
            hint = new GUIStyle(label) { fontSize = 12, fontStyle = FontStyle.Normal };
            hint.normal.textColor = new Color(0.90f, 0.83f, 0.71f);

            // Un estilo propio solo define el color del estado normal; con el mouse encima (hover), apretado o con foco, IMGUI usa
            // el color por defecto (negro) y el texto se oscurecía al pasar el mouse. Se iguala el color de todos los estados.
            foreach (var st in new[] { label, title, heading, centered, tag, placeholder, valueText, slot, slotHot, hint, toggle, box, button })
                Uniform(st);
        }

        /// <summary>
        /// Hace que el texto tenga el mismo color en todos los estados (normal, con el mouse encima, apretado, con foco y
        /// "encendido"): sin esto, los estilos propios se ven negros al pasar el mouse. Los botones con color de texto
        /// pensado por estado no deben usarlo si quieren cambiarlo.
        /// </summary>
        public static GUIStyle Uniform(GUIStyle s)
        {
            Color c = s.normal.textColor;
            s.hover.textColor = s.active.textColor = s.focused.textColor = c;
            s.onNormal.textColor = s.onHover.textColor = s.onActive.textColor = s.onFocused.textColor = c;
            return s;
        }

        /// <summary>Disco con borde claro y centro de color (pulgar de los sliders).</summary>
        static Texture2D Disc(int size, Color center, Color rim, float rimWidth)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true)
            {
                hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear
            };
            var px = new Color[size * size];
            float half = size * 0.5f;
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float dx = x + 0.5f - half, dy = y + 0.5f - half;
                    float d = Mathf.Sqrt(dx * dx + dy * dy) / half;                         // 0 centro .. 1 borde
                    float a = Mathf.Clamp01((1f - d) * half);                               // borde suave de ~1 px
                    float rimT = Mathf.Clamp01((d - (1f - rimWidth)) / 0.08f);
                    Color c = Color.Lerp(center, rim, rimT);
                    // brillo arriba-izquierda
                    float hl = Mathf.Clamp01(1f - Mathf.Sqrt((dx + half * 0.3f) * (dx + half * 0.3f) + (dy - half * 0.35f) * (dy - half * 0.35f)) / (half * 0.55f));
                    c = Color.Lerp(c, Color.white, hl * 0.35f * (1f - rimT));
                    c.a = a;
                    px[y * size + x] = c;
                }
            tex.SetPixels(px);
            tex.Apply(true);
            return tex;
        }

        static void SetAll(GUIStyle s, Texture2D bg, Color text)
        {
            s.normal.background = bg; s.hover.background = bg; s.active.background = bg; s.focused.background = bg;
            s.normal.textColor = text; s.hover.textColor = text; s.active.textColor = text; s.focused.textColor = text;
        }

        /// <summary>Rectángulo redondeado con borde, para estilos de 9 porciones.</summary>
        internal static Texture2D Rounded(int size, int radius, Color fill, Color border, int borderWidth)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear
            };
            var px = new Color[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    // Distancia al borde del rectángulo redondeado (negativa dentro).
                    float cx = Mathf.Max(radius - (x + 0.5f), (x + 0.5f) - (size - radius), 0f);
                    float cy = Mathf.Max(radius - (y + 0.5f), (y + 0.5f) - (size - radius), 0f);
                    float d = Mathf.Sqrt(cx * cx + cy * cy) - radius;
                    float inside = Mathf.Clamp01(0.5f - d);
                    float inner = Mathf.Clamp01(0.5f - (d + borderWidth));
                    Color c = Color.Lerp(border, fill, inner);
                    // Ligero degradado vertical para dar volumen.
                    float shade = 1f + (y / (float)size - 0.5f) * 0.10f;
                    c.r *= shade; c.g *= shade; c.b *= shade;
                    c.a = Mathf.Lerp(0f, c.a, inside);
                    px[y * size + x] = c;
                }
            tex.SetPixels(px);
            tex.Apply(false);
            return tex;
        }
    }
}
