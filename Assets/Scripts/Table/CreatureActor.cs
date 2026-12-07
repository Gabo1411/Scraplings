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
        public enum Mode { Spawning, Idle, Hopping, Held, Falling, Trashed, FloorFall, FloorLying, Lying, StandUp }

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

        // caída al suelo: es una lámina, así que cae de frente o de espaldas y queda tendida
        float lieAngle;                 // 0 de pie; -90 boca abajo (cayó de frente); +90 boca arriba (cayó de espaldas)
        float lieSide;                  // -1 de frente, +1 de espaldas
        float lieRest, apexLift, lieTimer, standT, lyingYaw, faceBlend;
        bool yawFrozen, landed;
        const float FloorRespawnDelay = 1.0f;     // cuánto queda en el suelo antes de reaparecer en la mesa
        const float LyingPause = 0.45f;           // pausa tendida en la mesa antes de pararse
        const float StandUpDuration = 0.3f;       // pararse: simple, sin gestos
        const float PopSpeed = 4.6f;              // rebote al ser soltada, antes de volcarse
        const float LeanDegrees = 14f;            // se inclina hacia su lado mientras sube, como tomando carrera para caer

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
            frontMat = data.Face != null ? CardboardTextures.LitMaterial(data.Face, 0.12f) : plain;
            vgo.AddComponent<MeshRenderer>().sharedMaterials = new[] { frontMat, edge, plain };

            Rect b = PolygonUtils.Bounds(poly);
            WorldWidth = b.width * scale;
            WorldHeight = b.height * scale;

            var box = gameObject.AddComponent<BoxCollider>();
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

        // ---- caída al suelo, reaparición en la mesa y levantarse

        /// <summary>Se puede agarrar solo si está de pie sobre la mesa (o cayendo sobre ella).</summary>
        public bool CanBeGrabbed => CurrentMode == Mode.Idle || CurrentMode == Mode.Hopping || CurrentMode == Mode.Falling;

        /// <summary>Está fuera de la mesa o tendida: al guardar se toma el centro de la mesa como posición.</summary>
        public bool IsDownOrAway => CurrentMode == Mode.FloorFall || CurrentMode == Mode.FloorLying ||
                                    CurrentMode == Mode.Lying || CurrentMode == Mode.StandUp;

        public float LieAngle => lieAngle;
        public bool ReadyToRespawn => CurrentMode == Mode.FloorLying && lieTimer >= FloorRespawnDelay;

        float LieHalfThickness => Data.Thickness * 0.5f * worldScale;

        /// <summary>
        /// Soltada fuera de la mesa: cae al suelo y, por ser una lámina, se vuelca de frente (side = -1)
        /// o de espaldas (side = +1) y queda tendida. El área "room" limita dónde puede caer.
        /// </summary>
        public void FallToFloor(float side, Rect room)
        {
            CurrentMode = Mode.FloorFall;
            lieSide = side < 0f ? -1f : 1f;
            Hovered = false;
            Ground = new Vector2(Mathf.Clamp(Ground.x, room.xMin, room.xMax), Mathf.Clamp(Ground.y, room.yMin, room.yMax));
            lieRest = -ctx.SurfaceY + LieHalfThickness;
            apexLift = Mathf.Max(Lift, lieRest + 0.5f);
            Lift = apexLift;
            vy = PopSpeed;                                   // primero rebota hacia arriba, ligeramente
            landed = false;
            lyingYaw = (FaceCamera ? ctx.CameraYaw : 0f) + yawTurn;      // queda orientada como cayó, sin seguir a la cámara
            yawFrozen = true;
            faceBlend = 0f;
            var col = GetComponent<BoxCollider>();
            if (col != null) col.enabled = false;
        }

        void TickFloorFall(float dt)
        {
            roll = Mathf.SmoothDamp(roll, 0f, ref rollVel, 0.1f, Mathf.Infinity, dt);
            vy -= Gravity * dt;
            Lift += vy * dt;

            if (!landed)
            {
                if (vy > 0f)
                {
                    // Sube: se estira un poco y se inclina hacia su lado (toma impulso).
                    apexLift = Mathf.Max(apexLift, Lift);
                    float rise = 1f - Mathf.Clamp01(vy / PopSpeed);                 // 0 al soltar .. 1 en la cima
                    lieAngle = lieSide * LeanDegrees * Mathf.SmoothStep(0f, 1f, rise);
                    squash = Mathf.Lerp(squash, 1f + 0.10f * (1f - rise), 14f * dt);
                }
                else
                {
                    // Cae: se vuelca de frente o de espaldas; al tocar el suelo ya está tendida.
                    float fallen = Mathf.Clamp01(1f - (Lift - lieRest) / Mathf.Max(0.01f, apexLift - lieRest));
                    float e = fallen * fallen * (3f - 2f * fallen);
                    lieAngle = lieSide * Mathf.Lerp(LeanDegrees, 90f, e);
                    squash = Mathf.Lerp(squash, 1f, 10f * dt);
                }
            }

            if (Lift <= lieRest)
            {
                Lift = lieRest;
                lieAngle = lieSide * 90f;
                landed = true;
                if (-vy > 3f)
                {
                    landSquash = Mathf.Clamp(-vy * 0.02f, 0.04f, 0.15f);
                    vy = -vy * 0.30f;                                    // rebota un poco, plana
                }
                else
                {
                    vy = 0f;
                    CurrentMode = Mode.FloorLying;
                    lieTimer = 0f;
                }
            }
        }

        void TickFloorLying(float dt)
        {
            lieTimer += dt;
            landSquash = Mathf.MoveTowards(landSquash, 0f, dt * 0.6f);
            Lift = lieRest;
        }

        /// <summary>Reaparece sobre la mesa tendida igual que cayó (de frente o de espaldas), con un "pop".</summary>
        public void AppearOnTable(Vector2 ground)
        {
            Ground = ground;
            lieRest = LieHalfThickness;
            Lift = lieRest;
            vy = 0f;
            landSquash = 0f;
            CurrentMode = Mode.Lying;
            lieTimer = 0f;
            spawnT = 0f;
            popScale = 0f;
        }

        void TickLying(float dt)
        {
            lieTimer += dt;
            spawnT += dt / 0.35f;
            popScale = HopAnimation.EaseOutBack(Mathf.Min(spawnT, 1f));
            Lift = lieRest;
            if (lieTimer >= 0.35f + LyingPause)
            {
                CurrentMode = Mode.StandUp;
                standT = 0f;
            }
        }

        /// <summary>Se para de forma simple (sin gestos): gira sobre su base hasta quedar de pie y mira a la cámara.</summary>
        void TickStandUp(float dt)
        {
            standT += dt;
            float u = Mathf.Clamp01(standT / StandUpDuration);
            float e = u * u * (3f - 2f * u);
            lieAngle = lieSide * 90f * (1f - e);
            faceBlend = e;
            Lift = LieHalfThickness * Mathf.Abs(Mathf.Sin(lieAngle * Mathf.Deg2Rad));
            squash = 1f;

            if (u >= 1f)
            {
                lieAngle = 0f;
                Lift = 0f;
                yawFrozen = false;
                faceBlend = 0f;
                var col = GetComponent<BoxCollider>();
                if (col != null) col.enabled = true;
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

        // ------------------------------------------------------------------ Simulación

        public void Tick(float dt)
        {
            dt = Mathf.Clamp(dt, 0f, 0.05f);
            time += dt;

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
            }

            if (CurrentMode == Mode.Idle || CurrentMode == Mode.Hopping) ClampToMat();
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
                if (singleHop) { CurrentMode = Mode.Idle; idleTimer = Random.Range(1.2f, 3.2f); }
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

        void ClampToMat()
        {
            Rect r = ctx.MatRect;
            float m = 0.15f;
            Ground.x = Mathf.Clamp(Ground.x, r.xMin + m, Mathf.Max(r.xMin + m, r.xMax - m));
            Ground.y = Mathf.Clamp(Ground.y, r.yMin + m, Mathf.Max(r.yMin + m, r.yMax - m));
        }

        void ApplyPose(float dt)
        {
            float target = (Hovered && CurrentMode != Mode.Held) ? 1.06f : 1f;
            hoverScale = dt > 0f ? Mathf.Lerp(hoverScale, target, 12f * dt) : target;

            float s = worldScale * hoverScale * popScale;
            float sy = Mathf.Max(0.3f, squash * (1f - landSquash));
            float sx = 1f / Mathf.Sqrt(sy);
            visual.localScale = new Vector3(sx * s, sy * s, s);
            // Agarrada, la criatura cuelga de su punto más alto: el balanceo gira alrededor de ese punto.
            float hb = CurrentMode == Mode.Held ? 1f : 0f;
            heldBlend = dt > 0f ? Mathf.MoveTowards(heldBlend, hb, dt * 7f) : hb;
            // Tendida o levantándose: se vuelca sobre su base (eje X) y el balanceo es el de pie.
            Quaternion rot = Quaternion.Euler(lieAngle, 0f, 0f) * Quaternion.Euler(0f, 0f, roll);
            Vector3 pivot = new Vector3(topLocal.x * sx * s, topLocal.y * sy * s, 0f) * heldBlend;
            visual.localRotation = rot;
            visual.localPosition = pivot - rot * pivot;

            transform.position = new Vector3(Ground.x, ctx.SurfaceY + Lift, Ground.y);
            float camYaw = (FaceCamera ? ctx.CameraYaw : 0f) + yawTurn;
            float yaw = yawFrozen ? Mathf.LerpAngle(lyingYaw, camYaw, faceBlend) : camYaw;
            transform.rotation = Quaternion.Euler(0f, yaw, 0f);

            UpdateRing(dt);
        }
    }
}
