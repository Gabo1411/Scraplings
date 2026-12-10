using CardboardPets.Core;
using UnityEngine;

namespace CardboardPets.Table
{
    /// <summary>
    /// El cesto de basura de la interfaz, en la esquina inferior derecha de la pantalla. El jugador arrastra
    /// una criatura hasta esa parte de la pantalla y la suelta: la criatura vuela al cesto y desaparece.
    ///
    /// El cesto es un objeto 3D de verdad (cuerpo de chapa acanalada, borde, asas, tapa con bisagra y papeles
    /// arrugados dentro) que una cámara propia dibuja en una textura con fondo transparente; esa textura se
    /// pinta sobre la interfaz. Vive lejos de la sala y en su propia capa, con su propia luz, para no mezclarse
    /// con la escena.
    ///
    /// La tapa se abre al pasar una criatura agarrada por encima y se mantiene abierta exactamente lo que dura
    /// la tirada (CreatureActor.TrashDuration); se cierra justo cuando la criatura termina de caer dentro.
    /// </summary>
    public class TrashBin
    {
        // tamaño y márgenes en unidades de interfaz (antes de la escala por resolución)
        public const float Width = 132f, Height = 164f, Margin = 18f, HitPadding = 22f;

        public const int Layer = 30;                       // capa propia del cesto (no la ven la cámara ni las luces de la sala)
        static readonly Vector3 Origin = new Vector3(3000f, 3000f, 3000f);

        const float CloseStart = 0.78f;                    // la tapa empieza a cerrarse cuando la criatura está por entrar
        const float HingeZ = 1.3f;
        const int TexW = 396, TexH = 492;                  // proporción de Width × Height, a 3× para verse nítido

        readonly Transform root, lidHinge, content;
        readonly Camera cam;
        readonly Light light;
        readonly RenderTexture rt;
        readonly Texture2D shadow;

        float hoverOpen, open, bump, hintAlpha;

        public float Open => open;
        public Texture Rendered => rt;

        public TrashBin()
        {
            root = new GameObject("TrashBin3D").transform;
            root.position = Origin;
            content = new GameObject("Content").transform;
            content.SetParent(root, false);
            lidHinge = BuildModel(content);
            SetLayerRecursive(root.gameObject, Layer);

            var lg = new GameObject("BinLight");
            lg.transform.SetParent(root, false);
            lg.transform.rotation = Quaternion.Euler(48f, -32f, 0f);
            light = lg.AddComponent<Light>();
            light.type = LightType.Directional;
            light.color = new Color(1f, 0.95f, 0.85f);
            light.intensity = 0.8f;
            light.shadows = LightShadows.None;
            light.cullingMask = 1 << Layer;                // solo ilumina al cesto

            var cg = new GameObject("BinCamera");
            cg.transform.SetParent(root, false);
            cam = cg.AddComponent<Camera>();
            cam.orthographic = true;
            cam.orthographicSize = 3.3f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0f, 0f, 0f, 0f);
            cam.cullingMask = 1 << Layer;
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 40f;
            cam.allowHDR = false;
            cam.enabled = false;                           // se renderiza a mano, solo cuando hace falta
            // Mira al centro del cesto (con la tapa abierta incluida) desde un poco arriba, a unos 17°.
            const float pitch = 17f;
            Vector3 target = new Vector3(0f, 2.7f, 0f);
            cam.transform.localRotation = Quaternion.Euler(pitch, 0f, 0f);
            cam.transform.localPosition = target - cam.transform.localRotation * Vector3.forward * 10f;

            // Sin tarjeta gráfica (pruebas en modo -nographics) no se puede crear la textura: solo se omite el dibujo.
            if (SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null)
            {
                rt = new RenderTexture(TexW, TexH, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4, name = "TrashBinRT" };
                rt.Create();
                cam.targetTexture = rt;
            }
            shadow = CardboardTextures.CreateRadialSoft(64);

            Apply(0f, 0f);
            RenderFrame();
        }

        public void Destroy()
        {
            if (cam != null) cam.targetTexture = null;
            if (rt != null) { rt.Release(); Scenery.Kill(rt); }
            if (root != null) Scenery.Kill(root.gameObject);
            Scenery.Kill(shadow);
        }

        /// <summary>Las luces de la sala no deben iluminar al cesto (ni al revés): se las excluye de su capa.</summary>
        public void ExcludeFromSceneLights(Camera mainCamera)
        {
            foreach (var l in Object.FindObjectsByType<Light>(FindObjectsSortMode.None))
                if (l != light) l.cullingMask &= ~(1 << Layer);
            if (mainCamera != null) mainCamera.cullingMask &= ~(1 << Layer);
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
        /// hovering = hay una criatura agarrada sobre el cesto; discardProgress = progreso de la tirada en
        /// curso (-1 si no hay); holding = hay una criatura agarrada.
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
                float u = Mathf.Clamp01((discardProgress - 0.72f) / 0.18f);
                bump = Mathf.Sin(u * Mathf.PI) * (1f - discardProgress * 0.2f);          // sacudida al entrar
            }
            else
            {
                open = hoverOpen;
                bump = Mathf.Lerp(bump, 0f, k);
            }

