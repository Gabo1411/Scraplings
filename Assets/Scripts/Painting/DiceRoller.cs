using System;
using System.Collections.Generic;
using CardboardPets.Core;
using UnityEngine;

namespace CardboardPets.Painting
{
    /// <summary>
    /// Un dado de seis caras (d6) en 3D, dibujado sobre la interfaz. Al tocarlo gira por el aire, rebota sobre
    /// el piso y queda mostrando hacia arriba una de sus caras (1 a 6); las caras opuestas suman siempre 7.
    ///
    /// Es un cubo redondeado con los puntos pintados en una textura. Una cámara propia lo dibuja en una textura
    /// de fondo transparente (en su propia capa y con su propia luz, lejos de la escena) y esa textura se pinta
    /// en OnGUI, igual que el cesto de la mesa.
    /// </summary>
    public class DiceRoller
    {
        public const int Layer = 30;
        public const float Duration = 1.3f;                    // lo que tarda en girar y asentarse
        static readonly Vector3 Origin = new Vector3(3000f, 3000f, 3300f);   // lejos de la sala y del cesto (misma capa, otro lugar)
        const int RtSize = 256;

        /// <summary>Se llama al asentarse el dado, con la cara que quedó hacia arriba (1..6).</summary>
        public Action<int> Landed;

        public bool Rolling { get; private set; }
        public int Face { get; private set; }                  // cara visible hacia arriba
        public float Progress => rolling01;
        public Texture Rendered => rt;
        public Quaternion DieRotation => die.localRotation;

        readonly Transform root, die, shadow;
        readonly Camera cam;
        readonly Light light;
        readonly RenderTexture rt;

        float rolling01, spinTotal, hover;
        Vector3 spinAxis;
        Quaternion targetRot;
        bool dirty = true;

        // ------------------------------------------------------------------ Matemática (pura, comprobable)

        /// <summary>Normal (en el espacio del dado) de la cara con ese número. Opuestas suman 7.</summary>
        public static Vector3 FaceNormal(int face)
        {
            switch (face)
            {
                case 1: return Vector3.up;
                case 6: return Vector3.down;
                case 2: return Vector3.forward;
                case 5: return Vector3.back;
                case 3: return Vector3.right;
                default: return Vector3.left;      // 4
            }
        }

        /// <summary>Rotación del dado para que la cara indicada quede hacia arriba, girada yaw° sobre la vertical.</summary>
        public static Quaternion TargetRotation(int face, float yawDegrees)
        {
            return Quaternion.AngleAxis(yawDegrees, Vector3.up) * Quaternion.FromToRotation(FaceNormal(face), Vector3.up);
        }

        /// <summary>Cuántos grados de giro "extra" quedan en el instante t (0..1): arranca en spinTotal y llega a 0.</summary>
        public static float SpinAt(float t, float spinTotal)
        {
            float rest = 1f - Mathf.Clamp01(t);
            return spinTotal * rest * rest * rest;             // frena suave: al final ya no gira
        }

        /// <summary>Altura de rebote (0 = apoyado) en el instante t: unos cuantos rebotes que se apagan.</summary>
        public static float BounceAt(float t)
        {
            t = Mathf.Clamp01(t);
            float decay = Mathf.Pow(1f - t, 1.5f);
            return Mathf.Abs(Mathf.Sin(t * Mathf.PI * 3.2f)) * decay * 1.15f;
        }

        // ------------------------------------------------------------------ Construcción

