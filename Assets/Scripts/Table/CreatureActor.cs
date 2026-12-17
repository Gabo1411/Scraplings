using System.Collections.Generic;
using CardboardPets.Core;
using UnityEngine;

namespace CardboardPets.Table
{
    /// <summary>Lo que una criatura necesita saber de la mesa donde vive.</summary>
    public interface ITableContext
    {
        float SurfaceY { get; }
        Rect MatRect { get; }                      // x = X del mundo, y = Z del mundo
        Rect TableRect { get; }                    // el tablero completo (el tapete más el borde de madera)
        float CameraYaw { get; }                   // grados
        Vector2 PickWanderTarget(CreatureActor who);
    }

    /// <summary>
    /// Una criatura de cartón viva sobre la mesa: deambula a saltitos con tambaleo, puede ser
    /// levantada y soltada. La animación es procedural, así que funciona con cualquier silueta.
    /// Se actualiza llamando a Tick(dt) (así se puede simular sin escena).
    /// </summary>
    public class CreatureActor : MonoBehaviour
    {
        public enum Mode { Spawning, Idle, Hopping, Held, Falling, Trashed, FloorFall, FloorLying, Lying, StandUp, Charging }

        public const float Gravity = 22f;

        public CreatureData Data { get; private set; }
        public Mode CurrentMode { get; private set; }
        public Vector2 Ground;                     // posición en la mesa (X, Z)
        public float Lift;                         // altura sobre la superficie
        public float WorldWidth { get; private set; }
        public float WorldHeight { get; private set; }
        public bool Hovered;
        /// <summary>true cuando terminó de caer al tacho: la mesa debe quitarla.</summary>
        public bool IsGone { get; private set; }
        public bool FaceCamera = true;

        ITableContext ctx;
        Transform visual;
        Mesh mesh;
        Material frontMat;
        float worldScale;

        float time, idleTimer, spawnT, popScale = 1f;

        // tirada al cesto (de la interfaz): la criatura vuela hacia un punto que sigue a la pantalla
        public const float TrashDuration = 0.95f;
        System.Func<Vector3> trashTarget;
        Vector2 trashFrom;
        float trashT, trashLiftFrom;

        // caída al suelo con físicas reales: la lámina es un cuerpo rígido (como una pieza de cartón de verdad)
        public const int CreatureLayer = 8;                          // capa de las criaturas (selección con el cursor)
        public const float CardboardBounciness = 0.12f;              // cartón sobre madera: rebota muy poco
        const float FloorRespawnDelay = 1.0f;                        // cuánto queda en el suelo antes de reaparecer en la mesa
        const float LyingPause = 0.45f;                              // pausa tendida en la mesa antes de pararse
        const float StandUpDuration = 0.3f;                          // pararse: simple, sin gestos
        static PhysicsMaterial cardboardPhysics;
        Rigidbody rb;
        GameObject hullGo;
        MeshCollider hullCol;
        Mesh hullMesh;
        // Los accesorios también chocan al caer: un casco convexo por cada uno (hijos de hullGo, mismo giro y escala que se ven).
        readonly List<(Mesh mesh, Matrix4x4 local)> accessoryHulls = new List<(Mesh, Matrix4x4)>();
        Quaternion poseRot = Quaternion.identity;                    // cómo quedó tendida
        float restOffsetY, lieTimer, standT, physTimer, restTimer;

        // anillo naranja bajo la criatura al pasar el cursor ("se puede agarrar")
        static Texture2D ringTex;
        GameObject ring;
        Material ringMat;
        float ringAlpha, ringRadius;

        /// <summary>0..1: visibilidad del nombre sobre la criatura (aparece suavemente al pasar el cursor).</summary>
        public float NameAlpha { get; private set; }
        /// <summary>Punto del mundo sobre la cabeza, donde se ancla la etiqueta del nombre.</summary>
        public Vector3 NameAnchor => transform.position + Vector3.up * (WorldHeight * Mathf.Max(0.6f, squash) * hoverScale * popScale + 0.35f);
        public static readonly Color HoverColor = new Color(1f, 0.55f, 0.08f);

        // salto
        Vector2 hopFrom, hopTo, hopTarget, hopDir;
        float hopP, hopDuration, hopLength, hopHeight, tilt, rollSign = 1f;
        bool singleHop;

        // dinámica
        // punto más alto de la silueta: de ahí se "cuelga" la criatura al agarrarla
        Vector2 topLocal;
        float heldBlend;
        float squash = 1f, landSquash, roll, yawTurn, hoverScale = 1f, vy;
        Vector2 gVel, heldTarget;
        float lVel, heldLift, rollVel, yawVel;

        // ------------------------------------------------------------------ Creación

