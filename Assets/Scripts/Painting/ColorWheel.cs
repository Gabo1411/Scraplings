using UnityEngine;

namespace CardboardPets.Painting
{
    /// <summary>
    /// Selector de color estilo Krita para IMGUI: anillo de tono y, dentro, un cuadrado de
    /// saturación (horizontal) / valor (vertical).
    /// </summary>
    public class ColorWheel
    {
        const int RingTexSize = 256;
        const int SquareTexSize = 64;
        const float InnerRatio = 0.78f;   // radio interior del anillo respecto al exterior

        public float H { get; private set; }
        public float S { get; private set; } = 0.85f;
        public float V { get; private set; } = 0.9f;
        public Color Color => Color.HSVToRGB(H, S, V);

        readonly Texture2D ring, square, marker;
        readonly Color32[] squarePx = new Color32[SquareTexSize * SquareTexSize];

        enum Drag { None, Hue, SV }
        Drag drag;

        /// <summary>true mientras se arrastra el selector (con el botón apretado desde la rueda).</summary>
        public bool Dragging => drag != Drag.None && GUIUtility.hotControl != 0;

        /// <summary>Si es true la rueda ignora el mouse (por ejemplo, mientras se está pintando con el botón apretado).</summary>
        public bool Locked;

        public ColorWheel()
        {
            ring = BuildRing();
            square = new Texture2D(SquareTexSize, SquareTexSize, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear
            };
            marker = BuildMarker();
            RebuildSquare();
        }

        public void Destroy()
        {
            if (Application.isPlaying) { Object.Destroy(ring); Object.Destroy(square); Object.Destroy(marker); }
            else { Object.DestroyImmediate(ring); Object.DestroyImmediate(square); Object.DestroyImmediate(marker); }
        }

        public void SetColor(Color c)
        {
            Color.RGBToHSV(c, out float h, out float s, out float v);
            // Si el color es gris/negro el tono se pierde: conserva el actual.
            if (s > 0.001f && v > 0.001f) H = h;
            S = s; V = v;
            RebuildSquare();
        }

        // ------------------------------------------------------------------ Texturas

        static Texture2D BuildRing()
        {
            var tex = new Texture2D(RingTexSize, RingTexSize, TextureFormat.RGBA32, true)
            {
                wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear
            };
            var px = new Color32[RingTexSize * RingTexSize];
            float half = RingTexSize * 0.5f;
            float outer = half - 1f, inner = outer * InnerRatio;
            for (int y = 0; y < RingTexSize; y++)
                for (int x = 0; x < RingTexSize; x++)
                {
                    float dx = x + 0.5f - half, dy = y + 0.5f - half;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    float a = Mathf.Clamp01(outer - r + 0.5f) * Mathf.Clamp01(r - inner + 0.5f);
                    if (a <= 0f) { px[y * RingTexSize + x] = new Color32(0, 0, 0, 0); continue; }
                    float hue = Mathf.Atan2(dy, dx) / (Mathf.PI * 2f);
                    if (hue < 0f) hue += 1f;
                    Color c = Color.HSVToRGB(hue, 1f, 1f);
                    c.a = a;
                    px[y * RingTexSize + x] = c;
                }
            tex.SetPixels32(px);
            tex.Apply(true);
            return tex;
        }

