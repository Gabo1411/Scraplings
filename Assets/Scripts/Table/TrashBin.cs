using CardboardPets.Core;
using UnityEngine;

namespace CardboardPets.Table
{
    /// <summary>
    /// El cesto de basura de la interfaz, en la esquina inferior derecha de la pantalla. El jugador arrastra
    /// una criatura hasta esa parte de la pantalla y la suelta: la criatura vuela al cesto y desaparece.
    /// La tapa se abre al pasar una criatura agarrada por encima y se mantiene abierta exactamente lo que
    /// dura la tirada (CreatureActor.TrashDuration); se cierra justo cuando la criatura termina de caer dentro.
    /// Se dibuja en OnGUI con texturas generadas por código.
    /// </summary>
    public class TrashBin
    {
        // tamaño y márgenes en unidades de interfaz (antes de la escala por resolución)
        public const float Width = 112f, Height = 138f, Margin = 20f, HitPadding = 22f;

        const float CloseStart = 0.78f;        // la tapa empieza a cerrarse cuando la criatura está por entrar

        readonly Texture2D body, lid, shadow;
        float hoverOpen;                       // apertura por pasar una criatura agarrada
        float open;                            // apertura final (0 cerrada .. 1 abierta)
        float bump;                            // sacudida al entrar la criatura
        float hintAlpha;

        public float Open => open;

        public TrashBin()
        {
            body = BuildBody(128, 156);
            lid = BuildLid(144, 44);
            shadow = CardboardTextures.CreateRadialSoft(64);
        }

        public void Destroy()
        {
            Scenery.Kill(body);
            Scenery.Kill(lid);
            Scenery.Kill(shadow);
        }

        // ------------------------------------------------------------------ Geometría en pantalla (unidades de interfaz)

        /// <summary>Rectángulo del cesto, abajo a la derecha, en un espacio de interfaz de w×h.</summary>
        public static Rect GuiRect(float w, float h) => new Rect(w - Margin - Width, h - Margin - Height, Width, Height);

        /// <summary>Zona donde se considera "encima del cesto" (más generosa que el dibujo).</summary>
        public static Rect HitRect(float w, float h)
        {
            var r = GuiRect(w, h);
            return new Rect(r.x - HitPadding, r.y - HitPadding * 1.6f, r.width + HitPadding * 2f, r.height + HitPadding * 2.6f);
        }

        /// <summary>Centro del cesto en píxeles de pantalla (origen abajo-izquierda), para apuntar la tirada.</summary>
        public static Vector2 CenterScreenPixels(float w, float h, float guiScale)
        {
            var r = GuiRect(w, h);
            return new Vector2(r.center.x * guiScale, (h - r.center.y) * guiScale);
        }

        // ------------------------------------------------------------------ Lógica (pura, comprobable)

        /// <summary>
        /// Apertura de la tapa durante la tirada (progreso 0..1): ya está abierta al soltar y se cierra
        /// justo al final, cuando la criatura termina de caer dentro.
        /// </summary>
        public static float OpenFromProgress(float p)
        {
            float u = Mathf.Clamp01((p - CloseStart) / (1f - CloseStart));
            return 1f - u * u * (3f - 2f * u);
        }

        /// <summary>
        /// dt = tiempo; hovering = hay una criatura agarrada sobre el cesto; discardProgress = progreso de la tirada
        /// en curso (-1 si no hay); holding = hay una criatura agarrada.
        /// </summary>
        public void Tick(float dt, bool hovering, float discardProgress, bool holding)
        {
            float k = dt <= 0f ? 1f : 1f - Mathf.Exp(-14f * dt);
            hoverOpen = Mathf.Lerp(hoverOpen, hovering ? 1f : 0f, k);
            hintAlpha = Mathf.Lerp(hintAlpha, holding ? 1f : 0f, dt <= 0f ? 1f : 1f - Mathf.Exp(-8f * dt));

            if (discardProgress >= 0f)
            {
                // Sincronizada con la criatura: sin suavizado, para que cierre justo cuando desaparece.
                open = OpenFromProgress(discardProgress);
                hoverOpen = open;
                // pequeña sacudida cuando entra
                float u = Mathf.Clamp01((discardProgress - 0.72f) / 0.18f);
                bump = Mathf.Sin(u * Mathf.PI) * (1f - discardProgress * 0.2f);
            }
            else
            {
                open = hoverOpen;
                bump = Mathf.Lerp(bump, 0f, k);
            }
        }

