using CardboardPets.Core;
using UnityEngine;

namespace CardboardPets.Table
{
    /// <summary>
    /// Una decoración sobre la mesa: firme donde se la deja (las criaturas y la pelota chocan contra ella).
    /// El jugador la arrastra, la gira o la tira al cesto. Al llegar del taller, una lámina baja y se encastra
    /// en la otra.
    /// </summary>
    public class DecorationActor : MonoBehaviour
    {
        public const int Layer = 11;
        public const float TurnStep = 15f;
        const float HeldLift = 0.45f;
        const float TrashTime = 0.7f;
        const float AssembleDelay = 0.55f, AssembleTime = 0.6f;
        /// <summary>Hasta qué altura estorba a las criaturas (lo de más arriba, como la copa, lo pasan por debajo).</summary>
        const float BlockHeight = 1.5f;

        public DecorationData Data { get; private set; }
        public Vector2 Ground;                          // posición en la mesa (X, Z)
        public float Yaw;
        public bool Held { get; private set; }
        public bool Hovered;
        public bool Trashed { get; private set; }
        public bool IsGone { get; private set; }
        public float TrashProgress => trashT;
        /// <summary>¿Todavía está bajando la segunda lámina?</summary>
        public bool Assembling => assembleT < AssembleDelay + AssembleTime;

        /// <summary>Alto y medio ancho en el mundo.</summary>
        public float Height { get; private set; }
        public float HalfWidth { get; private set; }
        public float HalfThickness { get; private set; }

        float surfaceY, scale, lift, popT = 1f, hoverScale = 1f, trashT;
        float assembleT = AssembleDelay + AssembleTime;
        float liftVel, shownYaw, yawVel, lowHalf;
        System.Func<Vector3> trashTarget;
        Vector3 trashFrom;
        GameObject view, shadow;
        Transform second;                               // la lámina que baja al encastrar

        public void Init(DecorationData data, float surfaceY, float scale, Material edge, Material face, bool arriving)
        {
            Data = data;
            this.surfaceY = surfaceY;
            this.scale = scale;
            Yaw = shownYaw = data.Yaw;
            Ground = new Vector2(data.Position.x, data.Position.z);

            view = DecorationView.Build(data, transform, edge, face, Layer);
            view.transform.localScale = Vector3.one * scale;
            second = view.transform.Find("Part1");
            gameObject.layer = Layer;
            shadow = BlobShadow.Create("DecorationShadow");
            shadow.transform.SetParent(transform.parent, false);

            Measure();
            if (arriving)
            {
                popT = 0f;
                assembleT = 0f;
                PlaceSecond();
            }
            Apply();
        }

        void Measure()
        {
            float top = 0f, half = 0f, low = 0f;
            float limit = BlockHeight / scale;
            var pts = Data.Half;
            for (int i = 0; i < pts.Length; i++)
            {
                Vector2 p = pts[i];
                top = Mathf.Max(top, p.y);
                half = Mathf.Max(half, p.x);
                if (p.y <= limit) low = Mathf.Max(low, p.x);
                if (i + 1 < pts.Length && (p.y - limit) * (pts[i + 1].y - limit) < 0f)     // el lado cruza la altura límite
                    low = Mathf.Max(low, Mathf.Lerp(p.x, pts[i + 1].x, (limit - p.y) / (pts[i + 1].y - p.y)));
            }
            Height = top * scale;
            HalfWidth = half * scale;
            lowHalf = low * scale;
            HalfThickness = Data.Thickness * 0.5f * scale;
        }

        /// <summary>El tramo que ocupa sobre la mesa la lámina "part" (0 o 1), visto desde arriba.</summary>
        public void Footprint(int part, out Vector2 a, out Vector2 b)
        {
            Vector3 d = Quaternion.Euler(0f, Yaw + part * 90f, 0f) * Vector3.right;
            var dir = new Vector2(d.x, d.z) * lowHalf;
            a = Ground - dir;
            b = Ground + dir;
        }

        /// <summary>Punto sobre ella donde va su ficha.</summary>
        public Vector3 CardAnchor => transform.position + Vector3.up * Height;

        public void Grab()
        {
            FinishAssembly();
            Held = true;
            Hovered = false;
            SetColliders(false);                        // en la mano no empuja nada
        }

        public void Drop(Vector2 at)
        {
            Held = false;
            Ground = at;
            SetColliders(true);
            Store();
        }

        public void Turn(float degrees)
        {
            Yaw = Mathf.Repeat(Yaw + degrees, 360f);
            Store();
        }