        public void Init(CreatureData data, ITableContext context, Material edge, Material plain, float scale)
        {
            Data = data;
            ctx = context;
            worldScale = scale;

            var poly = new List<Vector2>(data.Polygon);
            mesh = CardboardMeshBuilder.Build(poly, data.Thickness, 0.45f);

            var vgo = new GameObject("Visual");
            vgo.transform.SetParent(transform, false);
            visual = vgo.transform;
            vgo.AddComponent<MeshFilter>().sharedMesh = mesh;
            frontMat = data.Face != null ? CardboardTextures.PaintedMaterial(data.Face) : plain;
            vgo.AddComponent<MeshRenderer>().sharedMaterials = new[] { frontMat, edge, plain };

            Rect b = PolygonUtils.Bounds(poly);
            WorldWidth = b.width * scale;
            WorldHeight = b.height * scale;

            gameObject.layer = CreatureLayer;
            var box = gameObject.AddComponent<BoxCollider>();
            box.isTrigger = true;                      // solo para seleccionar con el cursor; no choca con nada
            box.size = new Vector3(WorldWidth, WorldHeight, 0.5f);
            box.center = new Vector3(b.center.x * scale, (b.yMin + b.height * 0.5f) * scale, 0f);

            // Punto más alto de la silueta (promedio en X de los vértices de la cima).
            float maxY = float.MinValue;
            foreach (var pt in poly) maxY = Mathf.Max(maxY, pt.y);
            float sumX = 0f; int cnt = 0;
            foreach (var pt in poly) if (pt.y >= maxY - 0.05f * b.height) { sumX += pt.x; cnt++; }
            topLocal = new Vector2(cnt > 0 ? sumX / cnt : 0f, maxY);

            // Accesorios pegados (hijos de lo visible, así se aplastan y se mueven con la criatura).
            foreach (var pa in data.Accessories) AccessoryView.Create(pa, visual, false);

            BuildRing();

            // "Personalidad" mínima derivada de la forma y un poco de azar.
            float m = Mathf.Max(WorldWidth, WorldHeight);
            float speed = Random.Range(0.85f, 1.15f);
            hopDuration = 0.5f / speed;
            hopLength = 0.5f * m;
            hopHeight = 0.22f * m;
            float aspect = WorldWidth / Mathf.Max(WorldHeight, 0.01f);
            tilt = Mathf.Lerp(16f, 7f, Mathf.InverseLerp(0.5f, 1.5f, aspect));
            rollSign = Random.value < 0.5f ? -1f : 1f;
        }

        void BuildRing()
        {
            if (ringTex == null) ringTex = Scenery.CreateRing(128, 0.80f, 0.97f);
            ring = GameObject.CreatePrimitive(PrimitiveType.Quad);
            ring.name = "HoverRing";
            Scenery.Kill(ring.GetComponent<Collider>());
            ring.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            var rend = ring.GetComponent<Renderer>();
            ringMat = new Material(Shader.Find("Sprites/Default")) { mainTexture = ringTex, color = new Color(HoverColor.r, HoverColor.g, HoverColor.b, 0f) };
            rend.sharedMaterial = ringMat;
            rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            rend.receiveShadows = false;
            ringRadius = Mathf.Max(WorldWidth * 0.5f * 1.1f, 0.45f) + 0.12f;
            ring.SetActive(false);
        }

        void UpdateRing(float dt)
        {
            float nameTarget = (Hovered || CurrentMode == Mode.Held) && CurrentMode != Mode.Spawning ? 1f : 0f;
            NameAlpha = dt > 0f ? Mathf.MoveTowards(NameAlpha, nameTarget, dt * 4.5f) : nameTarget;

            float target = (Hovered && CurrentMode != Mode.Held && CurrentMode != Mode.Spawning) ? 1f : 0f;
            ringAlpha = dt > 0f ? Mathf.MoveTowards(ringAlpha, target, dt * 7f) : target;
            bool show = ringAlpha > 0.01f;
            if (ring.activeSelf != show) ring.SetActive(show);
            if (!show) return;

            float pulse = 1f + 0.05f * Mathf.Sin(time * 5f);
            float r = ringRadius * pulse * Mathf.Lerp(0.85f, 1f, ringAlpha);
            ring.transform.position = new Vector3(Ground.x, ctx.SurfaceY + 0.035f, Ground.y);
            ring.transform.localScale = new Vector3(r * 2f, r * 2f, 1f);
            ringMat.color = new Color(HoverColor.r, HoverColor.g, HoverColor.b, ringAlpha);
        }

        void OnDestroy()
        {
            if (ring != null) Scenery.Kill(ring);
            if (ringMat != null) Scenery.Kill(ringMat);
            if (mesh != null) { if (Application.isPlaying) Destroy(mesh); else DestroyImmediate(mesh); }
            if (frontMat != null && Data != null && Data.Face != null)
            {
                if (Application.isPlaying) Destroy(frontMat); else DestroyImmediate(frontMat);
            }
        }

        public float HalfWidth => WorldWidth * 0.5f;

        /// <summary>Coloca la criatura en la mesa; con pop aparece creciendo (como tras el humo).</summary>
        public void SpawnAt(Vector2 ground, bool pop)
        {
            Ground = ground;
            Lift = 0f;
            vy = 0f;
            landSquash = 0f;
            if (pop)
            {
                CurrentMode = Mode.Spawning;
                spawnT = 0f;
                popScale = 0f;
            }
            else
            {
                CurrentMode = Mode.Idle;
                idleTimer = Random.Range(0.3f, 2f);
                popScale = 1f;
            }
            ApplyPose(0f);
        }

        // ------------------------------------------------------------------ Interacción

        public void Grab(float lift)
        {
            CurrentMode = Mode.Held;
            visitExcite = 0; ChargeTarget = null; ChargeImpact = false;
            heldLift = lift;
            heldTarget = Ground;
            gVel = Vector2.zero;
            lVel = 0f;
            popScale = 1f;
        }

        public void SetHeldTarget(Vector2 ground) { heldTarget = ground; }

        /// <summary>0..1 mientras la criatura se está tirando al cesto; -1 si no.</summary>
        public float TrashProgress => CurrentMode == Mode.Trashed ? Mathf.Clamp01(trashT) : -1f;

