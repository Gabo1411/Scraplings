using System.Collections.Generic;
using CardboardPets.Core;
using UnityEngine;

namespace CardboardPets.Table
{
    /// <summary>
    /// Juguete: una pelota de papel arrugado. Es un cuerpo rígido (rueda, rebota poco, cae de la mesa). Las criaturas
    /// la patean, el jugador la agarra y la tira, y si pega a una criatura de pie la manda volando como cuando se la
    /// tira de la mesa (ver ResolveContact).
    /// </summary>
    public class BallToy : MonoBehaviour
    {
        public const int BallLayer = 9;               // capa propia: el cursor la distingue de las criaturas (capa 8)
        public const float Radius = 0.36f;
        /// <summary>Por debajo de esta velocidad la pelota solo "choca" con las criaturas; por encima, las derriba.</summary>
        public const float KnockSpeed = 4.5f;

        public enum Contact { None, Bump, Knock }

        public Rigidbody Body { get; private set; }
        public bool Held { get; private set; }
        public bool Hovered;
        public Vector2 Ground => new Vector2(Body.position.x, Body.position.z);

        static PhysicsMaterial ballPhysics;
        static Material paper;
        Transform visual;
        Mesh mesh;
        float hoverScale = 1f, strandedTimer;
        Vector3 heldVelocity;

        public static BallToy Create(Transform parent, Vector3 position)
        {
            var go = new GameObject("Pelota");
            go.transform.SetParent(parent, false);
            go.transform.position = position;
            go.layer = BallLayer;
            var ball = go.AddComponent<BallToy>();
            ball.Build();
            return ball;
        }

        void Build()
        {
            if (ballPhysics == null)
                ballPhysics = new PhysicsMaterial("PaperBall")
                {
                    bounciness = 0.4f, dynamicFriction = 0.45f, staticFriction = 0.5f,
                    frictionCombine = PhysicsMaterialCombine.Average, bounceCombine = PhysicsMaterialCombine.Average
                };
            if (paper == null)
                paper = CardboardTextures.LitMaterial(CardboardTextures.CreateTinted(new Color(0.97f, 0.95f, 0.9f), 128, 5), 0.02f);

            var vgo = new GameObject("Visual");
            vgo.layer = BallLayer;
            vgo.transform.SetParent(transform, false);
            visual = vgo.transform;
            mesh = BuildCrumpledMesh(Radius);
            vgo.AddComponent<MeshFilter>().sharedMesh = mesh;
            vgo.AddComponent<MeshRenderer>().sharedMaterial = paper;

            var col = gameObject.AddComponent<SphereCollider>();
            col.radius = Radius * 1.02f;
            col.sharedMaterial = ballPhysics;

            Body = gameObject.AddComponent<Rigidbody>();
            Body.mass = 0.12f;
            Body.useGravity = false;                    // gravedad propia (como las criaturas): no se toca Physics.gravity
            Body.linearDamping = 0.35f;
            Body.angularDamping = 1.6f;                 // el papel arrugado frena rápido al rodar
            Body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            Body.interpolation = RigidbodyInterpolation.Interpolate;
            Body.maxLinearVelocity = 24f;
        }

        void OnDestroy()
        {
            if (mesh != null) { if (Application.isPlaying) Destroy(mesh); else DestroyImmediate(mesh); }
        }

        /// <summary>Gravedad a la escala del juego, solo para este cuerpo.</summary>
        public void ApplyGravity()
        {
            if (Body != null && !Body.isKinematic) Body.AddForce(Vector3.down * PhysicsWorld.Gravity, ForceMode.Acceleration);
        }

        void FixedUpdate() { ApplyGravity(); }

        void Update()
        {
            hoverScale = Mathf.Lerp(hoverScale, Hovered && !Held ? 1.1f : 1f, 1f - Mathf.Exp(-14f * Time.deltaTime));
            visual.localScale = Vector3.one * hoverScale;
        }

        // ------------------------------------------------------------------ Agarrar y tirar

        public void Grab()
        {
            Held = true;
            Hovered = false;
            heldVelocity = Vector3.zero;
            Body.linearVelocity = Vector3.zero;
            Body.angularVelocity = Vector3.zero;
            Body.isKinematic = true;
        }

