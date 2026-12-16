using System.Collections.Generic;
using CardboardPets.Core;
using UnityEngine;

namespace CardboardPets.Painting
{
    /// <summary>
    /// Gizmos de transformación al estilo de Unity: Mover (flechas, cuadros de plano y bola central en el
    /// plano de la pantalla), Rotar (anillos por eje con un sector que muestra el ángulo girado) y Escalar
    /// (ejes con cubos + cubo central uniforme). Mover usa ejes globales; Rotar y Escalar, los locales.
    /// Se dibujan siempre encima, con tamaño constante en pantalla, se atenúan cuando un eje mira a la
    /// cámara y el movimiento se suaviza para que no sea brusco. Con Ctrl se ajusta a pasos (0.1 / 15° / 0.1x).
    /// </summary>
    public class TransformGizmo
    {
        public enum Tool { Move, Rotate, Scale }

        public Tool tool = Tool.Move;
        public Transform target;
        public bool Dragging => active >= 0;
        public bool Hovering => hover >= 0;

        const float PickPixels = 13f;
        const int Center = 3;           // bola / cubo central (mover / escalar)
        const int PlaneBase = 4;        // 4 = XY, 5 = XZ, 6 = YZ (solo mover)
        const float Follow = 22f;       // rapidez del suavizado (1/s)

        // Colores suaves y cálidos (a tono con el cartón), con un contorno oscuro que los separa de cualquier fondo.
        static readonly Color[] AxisColors =
        {
            new Color(0.96f, 0.38f, 0.38f), new Color(0.53f, 0.84f, 0.45f), new Color(0.39f, 0.63f, 0.98f), new Color(1f, 0.97f, 0.90f)
        };
        static readonly Color OutlineColor = new Color(0.10f, 0.07f, 0.05f);
        static readonly int[] PlaneColor = { 2, 1, 0 };      // XY -> azul (Z), XZ -> verde (Y), YZ -> rojo (X)
        static readonly Color Highlight = new Color(1f, 0.85f, 0.30f);

        readonly Transform root;
        readonly Transform[] moveH = new Transform[7], rotH = new Transform[3], scaleH = new Transform[4];
        readonly Transform[] ringThick = new Transform[3];
        readonly Material[][] mats = new Material[3][];      // por herramienta: material de cada manija
        readonly Material[][] outl = new Material[3][];      // y el de su contorno oscuro (se dibuja justo debajo)
        readonly Material wedgeMat;
        readonly Mesh wedgeMesh;
        readonly GameObject wedgeGo;
        Camera cam;
        float size = 1f;
        readonly float[] fade = { 1f, 1f, 1f };              // atenuación por eje (mirando a la cámara)

        int hover = -1, active = -1;

        // estado del arrastre
        Vector3 startPos, startAxis, hit0, planeNormal;
        Quaternion startRot;
        Vector3 startScale;
        float t0, dist0, lastRaw, accum;
        Vector2 originScreen0, mouse0;

        // valores deseados (el objeto los persigue con suavizado)
        Vector3 wantPos, wantScale;
        Quaternion wantRot;

        public TransformGizmo(Transform parent)
        {
            root = new GameObject("TransformGizmo").transform;
            root.SetParent(parent, false);
            var shader = Resources.Load<Shader>("Shaders/CardboardGizmo");
            if (shader == null) shader = Shader.Find("Sprites/Default");

            mats[0] = NewMats(shader, 7);
            mats[1] = NewMats(shader, 3);
            mats[2] = NewMats(shader, 4);
            outl[0] = NewOutlines(shader, 7);
            outl[1] = NewOutlines(shader, 3);
            outl[2] = NewOutlines(shader, 4);
            BuildMove();
            BuildRotate();
            BuildScale();

            wedgeMat = new Material(shader) { color = new Color(1f, 1f, 1f, 0.3f) };
            wedgeMesh = new Mesh { name = "GizmoWedge" };
            wedgeGo = new GameObject("GizmoWedge");
            wedgeGo.AddComponent<MeshFilter>().sharedMesh = wedgeMesh;
            wedgeGo.AddComponent<MeshRenderer>().sharedMaterial = wedgeMat;
            wedgeGo.SetActive(false);

            root.gameObject.SetActive(false);
        }