            Apply(open, bump);
            RenderFrame();
        }

        void Apply(float openAmount, float bumpAmount)
        {
            // La tapa gira sobre su bisagra trasera (se levanta hacia atrás).
            lidHinge.localRotation = Quaternion.Euler(openAmount * 105f, 0f, 0f);
            // Al recibir a la criatura el cesto se encoge un poco y se bambolea.
            content.localScale = new Vector3(1f + 0.03f * bumpAmount, 1f - 0.06f * bumpAmount, 1f + 0.03f * bumpAmount);
            content.localRotation = Quaternion.Euler(0f, 0f, Mathf.Sin(Time.time * 26f) * 3.2f * bumpAmount);
        }

        void RenderFrame()
        {
            if (cam != null && rt != null) cam.Render();
        }

        // ------------------------------------------------------------------ Dibujo

        /// <summary>Dibujar dentro de OnGUI con la matriz de escala de interfaz ya aplicada (w×h = tamaño de la interfaz).</summary>
        public void Draw(float w, float h)
        {
            if (Event.current.type != EventType.Repaint || rt == null) return;
            Rect r = GuiRect(w, h);
            var prevMatrix = GUI.matrix;
            var prevColor = GUI.color;

            // el cesto "se agranda" un poco al abrirse
            float scale = 1f + 0.05f * open;
            GUIUtility.ScaleAroundPivot(new Vector2(scale, scale), new Vector2(r.center.x, r.yMax));

            // sombra sobre el "suelo" de la interfaz
            GUI.color = new Color(0f, 0f, 0f, 0.30f);
            GUI.DrawTexture(new Rect(r.x - 4f, r.yMax - 16f, r.width + 8f, 26f), shadow);
            GUI.color = Color.white;

            GUI.DrawTexture(r, rt, ScaleMode.StretchToFill, true);

            GUI.matrix = prevMatrix;

            // pista mientras se sostiene una criatura
            if (hintAlpha > 0.02f)
            {
                GUI.color = new Color(1f, 1f, 1f, hintAlpha);
                GUI.Label(new Rect(r.xMax - 214f, r.y - 34f, 218f, 26f), "Suelta aquí para tirarla", UiTheme.Tag);
            }
            GUI.color = prevColor;
        }

        // ------------------------------------------------------------------ Modelo 3D

        static void SetLayerRecursive(GameObject go, int layer)
        {
            go.layer = layer;
            foreach (Transform t in go.transform) SetLayerRecursive(t.gameObject, layer);
        }

        /// <summary>Construye el cesto bajo "parent" (centrado en su base) y devuelve la bisagra de la tapa.</summary>
        static Transform BuildModel(Transform parent)
        {
            var steel = Scenery.Lit(new Color(0.27f, 0.45f, 0.47f), 0.38f);
            steel.SetFloat("_Metallic", 0.15f);
            var steelDark = Scenery.Lit(new Color(0.20f, 0.33f, 0.34f), 0.5f);
            var inside = Scenery.Lit(new Color(0.06f, 0.09f, 0.10f), 0.25f);
            var rim = Scenery.Lit(new Color(0.74f, 0.82f, 0.82f), 0.45f);
            rim.SetFloat("_Metallic", 0.2f);
            var black = Scenery.Lit(new Color(0.07f, 0.08f, 0.09f), 0.3f);
            var rubber = Scenery.Lit(new Color(0.12f, 0.12f, 0.13f), 0.2f);
            var paper = Scenery.Lit(new Color(0.96f, 0.94f, 0.88f), 0.05f);
            var paperB = Scenery.Lit(new Color(0.90f, 0.82f, 0.62f), 0.05f);

            // Cuerpo acampanado con refuerzos acanalados (exterior y, volviendo hacia abajo, interior).
            Scenery.Lathe("Body", parent, Vector3.zero, new[]
            {
                new Vector2(0f, 0.10f), new Vector2(0.98f, 0.10f), new Vector2(1.02f, 0.24f), new Vector2(1.06f, 0.70f),
                new Vector2(1.12f, 0.78f), new Vector2(1.10f, 0.88f), new Vector2(1.10f, 1.00f),
                new Vector2(1.14f, 1.50f), new Vector2(1.20f, 1.58f), new Vector2(1.18f, 1.68f), new Vector2(1.18f, 1.80f),
                new Vector2(1.23f, 2.30f), new Vector2(1.28f, 2.38f), new Vector2(1.26f, 2.48f), new Vector2(1.27f, 2.60f),
                new Vector2(1.30f, 3.04f), new Vector2(1.31f, 3.10f), new Vector2(1.22f, 3.10f)
            }, steel, 40, true);
            // Interior oscuro.
            Scenery.Lathe("Inside", parent, Vector3.zero, new[]
            {
                new Vector2(1.22f, 3.10f), new Vector2(1.16f, 2.90f), new Vector2(0.92f, 0.30f), new Vector2(0f, 0.30f)
            }, inside, 40, true);
            Scenery.Lathe("Rim", parent, new Vector3(0f, 3.07f, 0f), new[]
            {
                new Vector2(1.36f, 0f), new Vector2(1.40f, 0.07f), new Vector2(1.34f, 0.15f), new Vector2(1.22f, 0.15f),
                new Vector2(1.16f, 0.07f), new Vector2(1.20f, 0f)
            }, rim, 40, true);
            Scenery.Lathe("Foot", parent, Vector3.zero, new[]
            {
                new Vector2(0.92f, 0.12f), new Vector2(1.0f, 0.03f), new Vector2(0.96f, 0f), new Vector2(0.80f, 0f), new Vector2(0.82f, 0.12f)
            }, rubber, 32, true);

            // Asas laterales
            for (int i = -1; i <= 1; i += 2)
            {
                Scenery.Rod("HandleArm", parent, new Vector3(i * 1.20f, 2.55f, 0f), new Vector3(i * 1.55f, 2.62f, 0f), 0.07f, steelDark);
                Scenery.Rod("HandleBar", parent, new Vector3(i * 1.55f, 2.62f, -0.32f), new Vector3(i * 1.55f, 2.62f, 0.32f), 0.085f, black);
            }

            // Cartel de reciclaje al frente
            var sign = Scenery.Box("Sign", parent, new Vector3(0f, 1.55f, -1.25f), new Vector3(0.98f, 0.98f, 0.04f), steelDark, false);
            sign.transform.localRotation = Quaternion.Euler(-6f, 0f, 0f);
            sign.GetComponent<Renderer>().sharedMaterial = Scenery.Unlit(RecycleSign(), Color.white);

            // Papeles arrugados que asoman cuando se abre
            Scenery.Sphere("Paper1", parent, new Vector3(-0.35f, 2.78f, 0.15f), new Vector3(0.78f, 0.62f, 0.70f), paper);
            Scenery.Sphere("Paper2", parent, new Vector3(0.40f, 2.86f, -0.10f), new Vector3(0.62f, 0.66f, 0.58f), paperB);
            Scenery.Sphere("Paper3", parent, new Vector3(0.05f, 2.62f, 0.45f), new Vector3(0.55f, 0.48f, 0.52f), paper);

            // Tapa abisagrada en el borde de atrás: ligeramente abombada, con perilla.
            var hinge = new GameObject("LidHinge").transform;
            hinge.SetParent(parent, false);
            hinge.localPosition = new Vector3(0f, 3.17f, HingeZ);
            Scenery.Lathe("Lid", hinge, new Vector3(0f, 0f, -HingeZ), new[]
            {
                new Vector2(0f, 0.30f), new Vector2(0.40f, 0.29f), new Vector2(0.95f, 0.22f), new Vector2(1.30f, 0.10f),
                new Vector2(1.43f, 0.04f), new Vector2(1.43f, 0f), new Vector2(1.30f, -0.02f), new Vector2(0f, 0.12f)
            }, steel, 40, true);
            Scenery.Lathe("LidRim", hinge, new Vector3(0f, 0f, -HingeZ), new[]
            {
                new Vector2(1.46f, 0.00f), new Vector2(1.48f, 0.06f), new Vector2(1.38f, 0.10f), new Vector2(1.36f, 0.00f)
            }, rim, 40, true);
            Scenery.Rod("Knob", hinge, new Vector3(0f, 0.28f, -HingeZ), new Vector3(0f, 0.46f, -HingeZ), 0.09f, black);
            Scenery.Box("KnobBar", hinge, new Vector3(0f, 0.55f, -HingeZ), new Vector3(0.62f, 0.12f, 0.16f), black, false);
            Scenery.Rod("HingeBar", hinge, new Vector3(-0.45f, 0.05f, 0f), new Vector3(0.45f, 0.05f, 0f), 0.08f, rim);
            return hinge;
        }

        static Texture2D RecycleSign()
        {
            const int n = 96;
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var px = new Color32[n * n];
            Color bg = new Color(0.18f, 0.52f, 0.32f), fg = new Color(0.96f, 0.98f, 0.92f);
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float nx = (x + 0.5f) / n * 2f - 1f, ny = (y + 0.5f) / n * 2f - 1f;
                    float r = Mathf.Sqrt(nx * nx + ny * ny);
                    float ang = Mathf.Atan2(ny, nx) * Mathf.Rad2Deg;
                    Color c = bg;
                    bool ring = r > 0.42f && r < 0.72f;
                    // tres arcos de flecha que se persiguen (con una punta al final de cada uno)
                    float local = Mathf.Repeat(ang + 20f, 120f);
                    bool arc = local < 92f;
                    bool head = local >= 78f && local < 104f && r > 0.34f && r < 0.80f && (r - 0.57f) * (r - 0.57f) < (104f - local) * 0.0028f;
                    if ((ring && arc) || head) c = fg;
                    if (Mathf.Abs(nx) > 0.90f || Mathf.Abs(ny) > 0.90f) c = Color.Lerp(bg, fg, 0.92f);   // marco
                    c.a = 1f;
                    px[y * n + x] = c;
                }
            tex.SetPixels32(px);
            tex.Apply(true);
            return tex;
        }
    }
}