        public DiceRoller()
        {
            root = new GameObject("Dice3D").transform;
            root.position = Origin;

            die = new GameObject("Die").transform;
            die.SetParent(root, false);
            var mf = die.gameObject.AddComponent<MeshFilter>();
            mf.sharedMesh = RoundedCube(0.5f, 0.12f, 9);
            var mat = new Material(Shader.Find("Standard")) { mainTexture = BuildAtlas() };
            mat.SetFloat("_Glossiness", 0.55f);
            mat.SetFloat("_Metallic", 0f);
            die.gameObject.AddComponent<MeshRenderer>().sharedMaterial = mat;

            // sombra suave sobre el piso
            var sh = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Scenery.Kill(sh.GetComponent<Collider>());
            sh.name = "Shadow";
            sh.transform.SetParent(root, false);
            sh.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            sh.transform.localPosition = new Vector3(0f, 0.002f, 0f);
            sh.GetComponent<Renderer>().sharedMaterial =
                new Material(Shader.Find("Sprites/Default")) { mainTexture = CardboardTextures.CreateRadialSoft(32), color = new Color(0f, 0f, 0f, 0.4f) };
            shadow = sh.transform;

            SetLayerRecursive(root.gameObject, Layer);

            var lg = new GameObject("DiceLight");
            lg.transform.SetParent(root, false);
            lg.transform.rotation = Quaternion.Euler(52f, -28f, 0f);
            light = lg.AddComponent<Light>();
            light.type = LightType.Directional;
            light.color = new Color(1f, 0.96f, 0.88f);
            light.intensity = 0.95f;
            light.cullingMask = 1 << Layer;                    // solo ilumina al dado
            light.shadows = LightShadows.None;

            var cg = new GameObject("DiceCamera");
            cg.transform.SetParent(root, false);
            cam = cg.AddComponent<Camera>();
            cam.orthographic = true;
            cam.orthographicSize = 1.25f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0f, 0f, 0f, 0f);
            cam.cullingMask = 1 << Layer;
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 30f;
            cam.enabled = false;
            cam.transform.localRotation = Quaternion.Euler(34f, 0f, 0f);
            cam.transform.localPosition = new Vector3(0f, 0.95f, 0f) - cam.transform.localRotation * Vector3.forward * 8f;

            if (SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null)
            {
                rt = new RenderTexture(RtSize, RtSize, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4, name = "DiceRT" };
                rt.Create();
                cam.targetTexture = rt;
            }

            // Empieza mostrando una cara cualquiera, ya asentado.
            Face = UnityEngine.Random.Range(1, 7);
            targetRot = TargetRotation(Face, UnityEngine.Random.Range(0f, 360f));
            ApplyPose(1f);
            Render();
        }

        public void Destroy()
        {
            if (cam != null) cam.targetTexture = null;
            if (rt != null) { rt.Release(); Scenery.Kill(rt); }
            if (root != null) Scenery.Kill(root.gameObject);
        }

        /// <summary>Las luces y la cámara de la escena no deben ver al dado (ni al revés).</summary>
        public void ExcludeFromSceneLights(Camera mainCamera)
        {
            foreach (var l in UnityEngine.Object.FindObjectsByType<Light>(FindObjectsSortMode.None))
                if (l != light) l.cullingMask &= ~(1 << Layer);
            if (mainCamera != null) mainCamera.cullingMask &= ~(1 << Layer);
        }

        static void SetLayerRecursive(GameObject go, int layer)
        {
            go.layer = layer;
            foreach (Transform t in go.transform) SetLayerRecursive(t.gameObject, layer);
        }

        // ------------------------------------------------------------------ Tirada

        /// <summary>Tira el dado: elige una cara al azar y gira hasta quedar sobre ella. Ignora el toque si ya está rodando.</summary>
        public void Roll() => Roll(UnityEngine.Random.Range(1, 7));

        public void Roll(int face)
        {
            if (Rolling) return;
            face = Mathf.Clamp(face, 1, 6);
            Rolling = true;
            rolling01 = 0f;
            Face = face;
            targetRot = TargetRotation(face, UnityEngine.Random.Range(0f, 360f));
            spinAxis = UnityEngine.Random.onUnitSphere;
            spinTotal = UnityEngine.Random.Range(620f, 980f) * (UnityEngine.Random.value < 0.5f ? 1f : -1f);
        }