        static Material[] NewMats(Shader sh, int n)
        {
            var m = new Material[n];
            for (int i = 0; i < n; i++) m[i] = new Material(sh) { color = AxisColors[ColorIndex(i)] };
            return m;
        }

        static Material[] NewOutlines(Shader sh, int n)
        {
            var m = new Material[n];
            for (int i = 0; i < n; i++) m[i] = new Material(sh) { color = new Color(OutlineColor.r, OutlineColor.g, OutlineColor.b, 0.6f), renderQueue = 4009 };
            return m;
        }

        static int ColorIndex(int handle) => handle >= PlaneBase ? PlaneColor[handle - PlaneBase] : handle;

        public void Dispose()
        {
            if (root != null) Scenery.Kill(root.gameObject);
            if (wedgeGo != null) Scenery.Kill(wedgeGo);
            if (wedgeMesh != null) Scenery.Kill(wedgeMesh);
        }

        public void Hide()
        {
            if (root.gameObject.activeSelf) root.gameObject.SetActive(false);
            wedgeGo.SetActive(false);
            hover = active = -1;
        }

        // ------------------------------------------------------------------ Modelos (a lo largo de +Y local; longitud 1)

        static Transform Group(Transform parent, string name)
        {
            var g = new GameObject(name).transform;
            g.SetParent(parent, false);
            return g;
        }

        // Cada forma se crea dos veces: primero el contorno oscuro (un poco más grande) y encima el color.

        static readonly Vector2[] ArrowHead =
        {
            new Vector2(0.105f, 0f), new Vector2(0.098f, 0.045f), new Vector2(0.065f, 0.12f), new Vector2(0.025f, 0.195f), new Vector2(0f, 0.215f)
        };

        static Vector2[] Grow(Vector2[] p, float by)
        {
            var r = new Vector2[p.Length];
            for (int i = 0; i < p.Length; i++) r[i] = new Vector2(p[i].x + by, p[i].y + (i == p.Length - 1 ? by : 0f));
            return r;
        }

        void BuildMove()
        {
            for (int i = 0; i < 3; i++)
            {
                var h = Group(root, "Move" + i); moveH[i] = h;
                Scenery.Rod("ShaftO", h, new Vector3(0f, 0.07f, 0f), new Vector3(0f, 0.80f, 0f), 0.046f, outl[0][i]);
                Scenery.Lathe("HeadO", h, new Vector3(0f, 0.78f, 0f), Grow(ArrowHead, 0.022f), outl[0][i], 20);
                Scenery.Rod("Shaft", h, new Vector3(0f, 0.08f, 0f), new Vector3(0f, 0.79f, 0f), 0.03f, mats[0][i]);
                Scenery.Lathe("Head", h, new Vector3(0f, 0.78f, 0f), ArrowHead, mats[0][i], 20);
                Scenery.Lathe("HeadBase", h, new Vector3(0f, 0.78f, 0f), new[] { new Vector2(0f, 0f), new Vector2(0.105f, 0f) }, mats[0][i], 20);
            }
            moveH[Center] = Group(root, "MoveCenter");
            Scenery.Sphere("BallO", moveH[Center], Vector3.zero, Vector3.one * 0.205f, outl[0][Center]);
            Scenery.Sphere("Ball", moveH[Center], Vector3.zero, Vector3.one * 0.15f, mats[0][Center]);

            // Cuadros de plano (se dibujan en el plano XZ local del grupo y se giran al plano que representan).
            for (int i = 0; i < 3; i++)
            {
                var h = Group(root, "MovePlane" + i); moveH[PlaneBase + i] = h;
                Scenery.Box("SquareO", h, new Vector3(0.42f, 0f, 0.42f), new Vector3(0.31f, 0.004f, 0.31f), outl[0][PlaneBase + i]);
                Scenery.Box("Square", h, new Vector3(0.42f, 0f, 0.42f), new Vector3(0.25f, 0.006f, 0.25f), mats[0][PlaneBase + i]);
            }
            moveH[PlaneBase + 0].rotation = Quaternion.Euler(-90f, 0f, 0f);      // XY
            moveH[PlaneBase + 1].rotation = Quaternion.identity;                  // XZ
            moveH[PlaneBase + 2].rotation = Quaternion.Euler(0f, 0f, 90f);        // YZ
        }