        /// <summary>
        /// La criatura se tira al cesto: vuela hasta el punto que devuelve "target" (se evalúa cada cuadro, así
        /// sigue a la pantalla aunque la cámara se mueva), cae dentro encogiéndose y desaparece.
        /// Dura exactamente TrashDuration (la tapa del cesto usa el mismo tiempo).
        /// </summary>
        public void Trash(System.Func<Vector3> target)
        {
            CurrentMode = Mode.Trashed;
            Hovered = false;
            trashT = 0f;
            trashFrom = Ground;
            trashLiftFrom = Lift;
            trashTarget = target;
            var col = GetComponent<BoxCollider>();
            if (col != null) col.enabled = false;                 // ya no se puede agarrar
        }

        void TickTrashed(float dt)
        {
            trashT += dt / TrashDuration;
            Vector3 T = trashTarget != null ? trashTarget() : transform.position;
            Vector2 txz = new Vector2(T.x, T.z);
            float tl = T.y - ctx.SurfaceY;
            const float split = 0.45f;
            if (trashT < split)
            {
                float u = Mathf.SmoothStep(0f, 1f, trashT / split);
                Ground = Vector2.Lerp(trashFrom, txz, u);
                Lift = Mathf.Lerp(trashLiftFrom, tl, u) + Mathf.Sin(u * Mathf.PI) * 0.5f;
                roll = Mathf.Sin(u * Mathf.PI * 2f) * 14f;
                squash = 1f;
            }
            else
            {
                float v = Mathf.Clamp01((trashT - split) / (1f - split));
                Ground = txz;
                Lift = tl - 0.3f * v;                                  // se hunde en la boca del cesto
                roll = Mathf.Sin(v * 14f) * 18f * (1f - v);
                popScale = 1f - Mathf.SmoothStep(0f, 1f, v);
                squash = 1f;
            }
            if (trashT >= 1f) { IsGone = true; popScale = 0f; }
        }

        // ---- caída al suelo (físicas), reaparición en la mesa y pararse

        /// <summary>Se puede agarrar solo si está de pie sobre la mesa (o cayendo sobre ella).</summary>
        public bool CanBeGrabbed => CurrentMode == Mode.Idle || CurrentMode == Mode.Hopping || CurrentMode == Mode.Falling;

        /// <summary>Está fuera de la mesa o tendida: al guardar se toma el centro de la mesa como posición.</summary>
        public bool IsDownOrAway => CurrentMode == Mode.FloorFall || CurrentMode == Mode.FloorLying ||
                                    CurrentMode == Mode.Lying || CurrentMode == Mode.StandUp;

        public bool ReadyToRespawn => CurrentMode == Mode.FloorLying && lieTimer >= FloorRespawnDelay;

        /// <summary>Punto más bajo de la criatura (mundo) mientras es un cuerpo físico; útil para pruebas.</summary>
        public float LowestPointY
        {
            get
            {
                if (hullMesh == null || hullGo == null) return transform.position.y;
                // Se miden los vértices reales del casco (Collider.bounds usa una caja orientada: sobreestima al girar)
                // y con la pose física (la del transform puede ir interpolada).
                Matrix4x4 m = rb != null
                    ? Matrix4x4.TRS(rb.position, rb.rotation, Vector3.one) * Matrix4x4.Scale(Vector3.one * worldScale)
                    : hullGo.transform.localToWorldMatrix;
                float min = float.MaxValue;
                foreach (var v in hullMesh.vertices) min = Mathf.Min(min, m.MultiplyPoint3x4(v).y);
                foreach (var (mesh, local) in accessoryHulls)
                {
                    Matrix4x4 am = m * local;
                    foreach (var v in mesh.vertices) min = Mathf.Min(min, am.MultiplyPoint3x4(v).y);
                }
                return min;
            }
        }
        public Vector3 PhysicsVelocity => rb != null ? rb.linearVelocity : Vector3.zero;

        /// <summary>
        /// Soltada fuera de la mesa: pasa a ser un cuerpo rígido de cartón (masa, rebote y roce reales). Cae,
        /// rebota apenas, se vuelca para donde le toque y queda tendida. "room" limita dónde puede caer.
        /// </summary>
        public void FallToFloor(Rect room)
        {
            // Conserva lo que traía el cursor al soltarla y un pequeñísimo giro al azar (nada cae perfectamente recto).
            Vector3 v = Vector3.ClampMagnitude(new Vector3(gVel.x, 0f, gVel.y), 18f);
            Vector3 w = new Vector3(Random.Range(-1.2f, 1.2f), Random.Range(-0.5f, 0.5f), Random.Range(-0.6f, 0.6f));
            BecomeBody(room, v, w, 0f);
        }

        /// <summary>
        /// Un golpe (la pelota): sale despedida en la dirección del golpe y se vuelca como cuando se la tira de la mesa.
        /// Si queda sobre la mesa se para donde cayó; si sale volando, cae al suelo y reaparece.
        /// </summary>
        public void Knock(Vector3 hitVelocity, Rect room)
        {
            Vector3 flat = new Vector3(hitVelocity.x, 0f, hitVelocity.z);
            float speed = flat.magnitude;
            Vector3 dir = speed > 1e-3f ? flat / speed : Vector3.forward;
            Vector3 v = Vector3.ClampMagnitude(flat * 0.7f, 14f) + Vector3.up * Mathf.Clamp(2.5f + speed * 0.25f, 3f, 6f);
            // El pie se queda y la cabeza sigue al golpe: gira alrededor del eje horizontal perpendicular a la dirección.
            Vector3 w = Vector3.Cross(Vector3.up, dir) * Mathf.Clamp(speed * 0.7f, 3.5f, 9f)
                      + new Vector3(Random.Range(-0.6f, 0.6f), Random.Range(-1.2f, 1.2f), Random.Range(-0.6f, 0.6f));
            BecomeBody(room, v, w, 0.1f);
        }