        /// <summary>Guarda en el dato dónde quedó.</summary>
        public void Store()
        {
            Data.HasPosition = true;
            Data.Position = new Vector3(Ground.x, 0f, Ground.y);
            Data.Yaw = Yaw;
        }

        public void Trash(System.Func<Vector3> target)
        {
            FinishAssembly();
            Held = false;
            Trashed = true;
            trashT = 0f;
            trashFrom = transform.position;
            trashTarget = target;
            SetColliders(false);
        }

        void SetColliders(bool on)
        {
            foreach (var c in view.GetComponentsInChildren<Collider>()) c.enabled = on;
        }

        void FinishAssembly()
        {
            assembleT = AssembleDelay + AssembleTime;
            popT = 1f;
            PlaceSecond();
        }

        /// <summary>La segunda lámina espera en el aire, cae como por peso y encaja.</summary>
        void PlaceSecond()
        {
            float u = Mathf.Clamp01((assembleT - AssembleDelay) / AssembleTime);
            float drop = (Height / scale) * 0.75f + 0.6f;
            second.localPosition = new Vector3(0f, drop * (1f - u * u), 0f);
        }

        public void Tick(float dt)
        {
            if (Trashed)
            {
                trashT += dt / TrashTime;
                float u = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(trashT));
                Vector3 to = trashTarget != null ? trashTarget() : trashFrom;
                transform.position = Vector3.Lerp(trashFrom, to, u) + Vector3.up * (Mathf.Sin(u * Mathf.PI) * 1.2f);
                transform.localScale = Vector3.one * Mathf.Max(0.001f, 1f - u * u);
                transform.rotation = Quaternion.Euler(0f, shownYaw + u * 220f, Mathf.Sin(u * 9f) * 15f);
                shadow.SetActive(false);
                if (trashT >= 1f) IsGone = true;
                return;
            }
            popT = Mathf.Min(1f, popT + dt / 0.45f);
            if (Assembling)
            {
                assembleT += dt;
                PlaceSecond();
                if (!Assembling) SmokePuff.Spawn(new Vector3(Ground.x, surfaceY + 0.25f, Ground.y), 0.9f);    // ¡clac!
            }
            lift = Mathf.SmoothDamp(lift, Held ? HeldLift : 0f, ref liftVel, 0.09f, Mathf.Infinity, dt);
            hoverScale = Mathf.Lerp(hoverScale, Hovered && !Held ? 1.04f : 1f, 1f - Mathf.Exp(-14f * dt));
            shownYaw = Mathf.SmoothDampAngle(shownYaw, Yaw, ref yawVel, 0.08f, Mathf.Infinity, dt);
            Apply();
        }

        void Apply()
        {
            float pop = popT >= 1f ? 1f : HopAnimation.EaseOutBack(popT);
            transform.position = new Vector3(Ground.x, surfaceY + lift, Ground.y);
            transform.rotation = Quaternion.Euler(0f, shownYaw, 0f);
            transform.localScale = Vector3.one * (Mathf.Max(0.001f, pop) * hoverScale);
            float k = Mathf.Clamp01(lift / HeldLift);
            BlobShadow.Place(shadow, new Vector3(Ground.x, surfaceY + 0.012f, Ground.y),
                             Mathf.Max(0.4f, HalfWidth * 0.95f) * Mathf.Lerp(1f, 0.85f, k), Mathf.Lerp(0.34f, 0.2f, k));
        }

        void OnDestroy()
        {
            if (shadow == null) return;
            var r = shadow.GetComponent<Renderer>();
            if (r != null) Scenery.Kill(r.sharedMaterial);
            Scenery.Kill(shadow);
        }

        /// <summary>Punto del segmento ab más cercano a p.</summary>
        public static Vector2 ClosestOnSegment(Vector2 p, Vector2 a, Vector2 b) => PolygonUtils.ClosestPointOnSegment(p, a, b);

        /// <summary>Distancia entre dos segmentos en el plano (0 si se cruzan).</summary>
        public static float SegmentDistance(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
        {
            float Side(Vector2 p, Vector2 q, Vector2 r) => (q.x - p.x) * (r.y - p.y) - (q.y - p.y) * (r.x - p.x);
            if (Side(a, b, c) * Side(a, b, d) < 0f && Side(c, d, a) * Side(c, d, b) < 0f) return 0f;
            return Mathf.Min(
                Mathf.Min(Vector2.Distance(a, ClosestOnSegment(a, c, d)), Vector2.Distance(b, ClosestOnSegment(b, c, d))),
                Mathf.Min(Vector2.Distance(c, ClosestOnSegment(c, a, b)), Vector2.Distance(d, ClosestOnSegment(d, a, b))));
        }
    }
}