        void BuildRotate()
        {
            for (int i = 0; i < 3; i++)
            {
                var h = Group(root, "Rot" + i); rotH[i] = h;
                MakeRing(h, "RingO", 0.034f, outl[1][i]);
                MakeRing(h, "Ring", 0.019f, mats[1][i]);
                ringThick[i] = MakeRing(h, "RingThick", 0.036f, mats[1][i]);
                ringThick[i].gameObject.SetActive(false);
            }
        }

        static Transform MakeRing(Transform parent, string name, float tube, Material mat)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = Torus(0.9f, tube, 72, 10);
            go.AddComponent<MeshRenderer>().sharedMaterial = mat;
            return go.transform;
        }

        void BuildScale()
        {
            for (int i = 0; i < 3; i++)
            {
                var h = Group(root, "Scale" + i); scaleH[i] = h;
                Scenery.Rod("StemO", h, new Vector3(0f, 0.07f, 0f), new Vector3(0f, 0.88f, 0f), 0.044f, outl[2][i]);
                Scenery.Box("CubeO", h, new Vector3(0f, 0.93f, 0f), Vector3.one * 0.185f, outl[2][i]);
                Scenery.Rod("Stem", h, new Vector3(0f, 0.08f, 0f), new Vector3(0f, 0.87f, 0f), 0.028f, mats[2][i]);
                Scenery.Box("Cube", h, new Vector3(0f, 0.93f, 0f), Vector3.one * 0.135f, mats[2][i]);
            }
            scaleH[Center] = Group(root, "ScaleCenter");
            Scenery.Box("CubeO", scaleH[Center], Vector3.zero, Vector3.one * 0.235f, outl[2][Center]);
            Scenery.Box("Cube", scaleH[Center], Vector3.zero, Vector3.one * 0.175f, mats[2][Center]);
        }

        static Mesh Torus(float R, float r, int segs, int sides)
        {
            var v = new List<Vector3>(); var t = new List<int>();
            for (int i = 0; i <= segs; i++)
            {
                float a = i / (float)segs * Mathf.PI * 2f;
                Vector3 c = new Vector3(Mathf.Cos(a) * R, 0f, Mathf.Sin(a) * R);
                Vector3 outDir = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                for (int j = 0; j < sides; j++)
                {
                    float b = j / (float)sides * Mathf.PI * 2f;
                    v.Add(c + outDir * (Mathf.Cos(b) * r) + Vector3.up * (Mathf.Sin(b) * r));
                }
            }
            for (int i = 0; i < segs; i++)
                for (int j = 0; j < sides; j++)
                {
                    int a0 = i * sides + j, a1 = i * sides + (j + 1) % sides;
                    int b0 = (i + 1) * sides + j, b1 = (i + 1) * sides + (j + 1) % sides;
                    t.Add(a0); t.Add(b0); t.Add(a1);
                    t.Add(a1); t.Add(b0); t.Add(b1);
                }
            var m = new Mesh { name = "GizmoTorus" };
            m.SetVertices(v); m.SetTriangles(t, 0); m.RecalculateBounds();
            return m;
        }