        void BecomeBody(Rect room, Vector3 startVelocity, Vector3 startAngular, float liftBoost)
        {
            CurrentMode = Mode.FloorFall;
            visitExcite = 0; ChargeTarget = null; ChargeImpact = false;
            Hovered = false;
            Lift += liftBoost;                              // un respiro sobre el tapete: no nace tocando la mesa
            OnTable = false;
            Ground = new Vector2(Mathf.Clamp(Ground.x, room.xMin, room.xMax), Mathf.Clamp(Ground.y, room.yMin, room.yMax));

            // La selección con el cursor ya no aplica y no debe chocar con nada.
            var pick = GetComponent<BoxCollider>();
            if (pick != null) pick.enabled = false;

            // Forma de colisión: casco convexo de la silueta, con su grosor (la lámina fina de verdad).
            if (cardboardPhysics == null)
                cardboardPhysics = new PhysicsMaterial("Cardboard")
                {
                    bounciness = CardboardBounciness, dynamicFriction = 0.5f, staticFriction = 0.6f,
                    frictionCombine = PhysicsMaterialCombine.Average, bounceCombine = PhysicsMaterialCombine.Average
                };
            var hull = PolygonUtils.ConvexHull(new List<Vector2>(Data.Polygon), 20);
            hullMesh = CardboardMeshBuilder.Build(hull, Mathf.Max(Data.Thickness, 0.08f), 1f);
            hullGo = new GameObject("PhysicsHull");
            hullGo.layer = CreatureLayer;
            hullGo.transform.SetParent(transform, false);
            hullGo.transform.localScale = Vector3.one * worldScale;
            hullCol = hullGo.AddComponent<MeshCollider>();
            hullCol.convex = true;
            hullCol.sharedMesh = hullMesh;
            hullCol.sharedMaterial = cardboardPhysics;

            // Accesorios: cada uno con su casco, para que choquen igual que el cuerpo (si no, lo atraviesan al caer de espaldas).
            accessoryHulls.Clear();
            for (int i = 0; i < Data.Accessories.Count; i++)
            {
                var pa = Data.Accessories[i];
                if (pa.Data == null || pa.Data.Polygon == null || pa.Data.Polygon.Length < 3) continue;
                var ahull = PolygonUtils.ConvexHull(new List<Vector2>(pa.Data.Polygon), 20);
                if (ahull.Count < 3) continue;
                var amesh = CardboardMeshBuilder.Build(ahull, Mathf.Max(pa.Data.Thickness, 0.04f), 1f);
                var ago = new GameObject("AccessoryHull" + i);
                ago.layer = CreatureLayer;
                ago.transform.SetParent(hullGo.transform, false);
                ago.transform.localPosition = pa.Position;
                ago.transform.localRotation = pa.Rotation;
                ago.transform.localScale = pa.Scale;
                var acol = ago.AddComponent<MeshCollider>();
                acol.convex = true;
                acol.sharedMesh = amesh;
                acol.sharedMaterial = cardboardPhysics;
                accessoryHulls.Add((amesh, Matrix4x4.TRS(pa.Position, pa.Rotation, pa.Scale)));
            }

            // Se ve tal cual es: sin aplastado ni balanceo.
            squash = 1f; landSquash = 0f; roll = 0f; popScale = 1f; hoverScale = 1f;
            visual.localScale = Vector3.one * worldScale;
            visual.localRotation = Quaternion.identity;
            visual.localPosition = Vector3.zero;

            float yaw = (FaceCamera ? ctx.CameraYaw : 0f) + yawTurn;
            transform.SetPositionAndRotation(new Vector3(Ground.x, ctx.SurfaceY + Lift, Ground.y), Quaternion.Euler(0f, yaw, 0f));

            rb = gameObject.AddComponent<Rigidbody>();
            rb.mass = 0.3f;
            rb.useGravity = false;                          // gravedad propia (ver ApplyGravity): no se toca la configuración global del proyecto
            rb.linearDamping = 0.25f;                       // algo de aire: una lámina no cae como un plomo
            rb.angularDamping = 0.35f;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;   // es muy fina: no debe atravesar el suelo
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            rb.maxLinearVelocity = 16f;                     // una lámina tan fina no debe cruzar el suelo en un solo paso
            rb.maxDepenetrationVelocity = 4f;
            rb.linearVelocity = startVelocity;
            rb.angularVelocity = startAngular;

            physTimer = 0f;
            restTimer = 0f;
            lieTimer = 0f;
        }

        /// <summary>
        /// Gravedad a la escala del juego (PhysicsWorld.Gravity), aplicada solo a este cuerpo. Se llama desde FixedUpdate.
        /// Así no se cambia Physics.gravity, que en el editor se guardaría en los ajustes del proyecto.
        /// </summary>
        public void ApplyGravity()
        {
            if (rb != null && !rb.isKinematic) rb.AddForce(Vector3.down * PhysicsWorld.Gravity, ForceMode.Acceleration);
        }

        void FixedUpdate() { ApplyGravity(); }