        /// <summary>Sigue al cursor con suavidad y mide a qué velocidad se mueve (así se tira).</summary>
        public void HoldAt(Vector3 target, float dt)
        {
            Vector3 cur = Body.position;
            Vector3 next = dt > 0f ? Vector3.Lerp(cur, target, 1f - Mathf.Exp(-20f * dt)) : target;
            if (dt > 0f) heldVelocity = Vector3.Lerp(heldVelocity, (next - cur) / dt, 1f - Mathf.Exp(-12f * dt));
            Body.position = next;
            transform.position = next;
        }

        /// <summary>La suelta con la velocidad que traía la mano.</summary>
        public void Release()
        {
            Held = false;
            Body.isKinematic = false;
            Body.linearVelocity = Vector3.ClampMagnitude(heldVelocity * 1.15f, 22f);
            Body.angularVelocity = new Vector3(Random.Range(-4f, 4f), Random.Range(-4f, 4f), Random.Range(-4f, 4f));
        }

        // ------------------------------------------------------------------ Patadas y golpes

        /// <summary>Velocidad de patada para que la pelota llegue a "distance" unidades rodando (según el roce de arriba).</summary>
        public static float KickSpeedFor(float distance) => 0.4f + distance * 0.85f;

        /// <summary>Patada para tirársela a otra criatura que está a "distance": sale fuerte para llegar aún con ganas de derribarla.</summary>
        public static float AimedSpeedFor(float distance) => Mathf.Min(4.8f + distance, 12f);

        /// <summary>Una patada: sale hacia "dir" (plano de la mesa) con un saltito.</summary>
        public void Kick(Vector2 dir, float speed)
        {
            if (Body.isKinematic) return;
            dir = dir.sqrMagnitude > 1e-6f ? dir.normalized : Vector2.right;
            Body.linearVelocity = new Vector3(dir.x * speed, 4.5f, dir.y * speed);
            Body.angularVelocity = new Vector3(dir.y, 0f, -dir.x) * (speed * 1.2f);      // rueda hacia donde va
        }

        /// <summary>
        /// Choque con una criatura de pie. Despacio, rebota; rápido (≥ KnockSpeed), la derriba (CreatureActor.Knock)
        /// y pierde parte de su energía. Llamar después de Physics.SyncTransforms().
        /// </summary>
        public static Contact ResolveContact(BallToy ball, CreatureActor a, Rect room)
        {
            if (ball == null || a == null || ball.Held || !a.IsStanding || a.HitImmunity > 0f) return Contact.None;
            var box = a.GetComponent<BoxCollider>();
            if (box == null || !box.enabled) return Contact.None;

            Vector3 p = ball.Body.position;
            Vector3 closest = box.ClosestPoint(p);
            Vector3 delta = p - closest;
            float dist = delta.magnitude;
            if (dist >= Radius) return Contact.None;

            Vector3 n;
            if (dist > 1e-4f) n = delta / dist;
            else
            {
                n = p - box.bounds.center;                      // el centro de la pelota quedó dentro: se la empuja hacia afuera
                n.y = 0f;
                n = n.sqrMagnitude > 1e-6f ? n.normalized : Vector3.right;
            }

            Vector3 v = ball.Body.linearVelocity;
            float vn = Vector3.Dot(v, n);
            if (vn >= 0f) return Contact.None;                  // ya se está alejando

            float speed = v.magnitude;
            ball.Body.position = closest + n * (Radius + 0.01f);
            if (speed >= KnockSpeed && !a.Attentive)               // con la ficha abierta la pelota solo rebota
            {
                a.Knock(v, room);
                a.HitImmunity = 0.5f;
                ball.Body.linearVelocity = (v - 1.3f * vn * n) * 0.6f;
                return Contact.Knock;
            }
            ball.Body.linearVelocity = v - 1.4f * vn * n;
            return Contact.Bump;
        }

        /// <summary>
        /// ¿Quedó tirada en el suelo (o se cayó del mundo)? Cuenta el tiempo quieta abajo de la mesa; true cuando ya
        /// conviene devolverla a la mesa.
        /// </summary>
        public bool Stranded(float dt, float surfaceY)
        {
            Vector3 p = Body.position;
            if (p.y < -4f) return true;
            bool belowTable = p.y < surfaceY - 0.8f && Body.linearVelocity.sqrMagnitude < 0.2f;
            strandedTimer = belowTable ? strandedTimer + dt : 0f;
            return strandedTimer > 1.5f;
        }