        // ------------------------------------------------------------------ Matemática (estática y comprobable)

        /// <summary>Parámetro t del punto de la recta (o + a·t) más cercano al rayo; NaN si son casi paralelos.</summary>
        public static float RayAxisParam(Ray ray, Vector3 o, Vector3 a)
        {
            a.Normalize();
            Vector3 d = ray.direction.normalized, w0 = o - ray.origin;
            float b = Vector3.Dot(a, d), dd = Vector3.Dot(a, w0), e = Vector3.Dot(d, w0);
            float den = 1f - b * b;
            if (den < 0.02f) return float.NaN;           // casi paralelos: el punto salta muy lejos
            return (b * e - dd) / den;
        }

        public static bool RayPlane(Ray ray, Vector3 point, Vector3 normal, out Vector3 hit)
        {
            var plane = new Plane(normal.normalized, point);
            if (plane.Raycast(ray, out float enter)) { hit = ray.GetPoint(enter); return true; }
            hit = default;
            return false;
        }

        /// <summary>Distancia en 2D de un punto a un segmento.</summary>
        public static float DistToSegment(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 ab = b - a;
            float len2 = ab.sqrMagnitude;
            float t = len2 < 1e-6f ? 0f : Mathf.Clamp01(Vector2.Dot(p - a, ab) / len2);
            return Vector2.Distance(p, a + ab * t);
        }

        /// <summary>¿El punto cae dentro del cuadrilátero convexo (a,b,c,d)?</summary>
        public static bool InQuad(Vector2 p, Vector2 a, Vector2 b, Vector2 c, Vector2 d)
        {
            float s0 = Cross(b - a, p - a), s1 = Cross(c - b, p - b), s2 = Cross(d - c, p - c), s3 = Cross(a - d, p - d);
            bool neg = s0 < 0 || s1 < 0 || s2 < 0 || s3 < 0, pos = s0 > 0 || s1 > 0 || s2 > 0 || s3 > 0;
            return !(neg && pos);
        }

        static float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;
        static float Smooth(float e0, float e1, float x) { float t = Mathf.Clamp01((x - e0) / (e1 - e0)); return t * t * (3f - 2f * t); }
        static float Snap(float v, float step) => Mathf.Round(v / step) * step;

        // ------------------------------------------------------------------ Bucle

        Vector3 AxisDir(int i, bool local)
        {
            Vector3 w = i == 0 ? Vector3.right : i == 1 ? Vector3.up : Vector3.forward;
            return local ? target.rotation * w : w;
        }

        bool ToScreen(Vector3 world, out Vector2 s)
        {
            Vector3 p = cam.WorldToScreenPoint(world);
            s = new Vector2(p.x, p.y);
            return p.z > 0.01f;
        }