        public void Tick(float dt, bool hovering)
        {
            hover = Mathf.Lerp(hover, hovering && !Rolling ? 1f : 0f, dt <= 0f ? 1f : 1f - Mathf.Exp(-12f * dt));
            if (Rolling)
            {
                rolling01 = Mathf.Min(1f, rolling01 + dt / Duration);
                ApplyPose(rolling01);
                if (rolling01 >= 1f)
                {
                    Rolling = false;
                    ApplyPose(1f);
                    Landed?.Invoke(Face);
                }
                dirty = true;
            }
            if (dirty) { Render(); dirty = false; }
        }

        void ApplyPose(float t)
        {
            float spin = SpinAt(t, spinTotal);
            die.localRotation = Quaternion.AngleAxis(spin, spinAxis == Vector3.zero ? Vector3.up : spinAxis) * targetRot;
            float h = BounceAt(t);
            die.localPosition = new Vector3(0f, 0.5f + h, 0f);
            // la sombra se achica y se aclara con la altura
            float k = 1f / (1f + h * 1.6f);
            shadow.localScale = new Vector3(1.25f * k, 1.25f * k, 1f);
            shadow.GetComponent<Renderer>().sharedMaterial.color = new Color(0f, 0f, 0f, 0.42f * k);
        }

        void Render()
        {
            if (cam != null && rt != null) cam.Render();
        }

        // ------------------------------------------------------------------ Dibujo

        /// <summary>Dibuja el dado en "r" (en la interfaz) y devuelve true si se hizo clic en él. Llamar desde OnGUI.</summary>
        public bool Draw(Rect r)
        {
            bool clicked = false;
            var e = Event.current;
            if (e.type == EventType.MouseDown && e.button == 0 && r.Contains(e.mousePosition))
            {
                clicked = true;
                e.Use();
            }
            if (e.type == EventType.Repaint && rt != null)
            {
                float grow = 1f + 0.08f * hover;
                var rr = new Rect(r.center.x - r.width * 0.5f * grow, r.center.y - r.height * 0.5f * grow, r.width * grow, r.height * grow);
                GUI.DrawTexture(rr, rt, ScaleMode.StretchToFill, true);
            }
            return clicked;
        }

        // ------------------------------------------------------------------ Modelo