        /// <summary>La pone en un punto (sin velocidad), por ejemplo al reaparecer en la mesa.</summary>
        public void PlaceAt(Vector3 position)
        {
            Held = false;
            Body.isKinematic = false;
            Body.position = position;
            transform.position = position;
            Body.linearVelocity = Vector3.zero;
            Body.angularVelocity = Vector3.zero;
            strandedTimer = 0f;
        }

        // ------------------------------------------------------------------ Malla

        /// <summary>Esfera de caras planas con las "arrugas" del papel: icosfera de 320 triángulos, abollada con senos.</summary>
        public static Mesh BuildCrumpledMesh(float radius)
        {
            float t = (1f + Mathf.Sqrt(5f)) * 0.5f;
            var verts = new List<Vector3>
            {
                new Vector3(-1, t, 0), new Vector3(1, t, 0), new Vector3(-1, -t, 0), new Vector3(1, -t, 0),
                new Vector3(0, -1, t), new Vector3(0, 1, t), new Vector3(0, -1, -t), new Vector3(0, 1, -t),
                new Vector3(t, 0, -1), new Vector3(t, 0, 1), new Vector3(-t, 0, -1), new Vector3(-t, 0, 1)
            };
            for (int i = 0; i < verts.Count; i++) verts[i] = verts[i].normalized;
            var tris = new List<int[]>
            {
                new[] {0, 11, 5}, new[] {0, 5, 1}, new[] {0, 1, 7}, new[] {0, 7, 10}, new[] {0, 10, 11},
                new[] {1, 5, 9}, new[] {5, 11, 4}, new[] {11, 10, 2}, new[] {10, 7, 6}, new[] {7, 1, 8},
                new[] {3, 9, 4}, new[] {3, 4, 2}, new[] {3, 2, 6}, new[] {3, 6, 8}, new[] {3, 8, 9},
                new[] {4, 9, 5}, new[] {2, 4, 11}, new[] {6, 2, 10}, new[] {8, 6, 7}, new[] {9, 8, 1}
            };
            for (int level = 0; level < 2; level++)
            {
                var cache = new Dictionary<long, int>();
                int Mid(int a, int b)
                {
                    long key = a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
                    if (cache.TryGetValue(key, out int m)) return m;
                    verts.Add(((verts[a] + verts[b]) * 0.5f).normalized);
                    return cache[key] = verts.Count - 1;
                }
                var next = new List<int[]>(tris.Count * 4);
                foreach (var f in tris)
                {
                    int ab = Mid(f[0], f[1]), bc = Mid(f[1], f[2]), ca = Mid(f[2], f[0]);
                    next.Add(new[] { f[0], ab, ca }); next.Add(new[] { f[1], bc, ab });
                    next.Add(new[] { f[2], ca, bc }); next.Add(new[] { ab, bc, ca });
                }
                tris = next;
            }

            var pos = new List<Vector3>(tris.Count * 3);
            var uv = new List<Vector2>(tris.Count * 3);
            var idx = new List<int>(tris.Count * 3);
            foreach (var f in tris)
            {
                Vector3 a = Crumple(verts[f[0]]) * radius, b = Crumple(verts[f[1]]) * radius, c = Crumple(verts[f[2]]) * radius;
                Vector3 centroid = (a + b + c) / 3f;
                if (Vector3.Dot(Vector3.Cross(b - a, c - a), centroid) < 0f) { var tmp = b; b = c; c = tmp; }   // cara hacia afuera
                int start = pos.Count;
                pos.Add(a); pos.Add(b); pos.Add(c);
                foreach (var q in new[] { a, b, c }) uv.Add(new Vector2(q.x / radius * 0.5f + 0.5f, q.y / radius * 0.5f + 0.5f));
                idx.Add(start); idx.Add(start + 1); idx.Add(start + 2);
            }
            var m2 = new Mesh { name = "PaperBall" };
            m2.SetVertices(pos);
            m2.SetUVs(0, uv);
            m2.SetTriangles(idx, 0);
            m2.RecalculateNormals();                    // vértices sin compartir: sombreado plano, como un papel arrugado
            m2.RecalculateBounds();
            return m2;
        }

        static Vector3 Crumple(Vector3 d)
        {
            float k = 1f + 0.085f * Mathf.Sin(d.x * 6.1f + d.y * 2.3f) * Mathf.Cos(d.z * 5.3f + d.x * 1.7f)
                         + 0.05f * Mathf.Sin(d.y * 10.7f + d.z * 4.1f + 1.3f);
            return d * k;
        }
    }
}