        void TickFloorFall(float dt)
        {
            physTimer += dt;
            // En reposo: casi sin velocidad un rato (o demasiado tiempo para esperar).
            bool slow = rb.linearVelocity.sqrMagnitude < 0.04f && rb.angularVelocity.sqrMagnitude < 0.09f;
            restTimer = slow ? restTimer + dt : 0f;
            if (restTimer > 0.5f || physTimer > 9f) SettleOnFloor();
        }

        /// <summary>Queda tendida donde terminó: se congela el cuerpo y se anota su pose.</summary>
        void SettleOnFloor()
        {
            transform.SetPositionAndRotation(rb.position, rb.rotation);       // sin interpolación: la pose física exacta
            float low = LowestPointY;
            rb.linearVelocity = Vector3.zero;
            rb.angularVelocity = Vector3.zero;
            rb.isKinematic = true;
            poseRot = transform.rotation;
            restOffsetY = transform.position.y - low;                         // del origen a su punto más bajo
            // ¿Quedó apoyada sobre la mesa (lanzada hacia adentro, o golpeada sin salir)? Entonces no es una caída.
            OnTable = low > ctx.SurfaceY - 0.3f && ctx.TableRect.Contains(new Vector2(transform.position.x, transform.position.z));
            CurrentMode = Mode.FloorLying;
            lieTimer = 0f;
        }

        void TickFloorLying(float dt) { lieTimer += dt; }

        /// <summary>Reaparece sobre la mesa tendida igual que cayó (misma pose), con un "pop".</summary>
        public void AppearOnTable(Vector2 ground)
        {
            DropBody();
            OnTable = false;
            Ground = ground;
            Lift = restOffsetY;                          // su punto más bajo apoya sobre el tapete
            landSquash = 0f;
            squash = 1f;
            CurrentMode = Mode.Lying;
            lieTimer = 0f;
            spawnT = 0f;
            popScale = 0f;
        }

        /// <summary>Quita el cuerpo físico (cascos y Rigidbody): vuelve a moverse por su cuenta.</summary>
        void DropBody()
        {
            if (hullGo != null) { Scenery.Kill(hullGo); hullGo = null; hullCol = null; }
            if (hullMesh != null) { Scenery.Kill(hullMesh); hullMesh = null; }
            foreach (var (mesh, _) in accessoryHulls) if (mesh != null) Scenery.Kill(mesh);
            accessoryHulls.Clear();
            if (rb != null) { Scenery.Kill(rb); rb = null; }
        }

        /// <summary>Quedó tendida sobre la mesa (no en el suelo).</summary>
        public bool OnTable { get; private set; }

        /// <summary>Quedó sobre la mesa y ya pasó un instante: puede pararse ahí mismo.</summary>
        public bool ReadyToStandInPlace => CurrentMode == Mode.FloorLying && OnTable && lieTimer >= 0.35f;

        /// <summary>Dónde está (X, Z) mientras es un cuerpo físico o está tendida.</summary>
        public Vector2 BodyGround => new Vector2(transform.position.x, transform.position.z);

        /// <summary>Se para en el mismo lugar donde quedó sobre la mesa, sin humo ni aparecer en otro sitio, y sigue como siempre.</summary>
        public void StandUpInPlace()
        {
            DropBody();
            Ground = BodyGround;
            Lift = restOffsetY;                          // su punto más bajo apoya sobre el tapete
            landSquash = 0f;
            squash = 1f;
            CurrentMode = Mode.Lying;
            lieTimer = 0.35f;                            // ya estaba tendida un rato: solo la pausa antes de pararse
            spawnT = 1f;
            popScale = 1f;
            OnTable = false;
        }

        void TickLying(float dt)
        {
            lieTimer += dt;
            spawnT += dt / 0.35f;
            popScale = HopAnimation.EaseOutBack(Mathf.Min(spawnT, 1f));
            Lift = restOffsetY;
            if (lieTimer >= 0.35f + LyingPause)
            {
                CurrentMode = Mode.StandUp;
                standT = 0f;
            }
        }

        /// <summary>Se para de forma simple (sin gestos): gira desde su pose tendida hasta quedar de pie mirando a la cámara.</summary>
        void TickStandUp(float dt)
        {
            standT += dt;
            float u = Mathf.Clamp01(standT / StandUpDuration);
            float e = u * u * (3f - 2f * u);
            Lift = Mathf.Lerp(restOffsetY, 0f, e);

            if (u >= 1f)
            {
                Lift = 0f;
                var pick = GetComponent<BoxCollider>();
                if (pick != null) pick.enabled = true;
                CurrentMode = Mode.Idle;
                idleTimer = Random.Range(0.6f, 1.4f);
            }
        }

        /// <summary>Altura (mundo) del punto más alto sobre la base de la criatura.</summary>
        public float TopHeight => topLocal.y * worldScale;

        /// <summary>
        /// Dónde debe quedar la criatura en la mesa para que su punto más alto esté bajo el cursor
        /// (planeHit = punto del rayo del cursor sobre el plano a la altura de ese punto).
        /// </summary>
        public Vector2 GroundForTop(Vector2 planeHit) => planeHit - CameraRight() * (topLocal.x * worldScale);

        /// <summary>Suelta la criatura: cae con gravedad y rebota un poco.</summary>
        public void Drop()
        {
            CurrentMode = Mode.Falling;
            vy = 0f;
        }

        // ---- comportamientos entre criaturas: embestir y visitar