        /// <summary>
        /// Cubo redondeado de "half" de semiarista y radio de esquina "radius". UV: cada cara usa su celda del atlas
        /// de 3×2 (cara n -> celda n-1).
        /// </summary>
        static Mesh RoundedCube(float half, float radius, int seg)
        {
            // (normal, eje u, eje v, número de cara)
            var faces = new (Vector3 n, Vector3 u, Vector3 v, int number)[]
            {
                (Vector3.up, Vector3.right, Vector3.forward, 1), (Vector3.down, Vector3.right, Vector3.back, 6),
                (Vector3.forward, Vector3.right, Vector3.down, 2), (Vector3.back, Vector3.right, Vector3.up, 5),
                (Vector3.right, Vector3.back, Vector3.up, 3), (Vector3.left, Vector3.forward, Vector3.up, 4),
            };
            var verts = new List<Vector3>(); var norms = new List<Vector3>(); var uvs = new List<Vector2>(); var tris = new List<int>();
            float inner = 1f - radius / half;
            foreach (var f in faces)
            {
                int start = verts.Count;
                int idx = f.number - 1;
                float cu = idx % 3, cv = idx / 3;
                for (int j = 0; j <= seg; j++)
                    for (int i = 0; i <= seg; i++)
                    {
                        float s = i / (float)seg * 2f - 1f, t = j / (float)seg * 2f - 1f;
                        Vector3 p = f.n + f.u * s + f.v * t;                              // punto sobre el cubo de lado 2
                        Vector3 q = new Vector3(Mathf.Clamp(p.x, -inner, inner), Mathf.Clamp(p.y, -inner, inner), Mathf.Clamp(p.z, -inner, inner));
                        Vector3 nrm = (p - q).normalized;
                        verts.Add((q + nrm * (radius / half)) * half);
                        norms.Add(nrm);
                        float uu = 0.06f + 0.88f * (s * 0.5f + 0.5f), vv = 0.06f + 0.88f * (t * 0.5f + 0.5f);
                        uvs.Add(new Vector2((cu + uu) / 3f, (cv + vv) / 2f));
                    }
                for (int j = 0; j < seg; j++)
                    for (int i = 0; i < seg; i++)
                    {
                        int a = start + j * (seg + 1) + i, b = a + 1, c = a + seg + 1, d = c + 1;
                        // orientación hacia afuera según el sentido de (u × v) respecto a la normal
                        // (a,b,c) mira hacia u × v; se invierte si ese sentido no coincide con la normal de la cara.
                        if (Vector3.Dot(Vector3.Cross(f.u, f.v), f.n) > 0f) { tris.Add(a); tris.Add(b); tris.Add(c); tris.Add(b); tris.Add(d); tris.Add(c); }
                        else { tris.Add(a); tris.Add(c); tris.Add(b); tris.Add(b); tris.Add(c); tris.Add(d); }
                    }
            }
            var mesh = new Mesh { name = "RoundedCube" };
            mesh.SetVertices(verts);
            mesh.SetNormals(norms);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>Atlas de 3×2 con los puntos del 1 al 6 (marfil con puntos oscuros; el 1 es rojo y más grande).</summary>
        static Texture2D BuildAtlas()
        {
            const int cell = 200;
            int w = cell * 3, h = cell * 2;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, name = "DiceAtlas" };
            var px = new Color32[w * h];
            Vector2[][] pips =
            {
                new[] { new Vector2(0.5f, 0.5f) },
                new[] { new Vector2(0.27f, 0.73f), new Vector2(0.73f, 0.27f) },
                new[] { new Vector2(0.27f, 0.73f), new Vector2(0.5f, 0.5f), new Vector2(0.73f, 0.27f) },
                new[] { new Vector2(0.27f, 0.27f), new Vector2(0.27f, 0.73f), new Vector2(0.73f, 0.27f), new Vector2(0.73f, 0.73f) },
                new[] { new Vector2(0.27f, 0.27f), new Vector2(0.27f, 0.73f), new Vector2(0.5f, 0.5f), new Vector2(0.73f, 0.27f), new Vector2(0.73f, 0.73f) },
                new[] { new Vector2(0.27f, 0.25f), new Vector2(0.27f, 0.5f), new Vector2(0.27f, 0.75f), new Vector2(0.73f, 0.25f), new Vector2(0.73f, 0.5f), new Vector2(0.73f, 0.75f) },
            };
            Color ivory = new Color(0.97f, 0.94f, 0.86f), ink = new Color(0.11f, 0.09f, 0.09f), red = new Color(0.80f, 0.13f, 0.13f);
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int cx = x / cell, cy = y / cell;
                    int number = cy * 3 + cx + 1;
                    float u = (x % cell + 0.5f) / cell, v = (y % cell + 0.5f) / cell;
                    float noise = (Mathf.PerlinNoise(x * 0.09f, y * 0.09f) - 0.5f) * 0.05f;
                    Color c = ivory * (1f + noise);
                    // un leve oscurecimiento hacia los bordes de la cara (da volumen a las esquinas)
                    float edge = Mathf.Min(Mathf.Min(u, 1f - u), Mathf.Min(v, 1f - v));
                    c *= Mathf.Lerp(0.82f, 1f, Mathf.Clamp01(edge / 0.16f));
                    float radius = number == 1 ? 0.15f : 0.095f;
                    Color pipColor = number == 1 ? red : ink;
                    foreach (var p in pips[number - 1])
                    {
                        float d = Vector2.Distance(new Vector2(u, v), p);
                        float a = Mathf.Clamp01((radius - d) * cell * 0.5f + 0.5f);          // borde suave
                        if (a > 0f) c = Color.Lerp(c, pipColor, a);
                    }
                    c.a = 1f;
                    px[y * w + x] = c;
                }
            tex.SetPixels32(px);
            tex.Apply(true);
            return tex;
        }
    }
}