        static Texture2D BuildMarker()
        {
            const int n = 24;
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear };
            var px = new Color32[n * n];
            float c = n * 0.5f;
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float r = Mathf.Sqrt((x + 0.5f - c) * (x + 0.5f - c) + (y + 0.5f - c) * (y + 0.5f - c));
                    float white = Mathf.Clamp01(1f - Mathf.Abs(r - 8f) / 1.6f);
                    float black = Mathf.Clamp01(1f - Mathf.Abs(r - 9.8f) / 1.4f) * 0.9f
                                + Mathf.Clamp01(1f - Mathf.Abs(r - 6.2f) / 1.4f) * 0.9f;
                    float a = Mathf.Clamp01(white + black);
                    float k = white / Mathf.Max(a, 1e-4f);
                    px[y * n + x] = new Color(k, k, k, a);
                }
            tex.SetPixels32(px);
            tex.Apply(false);
            return tex;
        }

        void RebuildSquare()
        {
            for (int y = 0; y < SquareTexSize; y++)
                for (int x = 0; x < SquareTexSize; x++)
                    squarePx[y * SquareTexSize + x] =
                        Color.HSVToRGB(H, x / (SquareTexSize - 1f), y / (SquareTexSize - 1f));
            square.SetPixels32(squarePx);
            square.Apply(false);
        }

        // ------------------------------------------------------------------ IMGUI

        /// <summary>Dibuja la rueda en un cuadrado de tamaño size. Devuelve true si el color cambió.</summary>
        public bool OnGUI(float size)
        {
            Rect r = GUILayoutUtility.GetRect(size, size, GUILayout.ExpandWidth(false));
            int id = GUIUtility.GetControlID(FocusType.Passive);

            Vector2 c = r.center;
            float outer = size * 0.5f, inner = outer * InnerRatio;
            float side = inner * 2f / Mathf.Sqrt(2f) * 0.94f;
            Rect sq = new Rect(c.x - side * 0.5f, c.y - side * 0.5f, side, side);

            Event e = Event.current;
            bool changed = false;

            // Seguridad: si el botón ya no está apretado (o se pinta), se suelta el arrastre aunque no llegara el MouseUp.
            if (drag != Drag.None && (Locked || !Input.GetMouseButton(0)))
            {
                if (GUIUtility.hotControl == id) GUIUtility.hotControl = 0;
                drag = Drag.None;
            }
            if (Locked) { if (e.type == EventType.Repaint) DrawWheel(r, sq, c, outer, inner); return false; }

            switch (e.type)
            {
                case EventType.MouseDown:
                    if (e.button == 0 && r.Contains(e.mousePosition))
                    {
                        float d = Vector2.Distance(e.mousePosition, c);
                        if (d >= inner * 0.97f && d <= outer) drag = Drag.Hue;
                        else if (sq.Contains(e.mousePosition)) drag = Drag.SV;
                        else drag = Drag.None;
                        if (drag != Drag.None)
                        {
                            GUIUtility.hotControl = id;
                            changed = ApplyPointer(e.mousePosition, c, sq);
                            e.Use();
                        }
                    }
                    break;

                case EventType.MouseDrag:
                    if (GUIUtility.hotControl == id && drag != Drag.None)
                    {
                        changed = ApplyPointer(e.mousePosition, c, sq);
                        e.Use();
                    }
                    break;

                case EventType.MouseUp:
                    if (GUIUtility.hotControl == id)
                    {
                        GUIUtility.hotControl = 0;
                        drag = Drag.None;
                        e.Use();
                    }
                    break;

                case EventType.Repaint:
                    DrawWheel(r, sq, c, outer, inner);
                    break;
            }
            return changed;
        }

        void DrawWheel(Rect r, Rect sq, Vector2 c, float outer, float inner)
        {
            GUI.DrawTexture(r, ring, ScaleMode.StretchToFill, true);
            GUI.DrawTexture(sq, square, ScaleMode.StretchToFill, false);

            float ang = H * Mathf.PI * 2f;
            float mid = (outer + inner) * 0.5f;
            DrawMarker(new Vector2(c.x + Mathf.Cos(ang) * mid, c.y - Mathf.Sin(ang) * mid));
            DrawMarker(new Vector2(sq.x + S * sq.width, sq.y + (1f - V) * sq.height));
        }

        bool ApplyPointer(Vector2 m, Vector2 c, Rect sq)
        {
            if (drag == Drag.Hue)
            {
                float a = Mathf.Atan2(-(m.y - c.y), m.x - c.x) / (Mathf.PI * 2f);
                if (a < 0f) a += 1f;
                H = a;
                RebuildSquare();
                return true;
            }
            if (drag == Drag.SV)
            {
                S = Mathf.Clamp01((m.x - sq.x) / sq.width);
                V = Mathf.Clamp01(1f - (m.y - sq.y) / sq.height);
                return true;
            }
            return false;
        }

        void DrawMarker(Vector2 p)
        {
            const float s = 18f;
            GUI.DrawTexture(new Rect(p.x - s * 0.5f, p.y - s * 0.5f, s, s), marker, ScaleMode.StretchToFill, true);
        }
    }
}