        // ------------------------------------------------------------------ Dibujo

        /// <summary>Dibujar dentro de OnGUI con la matriz de escala de interfaz ya aplicada (w×h = tamaño de la interfaz).</summary>
        public void Draw(float w, float h)
        {
            if (Event.current.type != EventType.Repaint) return;
            Rect r = GuiRect(w, h);
            var prevMatrix = GUI.matrix;
            var prevColor = GUI.color;

            // el cesto "se agranda" un poco al abrirse y se sacude al recibir a la criatura
            float scale = 1f + 0.06f * open + 0.05f * bump;
            GUIUtility.ScaleAroundPivot(new Vector2(scale, scale), new Vector2(r.center.x, r.yMax));

            // sombra
            GUI.color = new Color(0f, 0f, 0f, 0.28f);
            GUI.DrawTexture(new Rect(r.x - 6f, r.yMax - 14f, r.width + 12f, 22f), shadow);
            GUI.color = Color.white;

            GUI.DrawTexture(new Rect(r.x, r.y + 26f, r.width, r.height - 26f), body);      // cuerpo (con la boca arriba)

            // tapa: bisagra en el extremo derecho de la boca; se levanta girando hacia arriba
            var lidRect = new Rect(r.x - 4f, r.y + 8f, r.width + 8f, 38f);
            var hinge = new Vector2(lidRect.xMax - 6f, lidRect.center.y + 8f);
            var m = GUI.matrix;
            GUIUtility.RotateAroundPivot(open * 104f, hinge);
            GUI.DrawTexture(lidRect, lid);
            GUI.matrix = m;

            GUI.matrix = prevMatrix;

            // pista mientras se sostiene una criatura
            if (hintAlpha > 0.02f)
            {
                GUI.color = new Color(1f, 1f, 1f, hintAlpha);
                var rect = new Rect(r.xMax - 210f, r.y - 36f, 214f, 26f);
                GUI.Label(rect, "Suelta aquí para tirarla", UiTheme.Tag);
            }
            GUI.color = prevColor;
        }

        // ------------------------------------------------------------------ Texturas

        static float Smooth(float e0, float e1, float x)
        {
            float t = Mathf.Clamp01((x - e0) / (e1 - e0));
            return t * t * (3f - 2f * t);
        }

        /// <summary>Cuerpo del cesto visto de lado y un poco desde arriba: trapecio con refuerzos, boca elíptica y cartel de reciclaje.</summary>
        static Texture2D BuildBody(int w, int h)
        {
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, name = "BinBody" };
            var px = new Color32[w * h];
            int mouth = 34;                                    // alto de la elipse de la boca (arriba)
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    // y crece hacia arriba en la textura; arriba está la boca
                    float fy = y / (float)(h - 1);             // 0 abajo .. 1 arriba
                    float top = 1f - fy;
                    float halfW = Mathf.Lerp(0.36f, 0.47f, fy) * w;         // más ancho arriba
                    float cx = w * 0.5f;
                    float dx = x + 0.5f - cx;

                    // cuerpo
                    bool inBody = y < h - mouth * 0.5f && Mathf.Abs(dx) <= halfW;
                    // elipse de la boca
                    float ex = dx / (Mathf.Lerp(0.36f, 0.47f, 1f) * w), ey = (y + 0.5f - (h - mouth * 0.5f)) / (mouth * 0.5f);
                    float e = ex * ex + ey * ey;
                    bool inMouthOuter = e <= 1f;
                    bool inMouthInner = ex * ex / 0.80f + ey * ey / 0.62f <= 0.85f;