        /// <summary>Segundos hasta que pueda iniciar otro comportamiento (así no es una pelea constante).</summary>
        public float BehaviorCooldown;
        /// <summary>A quién embiste (solo mientras dura la embestida).</summary>
        public CreatureActor ChargeTarget { get; private set; }
        /// <summary>true en el instante del choque de una embestida: la mesa lo atiende (derriba al otro) y lo apaga.</summary>
        public bool ChargeImpact;
        public const float WindUpTime = 0.45f, LeapTime = 0.38f, RecoverTime = 0.55f;
        const float MaxLeap = 6.5f;
        int chargePhase;                                   // 0 = se agacha, 1 = salta, 2 = se recupera
        float chargeT;
        Vector2 chargeFrom, chargeTo, chargeDir;

        // visita: se acerca a otra criatura, la mira y da saltitos a su lado
        int visitExcite;
        CreatureActor visitTarget;

        public bool CanStartBehavior => CurrentMode == Mode.Idle && BehaviorCooldown <= 0f && kickTimer < 0f;

        /// <summary>Se agacha, toma impulso y se lanza contra "target" (el choque lo resuelve la mesa con ChargeImpact).</summary>
        public void BeginCharge(CreatureActor target)
        {
            if (target == null || !target.IsStanding) return;
            ChargeTarget = target;
            Vector2 d = target.Ground - Ground;
            chargeDir = d.sqrMagnitude > 1e-4f ? d.normalized : Vector2.right;
            chargePhase = 0;
            chargeT = 0f;
            ChargeImpact = false;
            BehaviorCooldown = Random.Range(10f, 18f);
            CurrentMode = Mode.Charging;
        }

        void EndCharge()
        {
            ChargeTarget = null;
            ChargeImpact = false;
            CurrentMode = Mode.Idle;
            idleTimer = Random.Range(1.2f, 2.4f);
        }

        void TickCharging(float dt)
        {
            chargeT += dt;
            float dirCam = Vector2.Dot(chargeDir, CameraRight());
            yawTurn = Mathf.SmoothDamp(yawTurn, -dirCam * 38f, ref yawVel, 0.1f, Mathf.Infinity, dt);

            if (chargePhase == 0)
            {
                // Se agacha y se echa hacia atrás, temblando de ganas.
                float u = Mathf.Clamp01(chargeT / WindUpTime);
                float e = u * u * (3f - 2f * u);
                squash = Mathf.Lerp(1f, 0.66f, e) + 0.025f * Mathf.Sin(time * 50f);
                roll = Mathf.Lerp(0f, Mathf.Sign(dirCam == 0f ? 1f : dirCam) * 13f, e);
                Lift = 0f;
                if (chargeT >= WindUpTime)
                {
                    if (ChargeTarget == null || !ChargeTarget.IsStanding) { squash = 1f; roll = 0f; EndCharge(); return; }   // el otro ya no está: se le pasan las ganas
                    Vector2 d = ChargeTarget.Ground - Ground;
                    float dist = d.magnitude;
                    chargeDir = dist > 1e-3f ? d / dist : chargeDir;
                    float gap = 0.5f * (HalfWidth + ChargeTarget.HalfWidth);
                    chargeFrom = Ground;
                    chargeTo = Ground + chargeDir * Mathf.Min(Mathf.Max(0f, dist - gap), MaxLeap);
                    chargePhase = 1;
                    chargeT = 0f;
                }
            }
            else if (chargePhase == 1)
            {
                // El salto: rápido y bajo, estirado y inclinado hacia adelante.
                float p = Mathf.Clamp01(chargeT / LeapTime);
                float ease = 1f - (1f - p) * (1f - p);
                Ground = Vector2.Lerp(chargeFrom, chargeTo, ease);
                float m = Mathf.Max(WorldWidth, WorldHeight);
                Lift = 4f * p * (1f - p) * 0.3f * m;
                squash = Mathf.Lerp(0.66f, 1.14f, Mathf.Clamp01(p * 4f));
                roll = Mathf.Sign(dirCam == 0f ? 1f : dirCam) * -16f * Mathf.Sin(p * Mathf.PI);
                if (p >= 1f)
                {
                    Ground = chargeTo;
                    Lift = 0f;
                    ChargeImpact = true;
                    landSquash = 0.2f;
                    chargePhase = 2;
                    chargeT = 0f;
                }
            }
            else
            {
                // Tras el choque: se sacude un poco y vuelve a lo suyo.
                float u = Mathf.Clamp01(chargeT / RecoverTime);
                squash = 1f - 0.12f * Mathf.Sin(u * Mathf.PI * 3f) * (1f - u);
                roll = Mathf.Sign(dirCam == 0f ? 1f : dirCam) * 7f * Mathf.Sin(u * Mathf.PI * 4f) * (1f - u);
                Lift = 0f;
                landSquash = Mathf.MoveTowards(landSquash, 0f, dt * 1.5f);
                if (chargeT >= RecoverTime) { roll = 0f; EndCharge(); }
            }
        }

        /// <summary>Va hasta otra criatura, la mira y da un par de saltitos a su lado (un saludo).</summary>
        public void BeginVisit(CreatureActor other)
        {
            if (other == null || CurrentMode != Mode.Idle) return;
            Vector2 away = Ground - other.Ground;
            away = away.sqrMagnitude > 1e-4f ? away.normalized : Vector2.left;
            visitTarget = other;
            visitExcite = 2;
            BehaviorCooldown = Random.Range(8f, 14f);
            singleHop = false;
            hopTarget = other.Ground + away * ((HalfWidth + other.HalfWidth) * 0.95f + 0.15f);
            BeginNextHop();
        }