        static bool Ctrl => Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);

        /// <summary>
        /// Actualiza y dibuja el gizmo. mouse en píxeles de pantalla (origen abajo-izquierda).
        /// Devuelve true si el gizmo usa el ratón (sobre una manija o arrastrando).
        /// </summary>
        public bool Tick(Camera camera, Vector2 mouse, bool down, bool held, bool up, bool enabled)
        {
            cam = camera;
            if (target == null || !enabled) { Hide(); return false; }
            if (!root.gameObject.activeSelf) root.gameObject.SetActive(true);

            float dt = Time.unscaledDeltaTime;
            float k = dt <= 0f ? 1f : 1f - Mathf.Exp(-Follow * Mathf.Min(dt, 0.05f));
            if (active >= 0) ApplyWanted(k);

            Vector3 o = target.position;
            size = Mathf.Max(0.05f, Vector3.Distance(cam.transform.position, o) * 0.21f);
            root.position = o;
            root.localScale = Vector3.one * size;

            bool local = tool != Tool.Move;
            var group = tool == Tool.Move ? moveH : tool == Tool.Rotate ? rotH : scaleH;
            SetVisible(moveH, tool == Tool.Move);
            SetVisible(rotH, tool == Tool.Rotate);
            SetVisible(scaleH, tool == Tool.Scale);

            Vector3 view = cam.transform.forward;
            for (int i = 0; i < 3; i++)
            {
                Vector3 a = AxisDir(i, local);
                group[i].rotation = Quaternion.FromToRotation(Vector3.up, a);
                // Una flecha o un eje de escala que apunta casi a la cámara se atenúa (como en Unity).
                float facing = Mathf.Abs(Vector3.Dot(a, view));
                fade[i] = tool == Tool.Rotate ? 1f : 1f - 0.8f * Smooth(0.90f, 0.985f, facing);
            }
            if (group.Length > Center && group[Center] != null) group[Center].rotation = cam.transform.rotation;

            if (active < 0)
            {
                hover = Pick(mouse, o, local);
                if (down && hover >= 0) BeginDrag(hover, mouse, o);
            }
            else if (held) Drag(mouse, o);

            if (active >= 0 && (up || !held))
            {
                ApplyWanted(1f);                       // termina exactamente donde se pidió
                active = -1;
                wedgeGo.SetActive(false);
            }

            Style(Dragging ? active : hover);
            return Dragging || hover >= 0;
        }

        void ApplyWanted(float k)
        {
            if (tool == Tool.Move) target.position = Vector3.Lerp(target.position, wantPos, k);
            else if (tool == Tool.Rotate) target.rotation = Quaternion.Slerp(target.rotation, wantRot, k);
            else target.localScale = Vector3.Lerp(target.localScale, wantScale, k);
        }

        static void SetVisible(Transform[] g, bool on)
        {
            foreach (var t in g) if (t != null && t.gameObject.activeSelf != on) t.gameObject.SetActive(on);
        }

        /// <summary>Colores (con atenuación), resaltado y engrosado de la manija activa.</summary>
        void Style(int hot)
        {
            var m = mats[(int)tool];
            var group = tool == Tool.Move ? moveH : tool == Tool.Rotate ? rotH : scaleH;
            for (int i = 0; i < m.Length; i++)
            {
                Color c = i == hot ? Highlight : AxisColors[ColorIndex(i)];
                float a = i < 3 ? 0.18f + 0.78f * fade[i] : (i >= PlaneBase ? 0.55f : 0.95f);
                if (i == hot) a = 1f;
                m[i].color = new Color(c.r, c.g, c.b, a);
                outl[(int)tool][i].color = new Color(OutlineColor.r, OutlineColor.g, OutlineColor.b, 0.62f * a);

                if (tool == Tool.Rotate) { if (ringThick[i] != null) ringThick[i].gameObject.SetActive(i == hot); }
                else if (group[i] != null && i < 3) group[i].localScale = i == hot ? new Vector3(1.4f, 1f, 1.4f) : Vector3.one;
                else if (group[i] != null) group[i].localScale = Vector3.one * (i == hot ? 1.2f : 1f);
            }
        }

        // ------------------------------------------------------------------ Selección en pantalla

        int Pick(Vector2 mouse, Vector3 o, bool local)
        {
            int best = -1;
            float bestD = PickPixels;

            if (tool != Tool.Rotate && ToScreen(o, out Vector2 c) && Vector2.Distance(mouse, c) < PickPixels * 1.1f) return Center;

            Vector3 view = cam.transform.forward;
            for (int i = 0; i < 3; i++)
            {
                Vector3 a = AxisDir(i, local);
                if (tool != Tool.Rotate && Mathf.Abs(Vector3.Dot(a, view)) > 0.985f) continue;   // casi de frente: no se puede arrastrar
                float d = float.MaxValue;
                if (tool == Tool.Rotate)
                {
                    GetPlaneBasis(a, out Vector3 u, out Vector3 v);
                    Vector2 prev = default; bool hasPrev = false;
                    for (int k = 0; k <= 48; k++)
                    {
                        float ang = k / 48f * Mathf.PI * 2f;
                        Vector3 w = o + (u * Mathf.Cos(ang) + v * Mathf.Sin(ang)) * (0.9f * size);
                        if (!ToScreen(w, out Vector2 s)) { hasPrev = false; continue; }
                        if (hasPrev) d = Mathf.Min(d, DistToSegment(mouse, prev, s));
                        prev = s; hasPrev = true;
                    }
                }
                else
                {
                    float len = tool == Tool.Move ? 1.03f : 0.98f;
                    if (ToScreen(o, out Vector2 s0) && ToScreen(o + a * (len * size), out Vector2 s1))
                        d = DistToSegment(mouse, s0, s1);
                }
                if (d < bestD) { bestD = d; best = i; }
            }

            // cuadros de plano (solo al mover), si no hay un eje bajo el cursor
            if (best < 0 && tool == Tool.Move)
            {
                for (int p = 0; p < 3; p++)
                {
                    PlaneAxes(p, out Vector3 e1, out Vector3 e2);
                    float lo = 0.29f * size, hi = 0.55f * size;
                    if (ToScreen(o + e1 * lo + e2 * lo, out Vector2 q0) && ToScreen(o + e1 * hi + e2 * lo, out Vector2 q1) &&
                        ToScreen(o + e1 * hi + e2 * hi, out Vector2 q2) && ToScreen(o + e1 * lo + e2 * hi, out Vector2 q3) &&
                        InQuad(mouse, q0, q1, q2, q3))
                        return PlaneBase + p;
                }
            }
            return best;
        }

        /// <summary>Ejes que generan cada plano de mover: 0 = XY, 1 = XZ, 2 = YZ.</summary>
        static void PlaneAxes(int p, out Vector3 e1, out Vector3 e2)
        {
            if (p == 0) { e1 = Vector3.right; e2 = Vector3.up; }
            else if (p == 1) { e1 = Vector3.right; e2 = Vector3.forward; }
            else { e1 = Vector3.up; e2 = Vector3.forward; }
        }

        static void GetPlaneBasis(Vector3 axis, out Vector3 u, out Vector3 v)
        {
            u = Vector3.Cross(axis, Mathf.Abs(axis.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
            v = Vector3.Cross(axis, u);
        }

        // ------------------------------------------------------------------ Arrastre

        void BeginDrag(int handle, Vector2 mouse, Vector3 o)
        {
            active = handle;
            startPos = target.position;
            startRot = target.rotation;
            startScale = target.localScale;
            wantPos = startPos; wantRot = startRot; wantScale = startScale;
            mouse0 = mouse;
            Ray ray = cam.ScreenPointToRay(mouse);

            if (tool == Tool.Move)
            {
                if (handle == Center) { planeNormal = -cam.transform.forward; RayPlane(ray, startPos, planeNormal, out hit0); }
                else if (handle >= PlaneBase)
                {
                    int p = handle - PlaneBase;
                    planeNormal = p == 0 ? Vector3.forward : p == 1 ? Vector3.up : Vector3.right;
                    if (!RayPlane(ray, startPos, planeNormal, out hit0)) active = -1;
                }
                else { startAxis = AxisDir(handle, false); t0 = RayAxisParam(ray, startPos, startAxis); }
            }
            else if (tool == Tool.Rotate)
            {
                startAxis = AxisDir(handle, true);
                if (!RayPlane(ray, startPos, startAxis, out hit0)) { active = -1; return; }
                lastRaw = 0f; accum = 0f;
                var c = AxisColors[handle];
                wedgeMat.color = new Color(c.r, c.g, c.b, 0.32f);
            }
            else
            {
                if (handle == Center)
                {
                    ToScreen(o, out originScreen0);
                    dist0 = Mathf.Max(8f, Vector2.Distance(mouse, originScreen0));
                }
                else { startAxis = AxisDir(handle, true); t0 = RayAxisParam(ray, startPos, startAxis); }
            }
        }

        void Drag(Vector2 mouse, Vector3 o)
        {
            Ray ray = cam.ScreenPointToRay(mouse);
            bool snap = Ctrl;

            if (tool == Tool.Move)
            {
                Vector3 delta;
                if (active == Center || active >= PlaneBase)
                {
                    if (!RayPlane(ray, startPos, planeNormal, out Vector3 hit)) return;
                    delta = hit - hit0;
                }
                else
                {
                    float t = RayAxisParam(ray, startPos, startAxis);
                    if (float.IsNaN(t) || float.IsNaN(t0)) return;
                    delta = startAxis * (t - t0);
                }
                if (snap) delta = new Vector3(Snap(delta.x, 0.1f), Snap(delta.y, 0.1f), Snap(delta.z, 0.1f));
                wantPos = startPos + delta;
            }
            else if (tool == Tool.Rotate)
            {
                float ang;
                if (Mathf.Abs(Vector3.Dot(startAxis, cam.transform.forward)) < 0.22f)
                {
                    // El plano de giro está casi de canto: se gira según el movimiento horizontal del mouse.
                    ang = (mouse.x - mouse0.x) * 0.45f;
                }
                else if (RayPlane(ray, startPos, startAxis, out Vector3 hit))
                {
                    float raw = Vector3.SignedAngle(hit0 - startPos, hit - startPos, startAxis);
                    accum += Mathf.DeltaAngle(lastRaw, raw);          // continuo: no salta al cruzar ±180°
                    lastRaw = raw;
                    ang = accum;
                }
                else return;
                if (snap) ang = Snap(ang, 15f);
                wantRot = Quaternion.AngleAxis(ang, startAxis) * startRot;
                UpdateWedge(ang);
            }
            else
            {
                if (active == Center)
                {
                    float f = Mathf.Clamp(Vector2.Distance(mouse, originScreen0) / dist0, 0.1f, 10f);
                    if (snap) f = Snap(f, 0.1f);
                    wantScale = startScale * Mathf.Max(0.05f, f);
                }
                else
                {
                    float t = RayAxisParam(ray, startPos, startAxis);
                    if (float.IsNaN(t) || float.IsNaN(t0) || Mathf.Abs(t0) < 0.03f * size) return;
                    float f = Mathf.Clamp(t / t0, 0.1f, 10f);
                    if (snap) f = Snap(f, 0.1f);
                    Vector3 s = startScale;
                    s[active] = startScale[active] * Mathf.Max(0.05f, f);
                    wantScale = s;
                }
            }
        }

        /// <summary>Sector que muestra cuánto se giró (en el plano del anillo, ya en coordenadas del mundo).</summary>
        void UpdateWedge(float angleDeg)
        {
            Vector3 v0 = Vector3.ProjectOnPlane(hit0 - startPos, startAxis).normalized;
            float radius = 0.9f * size;
            int segs = Mathf.Clamp(Mathf.CeilToInt(Mathf.Abs(angleDeg) / 6f), 1, 90);

            var verts = new Vector3[segs + 2];
            var tris = new int[segs * 3];
            verts[0] = Vector3.zero;
            for (int i = 0; i <= segs; i++)
                verts[i + 1] = Quaternion.AngleAxis(angleDeg * (i / (float)segs), startAxis) * v0 * radius;
            for (int i = 0; i < segs; i++) { tris[i * 3] = 0; tris[i * 3 + 1] = i + 1; tris[i * 3 + 2] = i + 2; }

            wedgeGo.transform.SetPositionAndRotation(startPos, Quaternion.identity);
            wedgeMesh.Clear();
            wedgeMesh.vertices = verts;
            wedgeMesh.triangles = tris;
            wedgeMesh.RecalculateBounds();
            if (!wedgeGo.activeSelf) wedgeGo.SetActive(true);
        }
    }
}