                    if (!inBody && !inMouthOuter) { px[y * w + x] = new Color(0, 0, 0, 0); continue; }

                    Color c;
                    if (inMouthOuter && y >= h - mouth * 0.5f - 2)
                    {
                        // borde y fondo de la boca
                        c = inMouthInner ? new Color(0.06f, 0.07f, 0.08f) : new Color(0.72f, 0.78f, 0.78f);
                    }
                    else
                    {
                        // luz de izquierda a derecha + bandas de refuerzo
                        float side = Mathf.InverseLerp(-halfW, halfW, dx);
                        float light = Mathf.Lerp(1.10f, 0.62f, Smooth(0.0f, 1f, side));
                        Color metal = new Color(0.45f, 0.54f, 0.55f) * light;
                        float band = Mathf.Abs(top - 0.40f) < 0.025f || Mathf.Abs(top - 0.72f) < 0.025f ? 0.78f : 1f;
                        c = metal * band;
                        // cartel de reciclaje
                        float sx = (x + 0.5f - cx) / (w * 0.17f), sy = (y + 0.5f - h * 0.40f) / (w * 0.17f);
                        if (Mathf.Abs(sx) < 1f && Mathf.Abs(sy) < 1f) c = RecycleBadge(sx, sy);
                    }
                    // borde exterior oscuro suave
                    float edge = Mathf.Min(halfW - Mathf.Abs(dx), 1.5f);
                    if (inBody && edge < 1.5f && !(inMouthOuter && y >= h - mouth * 0.5f - 2)) c = Color.Lerp(new Color(0.12f, 0.16f, 0.17f), c, edge / 1.5f);
                    c.a = 1f;
                    px[y * w + x] = c;
                }
            tex.SetPixels32(px);
            tex.Apply(true);
            return tex;
        }

        static Color RecycleBadge(float sx, float sy)
        {
            Color bg = new Color(0.20f, 0.52f, 0.32f), fg = new Color(0.95f, 0.97f, 0.9f);
            float r = Mathf.Sqrt(sx * sx + sy * sy);
            float ang = Mathf.Atan2(sy, sx) * Mathf.Rad2Deg;
            bool ring = r > 0.42f && r < 0.74f;
            bool gap = Mathf.Abs(Mathf.Repeat(ang + 15f, 120f) - 60f) > 50f;
            if (Mathf.Abs(sx) > 0.9f || Mathf.Abs(sy) > 0.9f) return Color.Lerp(bg, fg, 0.9f);
            return ring && !gap ? fg : bg;
        }

        /// <summary>Tapa: elipse de metal con un asa; la bisagra queda en el extremo derecho.</summary>
        static Texture2D BuildLid(int w, int h)
        {
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, name = "BinLid" };
            var px = new Color32[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    float nx = (x + 0.5f) / w * 2f - 1f, ny = (y + 0.5f) / h * 2f - 1f;
                    float e = nx * nx + ny * ny * 1.0f;
                    if (e > 1f) { px[y * w + x] = new Color(0, 0, 0, 0); continue; }
                    float light = Mathf.Lerp(1.12f, 0.66f, Smooth(-1f, 1f, nx) * 0.8f + Smooth(-0.2f, 1f, ny) * 0.2f);
                    Color c = new Color(0.50f, 0.58f, 0.59f) * light;
                    if (e > 0.82f) c = Color.Lerp(c, new Color(0.78f, 0.84f, 0.84f), Smooth(0.82f, 0.95f, e));   // borde claro
                    if (Mathf.Abs(nx + 0.05f) < 0.20f && Mathf.Abs(ny + 0.05f) < 0.18f) c = new Color(0.12f, 0.13f, 0.15f);   // asa
                    c.a = 1f;
                    px[y * w + x] = c;
                }
            tex.SetPixels32(px);
            tex.Apply(true);
            return tex;
        }
    }
}