        /// <summary>Un saltito en el lugar mirando a quien visita (se repite visitExcite veces).</summary>
        void StartExciteHop()
        {
            visitExcite--;
            Vector2 look = visitTarget != null ? visitTarget.Ground - Ground : Vector2.right;
            singleHop = true;
            hopFrom = hopTo = hopTarget = Ground;
            hopDir = look.sqrMagnitude > 1e-4f ? look.normalized : Vector2.right;
            BeginHopState();
        }

        // ---- juguetes: patear la pelota

        /// <summary>Segundos hasta que pueda volver a patear (para que no sea una metralleta).</summary>
        public float KickCooldown;
        /// <summary>Tras patear (o ser golpeada) un instante en que la pelota no la golpea: no se pega a sí misma.</summary>
        public float HitImmunity;
        /// <summary>true en el instante del golpe de pie: la mesa aplica el impulso a la pelota y lo apaga.</summary>
        public bool KickReady;
        float kickTimer = -1f;

        public bool CanKick => (CurrentMode == Mode.Idle || CurrentMode == Mode.Hopping) && KickCooldown <= 0f && kickTimer < 0f;
        public bool IsStanding => CurrentMode == Mode.Idle || CurrentMode == Mode.Hopping || CurrentMode == Mode.Falling || CurrentMode == Mode.Charging;

        /// <summary>Se lanza a patear: un saltito hacia la pelota y, a mitad del salto, sale el golpe (KickReady).</summary>
        public void BeginKick(Vector2 ballGround)
        {
            Vector2 d = ballGround - Ground;
            hopDir = d.sqrMagnitude > 1e-4f ? d.normalized : Vector2.right;
            singleHop = true;
            hopFrom = Ground;
            hopTo = Ground + hopDir * 0.22f;
            hopTarget = hopTo;
            BeginHopState();
            kickTimer = 0.17f;
            KickCooldown = Random.Range(1.3f, 2.8f);
            HitImmunity = 0.6f;
        }

        // ------------------------------------------------------------------ Simulación

        public void Tick(float dt)
        {
            dt = Mathf.Clamp(dt, 0f, 0.05f);
            time += dt;
            KickCooldown = Mathf.Max(0f, KickCooldown - dt);
            BehaviorCooldown = Mathf.Max(0f, BehaviorCooldown - dt);
            HitImmunity = Mathf.Max(0f, HitImmunity - dt);
            if (kickTimer >= 0f)
            {
                kickTimer -= dt;
                if (kickTimer < 0f) KickReady = true;
            }

            switch (CurrentMode)
            {
                case Mode.Spawning: TickSpawning(dt); break;
                case Mode.Idle: TickIdle(dt); break;
                case Mode.Hopping: TickHopping(dt); break;
                case Mode.Held: TickHeld(dt); break;
                case Mode.Falling: TickFalling(dt); break;
                case Mode.Trashed: TickTrashed(dt); break;
                case Mode.FloorFall: TickFloorFall(dt); break;
                case Mode.FloorLying: TickFloorLying(dt); break;
                case Mode.Lying: TickLying(dt); break;
                case Mode.StandUp: TickStandUp(dt); break;
                case Mode.Charging: TickCharging(dt); break;
            }

            if (CurrentMode == Mode.Idle || CurrentMode == Mode.Hopping) ClampToMat(dt);
            ApplyPose(dt);
        }

        Vector2 CameraRight()
        {
            float r = ctx.CameraYaw * Mathf.Deg2Rad;
            return new Vector2(Mathf.Cos(r), -Mathf.Sin(r));
        }

        void TickSpawning(float dt)
        {
            spawnT += dt / 0.45f;
            popScale = HopAnimation.EaseOutBack(spawnT);
            squash = 1f;
            roll = Mathf.SmoothDamp(roll, 0f, ref rollVel, 0.1f, Mathf.Infinity, dt);
            if (spawnT >= 1f)
            {
                popScale = 1f;
                CurrentMode = Mode.Idle;
                idleTimer = Random.Range(0.8f, 2f);
            }
        }

        void TickIdle(float dt)
        {
            idleTimer -= dt;
            squash = 1f + 0.025f * Mathf.Sin(time * 2.4f);
            landSquash = Mathf.MoveTowards(landSquash, 0f, dt * 1.5f);
            Lift = 0f;
            roll = Mathf.SmoothDamp(roll, 2.5f * Mathf.Sin(time * 1.3f), ref rollVel, 0.15f, Mathf.Infinity, dt);
            yawTurn = Mathf.SmoothDamp(yawTurn, 0f, ref yawVel, 0.25f, Mathf.Infinity, dt);

            if (idleTimer <= 0f) StartWander();
        }

        void StartWander()
        {
            if (Random.value < 0.2f)
            {
                // salto en el lugar, como quien se emociona
                singleHop = true;
                hopTarget = Ground;
                hopFrom = hopTo = Ground;
                hopDir = Vector2.zero;
                BeginHopState();
                return;
            }
            singleHop = false;
            hopTarget = ctx.PickWanderTarget(this);
            BeginNextHop();
        }

        void BeginNextHop()
        {
            Vector2 d = hopTarget - Ground;
            float dist = d.magnitude;
            if (dist < 0.12f)
            {
                if (visitExcite > 0) { StartExciteHop(); return; }       // llegó a visitar: saltitos de alegría
                CurrentMode = Mode.Idle;
                idleTimer = Random.Range(1.2f, 3.2f);
                return;
            }
            hopDir = d / dist;
            hopFrom = Ground;
            hopTo = Ground + hopDir * Mathf.Min(dist, hopLength);
            BeginHopState();
        }

