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
        /// <summary>¿Puede saltar de un punto a otro sin llevarse por delante una decoración?</summary>
        bool CanLeap(Vector2 from, Vector2 to, CreatureActor who);
    }

    /// <summary>
    /// Una criatura de cartón viva sobre la mesa: deambula a saltitos con tambaleo, puede ser
    /// levantada y soltada. La animación es procedural, así que funciona con cualquier silueta.
    /// Se actualiza llamando a Tick(dt) (así se puede simular sin escena).
    /// </summary>
    public class CreatureActor : MonoBehaviour
    {
        public enum Mode { Spawning, Idle, Hopping, Held, Falling, Trashed, FloorFall, FloorLying, Lying, StandUp, Charging, Drowsy }

        public const float Gravity = 22f;

        public CreatureData Data { get; private set; }
        /// <summary>Cómo se mueve y qué le gusta hacer, según su personalidad.</summary>
        public Temperament Character { get; private set; }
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

        /// <summary>Donde se cuelga la ficha: sobre su lugar en la mesa, sin seguir saltos ni respiración (los botones no se mueven).</summary>
        public Vector3 CardAnchor => new Vector3(Ground.x, ctx.SurfaceY + WorldHeight + 0.35f, Ground.y);

        bool attentive;
        /// <summary>Tiene su ficha abierta: se queda quieta mirando a quien juega (y nadie la empuja ni la derriba).</summary>
        public bool Attentive
        {
            get => attentive;
            set
            {
                if (attentive && !value) idleTimer = Random.Range(0.5f, 1.2f);      // al cerrar la ficha vuelve a deambular
                attentive = value;
            }
        }
        /// <summary>Cuánto girarse, respecto del frente de la cámara, para mirar hacia ella mientras está atenta.</summary>
        public float AttentionYaw;
        public static readonly Color HoverColor = new Color(1f, 0.55f, 0.08f);

        // salto
        Vector2 hopFrom, hopTo, hopTarget, hopDir;
        float hopP, hopDuration, hopLength, hopHeight, tilt, rollSign = 1f;
        bool singleHop;

        // dinámica
        // punto más alto de la silueta: mientras se la sostiene, se balancea alrededor de él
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
            mesh = CardboardMeshBuilder.Build(poly, data.Thickness);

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
            BuildZzz();
            BuildExclaim();

            // Cómo salta lo marca su personalidad, con un poco de azar para que dos iguales no vayan al compás.
            data.Personality = Personalities.Resolve(data.Personality, data.Polygon);
            Character = Personalities.Of(data.Personality);
            float m = Mathf.Max(WorldWidth, WorldHeight);
            float speed = Random.Range(0.9f, 1.1f);
            hopDuration = 0.5f * Character.HopTime / speed;
            hopLength = 0.5f * m * Character.HopLength;
            hopHeight = 0.22f * m * Character.HopHeight;
            float aspect = WorldWidth / Mathf.Max(WorldHeight, 0.01f);
            tilt = Mathf.Lerp(16f, 7f, Mathf.InverseLerp(0.5f, 1.5f, aspect)) * Character.Tilt;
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
            // Una criatura dormida tendida en la mesa se agarra como cualquier otra: el cuerpo físico se retira y cuelga de la mano.
            if (hullGo != null || rb != null)
            {
                Ground = BodyGround;
                Lift = Mathf.Max(Lift, restOffsetY);
                DropBody();
                OnTable = false;
                var pick = GetComponent<BoxCollider>();
                if (pick != null) pick.enabled = true;
            }
            CurrentMode = Mode.Held;
            lean = 0f;
            heldWake = 0f;
            // Al agarrarla puede despertarse del susto; si no, sigue dormida colgando de la mano.
            if (Asleep) { if (Random.value < WakeOnGrabChance * Character.WakeRate) WakeUp(); }
            else if (Character.Kind == Personality.Shy) Startle();          // a una tímida la asusta que la levanten
            heldTime = 0f;
            visitExcite = 0; ChargeTarget = null; ChargeImpact = false;
            heldLift = lift;
            heldTarget = Ground;
            gVel = Vector2.zero;
            lVel = 0f;
            popScale = 1f;
        }

        public void SetHeldTarget(Vector2 ground) { heldTarget = ground; }
        /// <summary>A qué altura de la mesa cuelga mientras se la sostiene.</summary>
        public void SetHeldLift(float lift) { heldLift = lift; }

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
        public bool CanBeGrabbed => CurrentMode == Mode.Idle || CurrentMode == Mode.Hopping || CurrentMode == Mode.Falling || CurrentMode == Mode.Drowsy ||
                                    (CurrentMode == Mode.FloorLying && Asleep && OnTable);

        /// <summary>Está fuera de la mesa o tendida: al guardar se toma el centro de la mesa como posición.</summary>
        public bool IsDownOrAway => CurrentMode == Mode.FloorFall || CurrentMode == Mode.FloorLying ||
                                    CurrentMode == Mode.Lying || CurrentMode == Mode.StandUp;

        public bool ReadyToRespawn => CurrentMode == Mode.FloorLying && !OnTable && lieTimer >= FloorRespawnDelay;      // las que quedaron sobre la mesa se paran ahí mismo (o siguen dormidas): no se las lleva al centro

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
                var all = new List<Vector2>();
                foreach (var outline in pa.Data.Outlines()) all.AddRange(outline);
                var ahull = PolygonUtils.ConvexHull(all, 20);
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
            transform.SetPositionAndRotation(new Vector3(Ground.x, ctx.SurfaceY + Lift, Ground.y), Quaternion.Euler(0f, yaw, 0f) * Quaternion.Euler(bodyLean, 0f, 0f));
            bodyLean = 0f;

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

        void TickFloorLying(float dt)
        {
            lieTimer += dt;
            if (Asleep && OnTable) Ground = BodyGround;          // para que el anillo de "se puede agarrar" y el nombre sigan a la criatura
        }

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
        public bool ReadyToStandInPlace => CurrentMode == Mode.FloorLying && OnTable && !Asleep && lieTimer >= 0.35f;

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

        /// <summary>Suelta la criatura: cae con gravedad y rebota un poco.</summary>
        public void Drop()
        {
            CurrentMode = Mode.Falling;
            vy = 0f;
        }

        // ---- dormir: de noche, con el foco de la mesa apagado

        /// <summary>Probabilidad de despertarse del susto al ser agarrada dormida (si no, sigue dormida en la mano).</summary>
        public static float WakeOnGrabChance = 0.35f;
        /// <summary>Probabilidad por segundo de despertarse sola mientras está dormida en la mano.</summary>
        public const float WakeWhileHeldPerSecond = 0.08f;
        public const float DrowsyTime = 1.1f;

        /// <summary>Quiere estar dormida: no deambula, no embiste ni patea, y queda tendida. Se limpia con WakeUp.</summary>
        public bool Asleep { get; private set; }
        /// <summary>Sueltan Zzz mientras duerme (para las pruebas).</summary>
        public bool ZzzActive => zzzOn;
        /// <summary>Ya se mandó despertar con un retraso y todavía no pasó.</summary>
        public bool WakePending => wakeDelay >= 0f;

        float drowsyT, wakeDelay = -1f, heldWake;
        int tipSign = 1;
        ParticleSystem zzz;
        bool zzzOn;

        /// <summary>Puede empezar a dormirse ahora: está quieta de pie y todavía no se durmió.</summary>
        public bool CanFallAsleep => CurrentMode == Mode.Idle && !Asleep && !Attentive;

        /// <summary>Se duerme: bosteza, se inclina y cae con físicas (de frente o de espaldas, al azar). Despierta con WakeUp.</summary>
        public void FallAsleep()
        {
            Asleep = true;
            wakeDelay = -1f;
            if (CurrentMode == Mode.Idle) BeginDrowsy(DrowsyTime);
        }

        void BeginDrowsy(float time)
        {
            CurrentMode = Mode.Drowsy;
            drowsyT = 0f;
            drowsyLen = Mathf.Max(0.05f, time);
            tipSign = Random.value < 0.5f ? 1 : -1;
            visitExcite = 0; ChargeTarget = null; ChargeImpact = false;
        }

        float drowsyLen = DrowsyTime;
        float lean, bodyLean;                                  // inclinación (grados) hacia atrás (+) o adelante (-) al dormirse

        void TickDrowsy(float dt)
        {
            drowsyT += dt;
            float u = Mathf.Clamp01(drowsyT / drowsyLen);
            // Bostezo: se agacha despacio, se estira un poco y se va inclinando hacia donde va a caer.
            squash = 1f - 0.16f * Mathf.Sin(Mathf.Min(u * 1.6f, 1f) * Mathf.PI) + 0.05f * Mathf.Sin(time * 2f);
            roll = 2f * Mathf.Sin(time * 3f) * (1f - u);
            // Se va echando hacia atrás o hacia adelante (pivotando sobre la base): al final ya pasó el punto de no retorno.
            lean = tipSign * 32f * u * u;
            Lift = WorldWidth * 0.5f * Mathf.Sin(Mathf.Abs(lean) * Mathf.Deg2Rad);
            yawTurn = Mathf.SmoothDamp(yawTurn, 0f, ref yawVel, 0.25f, Mathf.Infinity, dt);
            if (u < 1f) return;

            squash = 1f; roll = 0f;
            bodyLean = lean; lean = 0f;
            // Se cae: un empujoncito hacia adelante o hacia atrás respecto de la cámara, y la gravedad hace el resto.
            float yaw = (FaceCamera ? ctx.CameraYaw : 0f) + yawTurn;
            Vector3 right = Quaternion.Euler(0f, yaw, 0f) * Vector3.right;
            Vector3 fwd = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
            // Eje de giro: +right la manda hacia atrás (de espaldas), -right hacia adelante (de frente).
            BecomeBody(new Rect(-100f, -100f, 200f, 200f), -fwd * tipSign * 0.35f, right * (tipSign * 2.4f), 0.04f);
        }

        /// <summary>Se despierta (con un pequeño retraso opcional, para que no despierten todas juntas). Se para donde está.</summary>
        public void WakeUp(float delay = 0f)
        {
            if (!Asleep) return;
            if (delay > 0f) { wakeDelay = delay; return; }
            Asleep = false;
            wakeDelay = -1f;
            napLeft = 0f;
            if (CurrentMode == Mode.Held) Startle();                 // se despierta en la mano: del susto pega un brinco
            if (CurrentMode == Mode.Drowsy)
            {
                CurrentMode = Mode.Idle;
                squash = 1f; roll = 0f; lean = 0f;
                idleTimer = Random.Range(0.4f, 1.2f);
            }
            // Si está tendida en la mesa, TableController la para (ReadyToStandInPlace); si está en la mano, sigue despierta.
        }

        // ---- susto: despertarse en la mano del jugador

        public const float StartleTime = 0.85f;
        float startledT;
        /// <summary>Está en pleno susto (se acaba de despertar en la mano): brinca, se sacude y muestra un "!".</summary>
        public bool IsStartled => startledT > 0f;
        /// <summary>Cuántos "!" hay en el aire (para las pruebas).</summary>
        public int ExclaimCount => exclaim != null ? exclaim.particleCount : 0;

        ParticleSystem exclaim;
        static Texture2D exTex;
        static Material exMat;

        void Startle()
        {
            startledT = StartleTime;
            EmitExclaim();
        }

        void BuildExclaim()
        {
            if (exTex == null) exTex = BuildExclaimTexture();
            if (exMat == null) exMat = new Material(Shader.Find("Sprites/Default")) { mainTexture = exTex };

            var go = new GameObject("Exclaim");
            go.transform.SetParent(transform, false);
            exclaim = go.AddComponent<ParticleSystem>();
            exclaim.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            var main = exclaim.main;
            main.loop = false;
            main.startLifetime = 1.1f;
            main.startSpeed = 0f;
            main.startSize = 0.6f;
            main.startColor = Color.white;
            main.maxParticles = 4;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;       // acompaña a la criatura mientras la lleva la mano
            main.playOnAwake = false;

            var emission = exclaim.emission;
            emission.enabled = false;

            // Aparece de golpe, un poco más grande, y se acomoda.
            var size = exclaim.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.15f), new Keyframe(0.1f, 1.3f), new Keyframe(0.25f, 1f), new Keyframe(1f, 1f)));

            var col = exclaim.colorOverLifetime;
            col.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                         new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 0.65f), new GradientAlphaKey(0f, 1f) });
            col.color = grad;

            var rend = go.GetComponent<ParticleSystemRenderer>();
            rend.sharedMaterial = exMat;
            rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            rend.receiveShadows = false;
            rend.sortingOrder = 6;
        }

        void EmitExclaim()
        {
            if (exclaim == null) return;
            var box = GetComponent<BoxCollider>();
            Vector3 center = box != null ? transform.TransformPoint(box.center) : transform.position;
            Vector3 head = center + Vector3.up * (WorldHeight * 0.45f + 0.3f) + transform.right * (WorldWidth * 0.4f + 0.25f);      // al costado de la cabeza: así no queda tapado por el nombre
            exclaim.Play();
            exclaim.Emit(new ParticleSystem.EmitParams
            {
                position = exclaim.transform.InverseTransformPoint(head),
                velocity = new Vector3(0f, 0.25f, 0f),
                startSize = 0.7f * Mathf.Clamp(Mathf.Max(WorldWidth, WorldHeight) / 1.5f, 0.8f, 1.6f),
                startLifetime = 1.1f,
                rotation = Random.Range(-8f, 8f),
                startColor = Color.white,
            }, 1);
        }

        /// <summary>Un "!" amarillo con contorno oscuro, dibujado por código.</summary>
        static Texture2D BuildExclaimTexture()
        {
            const int n = 64;
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, name = "Exclaim" };
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    var q = new Vector2(x + 0.5f, y + 0.5f);
                    // Barra que se afina hacia abajo + punto.
                    float topW = 9f, botW = 4.5f, y0 = 24f, y1 = 56f;
                    float t = Mathf.Clamp01((q.y - y0) / (y1 - y0));
                    float half = Mathf.Lerp(botW, topW, t);
                    float dBar = Mathf.Max(Mathf.Abs(q.x - 32f) - half, Mathf.Max(y0 - q.y, q.y - y1));
                    float dDot = Vector2.Distance(q, new Vector2(32f, 12f)) - 6.5f;
                    float dist = Mathf.Min(dBar, dDot);                    // negativo adentro
                    float fill = Mathf.Clamp01(0.5f - dist);
                    float edge = Mathf.Clamp01(4.5f - dist);
                    Color col = Color.Lerp(new Color(0.20f, 0.12f, 0.07f), new Color(1f, 0.82f, 0.25f), fill);
                    col.a = edge;
                    px[y * n + x] = col;
                }
            tex.SetPixels32(px);
            tex.Apply(true);
            return tex;
        }

        // ---- siestas: dormirse un rato de día (las dormilonas)

        float napLeft;
        /// <summary>Duerme una siesta: se despertará sola al terminar.</summary>
        public bool Napping => napLeft > 0f;

        public void Nap(float seconds)
        {
            FallAsleep();
            napLeft = seconds;
        }

        /// <summary>La siesta se convierte en sueño de noche: ya no despierta sola.</summary>
        public void EndNapTimer() { napLeft = 0f; }

        void TickWake(float dt)
        {
            if (napLeft > 0f && CurrentMode != Mode.Held)
            {
                napLeft -= dt;
                if (napLeft <= 0f) { napLeft = 0f; WakeUp(); }
            }
            if (wakeDelay < 0f) return;
            wakeDelay -= dt;
            if (wakeDelay <= 0f) { wakeDelay = -1f; WakeUp(); }
        }

        static Texture2D zTex;
        static Material zMat;

        void BuildZzz()
        {
            if (zTex == null) zTex = BuildZTexture();
            if (zMat == null) zMat = new Material(Shader.Find("Sprites/Default")) { mainTexture = zTex };

            var go = new GameObject("Zzz");
            go.transform.SetParent(transform, false);
            zzz = go.AddComponent<ParticleSystem>();
            zzz.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            // Las Z se emiten por código (ver UpdateZzz), de a tres seguidas y cada una con su tamaño y su lugar.
            var main = zzz.main;
            main.loop = false;
            main.startLifetime = 2.4f;
            main.startSpeed = 0f;
            main.startSize = 0.4f;
            main.startColor = Color.white;
            main.maxParticles = 24;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.playOnAwake = false;

            var emission = zzz.emission;
            emission.enabled = false;

            var col = zzz.colorOverLifetime;
            col.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                         new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.12f), new GradientAlphaKey(1f, 0.6f), new GradientAlphaKey(0f, 1f) });
            col.color = grad;

            var rend = go.GetComponent<ParticleSystemRenderer>();
            rend.sharedMaterial = zMat;
            rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            rend.receiveShadows = false;
            rend.sortingOrder = 5;
        }

        // Tres Z que van creciendo y subiendo en diagonal ("z Z Z"), una tras otra; después una pausa y se repite.
        static readonly Vector3[] zzzOffsets = { new Vector3(0f, 0f, 0f), new Vector3(0.22f, 0.3f, 0f), new Vector3(0.5f, 0.65f, 0f) };
        static readonly float[] zzzSizes = { 0.26f, 0.38f, 0.54f };
        const float ZzzStep = 0.45f, ZzzPause = 1.7f;
        int zzzIndex;
        float zzzTimer;
        /// <summary>Cuántas Z hay en el aire ahora (para las pruebas).</summary>
        public int ZzzCount => zzz != null ? zzz.particleCount : 0;

        /// <summary>Una "Z" de cartón: crema con contorno oscuro, dibujada por código.</summary>
        static Texture2D BuildZTexture()
        {
            const int n = 64;
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, name = "Zzz" };
            Vector2 a = new Vector2(14, 50), b = new Vector2(50, 50), c = new Vector2(14, 14), d = new Vector2(50, 14);    // trazos: arriba, diagonal, abajo
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    var q = new Vector2(x + 0.5f, y + 0.5f);
                    float dist = Mathf.Min(Mathf.Min(SegDist(q, a, b), SegDist(q, b, c)), SegDist(q, c, d));
                    float fill = Mathf.Clamp01(5.5f - dist + 0.5f), edge = Mathf.Clamp01(9f - dist + 0.5f);
                    Color col = Color.Lerp(new Color(0.20f, 0.12f, 0.07f), new Color(1f, 0.96f, 0.82f), fill);
                    col.a = edge;
                    px[y * n + x] = col;
                }
            tex.SetPixels32(px);
            tex.Apply(true);
            return tex;
        }

        static float SegDist(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 pa = p - a, ba = b - a;
            float h = Mathf.Clamp01(Vector2.Dot(pa, ba) / Vector2.Dot(ba, ba));
            return (pa - ba * h).magnitude;
        }

        /// <summary>Las Zzz salen de la cabeza mientras duerme (de a tres, una tras otra); se apagan al despertar.</summary>
        void UpdateZzz(float dt)
        {
            if (zzz == null) return;
            bool want = Asleep && CurrentMode != Mode.Trashed && CurrentMode != Mode.Spawning;
            if (want != zzzOn)
            {
                zzzOn = want;
                zzzIndex = 0; zzzTimer = 0.2f;
                if (want) zzz.Play(); else zzz.Stop(true, ParticleSystemStopBehavior.StopEmitting);
            }
            if (!want) return;

            var box = GetComponent<BoxCollider>();
            Vector3 center = box != null ? transform.TransformPoint(box.center) : transform.position;
            Vector3 head = center + Vector3.up * (WorldHeight * 0.45f + 0.15f);
            zzz.transform.position = head;

            zzzTimer -= dt;
            if (zzzTimer > 0f) return;
            var ep = new ParticleSystem.EmitParams
            {
                position = head + zzzOffsets[zzzIndex] * Mathf.Max(0.8f, WorldWidth * 0.5f),
                velocity = new Vector3(0.05f, 0.14f, 0f),
                startSize = zzzSizes[zzzIndex] * Mathf.Clamp(Mathf.Max(WorldWidth, WorldHeight) / 1.5f, 0.8f, 1.6f),
                startLifetime = 2.6f,
                rotation = Random.Range(-14f, 14f),
                startColor = Color.white,
            };
            zzz.Emit(ep, 1);
            zzzIndex++;
            if (zzzIndex >= zzzOffsets.Length) { zzzIndex = 0; zzzTimer = ZzzPause; }
            else zzzTimer = ZzzStep;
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

        public bool CanStartBehavior => CurrentMode == Mode.Idle && !Asleep && !Attentive && BehaviorCooldown <= 0f && kickTimer < 0f;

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
                    if (!ctx.CanLeap(chargeFrom, chargeTo, this)) { squash = 1f; roll = 0f; EndCharge(); return; }   // hay algo en el medio: desiste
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

        // ---- apartarse (las tímidas)

        /// <summary>Se aleja a saltitos de un punto. No hace nada si no está quieta.</summary>
        public void Flee(Vector2 from)
        {
            if (CurrentMode != Mode.Idle || Asleep || attentive) return;
            Vector2 away = Ground - from;
            away = away.sqrMagnitude > 1e-4f ? away.normalized : Vector2.right;
            Rect r = ctx.MatRect;
            float margin = Mathf.Max(0.3f, HalfWidth + 0.2f);
            Vector2 best = Ground;
            // Primero en dirección contraria; contra el borde del tapete, de costado.
            foreach (float angle in new[] { 0f, 75f, -75f, 120f, -120f })
            {
                Vector2 dir = Quaternion.Euler(0f, 0f, angle) * away;
                Vector2 to = Ground + dir * 2.4f;
                to = new Vector2(Mathf.Clamp(to.x, r.xMin + margin, Mathf.Max(r.xMin + margin, r.xMax - margin)),
                                 Mathf.Clamp(to.y, r.yMin + margin, Mathf.Max(r.yMin + margin, r.yMax - margin)));
                if ((to - from).sqrMagnitude <= (best - from).sqrMagnitude || !ctx.CanLeap(Ground, to, this)) continue;
                best = to;
                if ((best - Ground).magnitude > 1.5f) break;
            }
            if ((best - Ground).magnitude < 0.3f) return;
            visitExcite = 0; visitTarget = null;
            blockedT = 0f;
            singleHop = false;
            hopTarget = best;
            BeginNextHop();
        }

        // ---- juguetes: patear la pelota

        /// <summary>Segundos hasta que pueda volver a patear (para que no sea una metralleta).</summary>
        public float KickCooldown;
        /// <summary>Tras patear (o ser golpeada) un instante en que la pelota no la golpea: no se pega a sí misma.</summary>
        public float HitImmunity;
        /// <summary>true en el instante del golpe de pie: la mesa aplica el impulso a la pelota y lo apaga.</summary>
        public bool KickReady;
        float kickTimer = -1f;

        public bool CanKick => (CurrentMode == Mode.Idle || CurrentMode == Mode.Hopping) && !Asleep && !Attentive && KickCooldown <= 0f && kickTimer < 0f;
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
                case Mode.Drowsy: TickDrowsy(dt); break;
            }

            TickWake(dt);
            if (CurrentMode == Mode.Idle || CurrentMode == Mode.Hopping) ClampToMat(dt);
            ApplyPose(dt);
            UpdateZzz(dt);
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
            idleTimer -= dt * Character.PauseRate;
            squash = 1f + 0.025f * Mathf.Sin(time * 2.4f);
            landSquash = Mathf.MoveTowards(landSquash, 0f, dt * 1.5f);
            Lift = 0f;
            roll = Mathf.SmoothDamp(roll, attentive ? 0f : 2.5f * Mathf.Sin(time * 1.3f), ref rollVel, 0.15f, Mathf.Infinity, dt);
            float look = Character.Kind == Personality.Curious ? 34f * Mathf.Sin(time * 1.4f) : 0f;    // la curiosa mira a los lados
            yawTurn = Mathf.SmoothDamp(yawTurn, attentive ? AttentionYaw : look, ref yawVel, 0.25f, Mathf.Infinity, dt);

            if (attentive) return;                                       // quieta mientras tiene la ficha abierta (dormida, no se cae)
            if (Asleep) { BeginDrowsy(0.5f); return; }                 // la soltaron dormida: se vuelve a caer
            if (idleTimer <= 0f) StartWander();
        }

        float blockedT;

        /// <summary>Lo aparta de un obstáculo (también el salto en curso, para que no lo deshaga).</summary>
        public void Push(Vector2 delta, float dt)
        {
            Ground += delta;
            hopFrom += delta;
            hopTo += delta;
            chargeFrom += delta;
            chargeTo += delta;
            blockedT += dt;
            if (blockedT > 1f) { hopTarget = hopTo; blockedT = 0f; }      // no hay paso: deja de insistir
        }

        void StartWander()
        {
            blockedT = 0f;
            if (Random.value < Character.JoyHop)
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
                if (attentive) { CurrentMode = Mode.Idle; visitExcite = 0; visitTarget = null; }     // termina el salto y se queda
                else if (singleHop)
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
            // Susto: un brinco corto en la mano (sube y vuelve a colgar).
            float startleK = 0f, startleU = 1f;
            if (startledT > 0f)
            {
                startledT = Mathf.Max(0f, startledT - dt);
                startleU = 1f - startledT / StartleTime;                      // 0 al empezar, 1 al terminar
                startleK = 1f - startleU;                                       // 1 al empezar, 0 al terminar
            }
            float startleHop = startledT > 0f ? 0.45f * Mathf.Sin(Mathf.Min(startleU * 2.2f, 1f) * Mathf.PI) : 0f;
            Lift = Mathf.SmoothDamp(Lift, heldLift + startleHop, ref lVel, startledT > 0f ? 0.05f : 0.14f, Mathf.Infinity, dt);

            float swing = Mathf.Clamp(-Vector2.Dot(gVel, CameraRight()) * 4f, -28f, 28f) + 2.5f * Mathf.Sin(time * 3.4f);
            if (Asleep) swing = swing * 1.5f + 7f * Mathf.Sin(time * 1.1f);             // dormida cuelga floja, balanceándose
            swing += Mathf.Sin(time * 48f) * 18f * startleK * startleK;                 // se sacude de susto
            float sq = Asleep ? 1.0f + 0.03f * Mathf.Sin(time * 1.6f) : 1.06f + 0.02f * Mathf.Sin(time * 10f);
            float turn = 0f, smooth = startledT > 0f ? 0.03f : Asleep ? 0.22f : 0.1f;
            heldTime += dt;
            if (!Asleep) HeldManners(ref swing, ref sq, ref turn, ref smooth);
            roll = Mathf.SmoothDamp(roll, swing, ref rollVel, smooth, Mathf.Infinity, dt);
            if (startledT > 0f) sq += 0.32f * startleK * (0.65f + 0.35f * Mathf.Sin(time * 36f));   // se estira de golpe
            squash = Mathf.Lerp(squash, sq, (startledT > 0f ? 30f : 10f) * dt);
            landSquash = 0f;
            yawTurn = Mathf.SmoothDamp(yawTurn, turn, ref yawVel, 0.2f, Mathf.Infinity, dt);

            // Dormida en la mano: de a poco puede despertarse.
            if (Asleep && Random.value < WakeWhileHeldPerSecond * Character.WakeRate * dt) WakeUp();
        }

        float heldTime;

        /// <summary>Cómo se porta mientras la sostienen: balanceo, estirones y hacia dónde mira, según su personalidad.</summary>
        void HeldManners(ref float swing, ref float stretch, ref float turn, ref float smooth)
        {
            switch (Character.Kind)
            {
                case Personality.Calm:                                             // se deja llevar
                    swing *= 0.35f;
                    stretch = 1.03f;
                    break;
                case Personality.Playful:                                          // se menea contenta
                    swing += 13f * Mathf.Sin(time * 9f);
                    stretch += 0.08f * Mathf.Sin(time * 18f);
                    smooth = 0.05f;
                    break;
                case Personality.Mischievous:                                      // forcejea a tirones
                    float tug = Mathf.Clamp01(Mathf.Sin(time * 2.6f) * 2f);
                    swing += 30f * tug * Mathf.Sin(time * 19f);
                    stretch += 0.1f * tug * Mathf.Sin(time * 38f);
                    turn = 35f * tug * Mathf.Sin(time * 9f);
                    smooth = 0.03f;
                    break;
                case Personality.Affectionate:                                     // se calma enseguida
                    swing *= Mathf.Lerp(1f, 0.15f, heldTime / 1.2f);
                    stretch += 0.035f * Mathf.Sin(time * 4f);
                    break;
                case Personality.Shy:                                              // tiembla
                    swing = swing * 0.6f + 6f * Mathf.Sin(time * 44f);
                    stretch = 0.93f + 0.02f * Mathf.Sin(time * 40f);
                    smooth = 0.02f;
                    break;
                case Personality.Curious:                                          // mira para todos lados
                    turn = 55f * Mathf.Sin(time * 2.1f);
                    break;
                case Personality.Grumpy:                                           // se sacude enfadada, a rachas
                    bool fuss = Mathf.Sin(time * 3.1f) > 0.45f;
                    if (fuss) { swing += 22f * Mathf.Sign(Mathf.Sin(time * 26f)); smooth = 0.03f; }
                    stretch = fuss ? 0.9f : 1f;
                    break;
            }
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
            // Agarrada, la criatura se balancea alrededor de su punto más alto.
            float hb = CurrentMode == Mode.Held ? 1f : 0f;
            heldBlend = dt > 0f ? Mathf.MoveTowards(heldBlend, hb, dt * 7f) : hb;
            Quaternion rot = Quaternion.Euler(lean, 0f, roll);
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