        void BeginHopState()
        {
            hopP = 0f;
            rollSign = -rollSign;
            CurrentMode = Mode.Hopping;
        }

        void TickHopping(float dt)
        {
            hopP += dt / hopDuration;
            float p = Mathf.Min(hopP, 1f);

            Ground = Vector2.Lerp(hopFrom, hopTo, HopAnimation.AirT(p));
            Lift = HopAnimation.Height(p, hopHeight);
            squash = HopAnimation.Squash(p);
            roll = rollSign * tilt * HopAnimation.RollShape(p);

            float dirCam = Vector2.Dot(hopDir, CameraRight());
            yawTurn = Mathf.SmoothDamp(yawTurn, -dirCam * 35f, ref yawVel, 0.18f, Mathf.Infinity, dt);

            if (hopP >= 1f)
            {
                Ground = hopTo;
                Lift = 0f;
                if (singleHop)
                {
                    if (visitExcite > 0) StartExciteHop();
                    else { CurrentMode = Mode.Idle; idleTimer = Random.Range(1.2f, 3.2f); visitTarget = null; }
                }
                else BeginNextHop();
            }
        }

        void TickHeld(float dt)
        {
            Ground = Vector2.SmoothDamp(Ground, heldTarget, ref gVel, 0.07f, Mathf.Infinity, dt);
            Lift = Mathf.SmoothDamp(Lift, heldLift, ref lVel, 0.14f, Mathf.Infinity, dt);

            float swing = Mathf.Clamp(-Vector2.Dot(gVel, CameraRight()) * 4f, -28f, 28f) + 2.5f * Mathf.Sin(time * 3.4f);
            roll = Mathf.SmoothDamp(roll, swing, ref rollVel, 0.1f, Mathf.Infinity, dt);
            squash = Mathf.Lerp(squash, 1.06f + 0.02f * Mathf.Sin(time * 10f), 10f * dt);
            landSquash = 0f;
            yawTurn = Mathf.SmoothDamp(yawTurn, 0f, ref yawVel, 0.2f, Mathf.Infinity, dt);
        }

        void TickFalling(float dt)
        {
            vy -= Gravity * dt;
            Lift += vy * dt;
            roll = Mathf.SmoothDamp(roll, 0f, ref rollVel, 0.12f, Mathf.Infinity, dt);
            squash = Mathf.Lerp(squash, 1.04f, 8f * dt);

            if (Lift <= 0f)
            {
                Lift = 0f;
                if (-vy > 2.5f)
                {
                    landSquash = Mathf.Clamp(-vy * 0.04f, 0.05f, 0.3f);
                    vy = -vy * 0.3f;
                }
                else
                {
                    vy = 0f;
                    CurrentMode = Mode.Idle;
                    idleTimer = Random.Range(0.6f, 1.6f);
                }
            }
        }

        /// <summary>Si quedó fuera del tapete (en el borde de madera) vuelve hacia adentro con suavidad, sin saltos.</summary>
        void ClampToMat(float dt)
        {
            Rect r = ctx.MatRect;
            float m = 0.15f;
            var inside = new Vector2(Mathf.Clamp(Ground.x, r.xMin + m, Mathf.Max(r.xMin + m, r.xMax - m)),
                                     Mathf.Clamp(Ground.y, r.yMin + m, Mathf.Max(r.yMin + m, r.yMax - m)));
            Ground = (Ground - inside).sqrMagnitude < 0.0004f || dt <= 0f ? inside : Vector2.MoveTowards(Ground, inside, 4f * dt);
        }

        void ApplyPose(float dt)
        {
            float target = (Hovered && CurrentMode != Mode.Held) ? 1.06f : 1f;
            hoverScale = dt > 0f ? Mathf.Lerp(hoverScale, target, 12f * dt) : target;

            // Mientras es un cuerpo físico el motor de física mueve el transform: aquí no se toca.
            if (CurrentMode == Mode.FloorFall || CurrentMode == Mode.FloorLying)
            {
                UpdateRing(dt);
                return;
            }

            float s = worldScale * hoverScale * popScale;
            float sy = Mathf.Max(0.3f, squash * (1f - landSquash));
            float sx = 1f / Mathf.Sqrt(sy);
            visual.localScale = new Vector3(sx * s, sy * s, s);
            // Agarrada, la criatura cuelga de su punto más alto: el balanceo gira alrededor de ese punto.
            float hb = CurrentMode == Mode.Held ? 1f : 0f;
            heldBlend = dt > 0f ? Mathf.MoveTowards(heldBlend, hb, dt * 7f) : hb;
            Quaternion rot = Quaternion.Euler(0f, 0f, roll);
            Vector3 pivot = new Vector3(topLocal.x * sx * s, topLocal.y * sy * s, 0f) * heldBlend;
            visual.localRotation = rot;
            visual.localPosition = pivot - rot * pivot;

            transform.position = new Vector3(Ground.x, ctx.SurfaceY + Lift, Ground.y);
            float camYaw = (FaceCamera ? ctx.CameraYaw : 0f) + yawTurn;
            Quaternion upright = Quaternion.Euler(0f, camYaw, 0f);
            if (CurrentMode == Mode.Lying) transform.rotation = poseRot;
            else if (CurrentMode == Mode.StandUp)
            {
                float u = Mathf.Clamp01(standT / StandUpDuration);
                transform.rotation = Quaternion.Slerp(poseRot, upright, u * u * (3f - 2f * u));
            }
            else transform.rotation = upright;

            UpdateRing(dt);
        }
    }
}
