using System.Collections.Generic;
using CardboardPets.Core;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace CardboardPets.Table
{
    /// <summary>
    /// Prototipo 4 — La mesa de juegos: tapete de cartón sobre una mesa de madera, cámara estilo
    /// Sims/Animal Crossing, criaturas que deambulan a saltitos y que el jugador puede agarrar,
    /// mover y soltar. Si se sueltan fuera de la mesa reaparecen en el centro entre humo.
    /// </summary>
    public partial class TableController : MonoBehaviour, ITableContext
    {
        [Header("Mesa")]
        // No serializados: así un cambio de tamaño aquí no queda tapado por valores viejos guardados en la escena.
        [System.NonSerialized] public Vector2 tableSize = new Vector2(16.5f, 12.8f);                // el borde de madera del fondo es ancho: ahí va la caja del interruptor
        [System.NonSerialized] public Vector2 matSize = new Vector2(14.8f, 9.8f);
        public float tableHeight = 2f;

        [Header("Criaturas")]
        public float creatureScale = 0.5f;
        public float holdLift = 1.4f;

        const float MatThickness = 0.06f;

        public float SurfaceY => tableHeight + MatThickness;
        public Rect MatRect { get; private set; }
        public Rect TableRect => topRect;
        /// <summary>Hasta dónde puede caer algo que sale de la mesa (con margen de las paredes).</summary>
        static Rect RoomRect => new Rect(-(RoomBuilder.HalfX - 1.5f), -(RoomBuilder.HalfZ - 1.5f), (RoomBuilder.HalfX - 1.5f) * 2f, (RoomBuilder.HalfZ - 1.5f) * 2f);
        public float CameraYaw => sYaw;

        Rect topRect;
        Camera cam;
        Material edgeMat, plainMat;
        readonly List<CreatureActor> actors = new List<CreatureActor>();

        // cámara
        Vector3 camTarget, sTarget;
        float camYaw, camPitch = 48f, camDist = 17.5f;
        float sYaw, sPitch = 48f, sDist = 17.5f;

        // agarrar
        CreatureActor held;
        TrashBin bin;                      // cesto de la interfaz (abajo a la derecha)
        float saveTimer;
        GameCursor cursor;
        bool CursorOverCreature;          // para animar el cursor

        Rect panelRect;
        string status = "";

        RoomLighting lighting;
        bool hoverSwitch;
        static TableController current;

        /// <summary>
        /// Se llama justo antes de que Unity recargue los scripts con el juego en marcha: guarda la partida para no perder lo
        /// que hay en la mesa. Devuelve true si guardó algo.
        /// </summary>
        public static bool SaveBeforeReload()
        {
            if (current == null || current.menuMode) return false;
            current.SaveNow();
            return true;
        }

        /// <summary>
        /// Modo menú: la mesa vive de fondo del menú de inicio. No hay interfaz ni se agarra nada, la cámara se mueve sola
        /// y no se guarda nada (lo pone MainMenuController antes de que arranque la escena).
        /// </summary>
        [System.NonSerialized] public bool menuMode;
        readonly List<CreatureData> demoCreatures = new List<CreatureData>();     // criaturas de muestra si todavía no hay ninguna (no se guardan)

        // juguetes
        const string BallPref = "toys.ball";
        BallToy ball;
        BallToy heldBall;
        bool CursorOverBall;

        // ------------------------------------------------------------------ Setup

        void Awake()
        {
            MatRect = new Rect(-matSize.x * 0.5f, -matSize.y * 0.5f, matSize.x, matSize.y);
            topRect = new Rect(-tableSize.x * 0.5f, -tableSize.y * 0.5f, tableSize.x, tableSize.y);

            cam = Camera.main;
            cam.orthographic = false;
            cam.fieldOfView = 35f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.82f, 0.74f, 0.64f);

            // Sala de estar con sol entrando por la ventana (configura también la luz y el ambiente).
            var sunLight = FindFirstObjectByType<Light>();
            RoomBuilder.Build(transform, sunLight);
            lighting = RoomLighting.Create(transform, sunLight, cam);          // día y noche, foco de la mesa e interruptor
            current = this;
            if (!menuMode)
            {
                bin = new TrashBin();
                bin.ExcludeFromSceneLights(cam);                   // la luz de la sala no toca al cesto (y al revés)
            }

            // Físicas: colliders de suelo, paredes y mesa (la gravedad la aplica cada criatura; ver CreatureActor.ApplyGravity).
            PhysicsWorld.Build(transform, tableSize, tableHeight, SurfaceY);

            if (!menuMode)
            {
                cursor = new GameCursor();
                cursor.Hide();
            }

            plainMat = CardboardTextures.LitMaterial(CardboardTextures.CreateFace(512, 11));
            edgeMat = CardboardTextures.LitMaterial(CardboardTextures.CreateEdge());

            BuildTable();

            camTarget = sTarget = new Vector3(0f, tableHeight, 0f);
            sYaw = camYaw = 0f;

            if (menuMode)
            {
                // De fondo del menú: tus criaturas si ya tienes (hasta 8) o unas de muestra; y la pelota, para que jueguen.
                if (CreatureStore.Count > 0) { for (int i = 0; i < CreatureStore.Count && i < 8; i++) SpawnActor(CreatureStore.All[i]); }
                else foreach (var d in MakeDemoCreatures()) SpawnActor(d);
                SpawnDecorations();
                SpawnBall(false);
                MenuCamera(0f);
            }
            else
            {
                SpawnDecorations();
                foreach (var data in CreatureStore.All) SpawnActor(data);
                if (PlayerPrefs.GetInt(BallPref, 0) == 1) SpawnBall(false);
            }
            ApplyCamera(0f);
        }

        /// <summary>Criaturas de muestra para el fondo del menú cuando todavía no se hizo ninguna (no entran en el guardado).</summary>
        List<CreatureData> MakeDemoCreatures()
        {
            int[] shapes = { 1, 3, 5, 8, 2 };                          // estrella, gato, círculo, corazón, gota
            for (int i = 0; i < shapes.Length; i++)
            {
                if (!PolygonUtils.TryClean(SampleShapes.Get(shapes[i]), 0.0005f, 1e-4f, out var clean, out _)) continue;
                var poly = PolygonUtils.NormalizeToBase(clean, CreatureStore.StandardSize);
                var face = CardboardTextures.CreateTinted(Color.HSVToRGB((0.04f + i * 0.19f) % 1f, 0.55f, 0.95f), 256, 5 + i);
                demoCreatures.Add(new CreatureData { Name = CreatureStore.DefaultName, Polygon = poly.ToArray(), Face = face, Thickness = Viewer.ExtrusionViewer.DefaultThickness });
            }
            return demoCreatures;
        }

        /// <summary>La cámara del menú: un vaivén lento alrededor de la mesa, como una toma de presentación.</summary>
        void MenuCamera(float dt)
        {
            float t = Time.time;
            camYaw = Mathf.Sin(t * 0.13f) * 24f;
            camPitch = 33f + 4f * Mathf.Sin(t * 0.09f + 1f);
            camDist = 15f + 1.2f * Mathf.Sin(t * 0.07f);
            camTarget = new Vector3(0.6f * Mathf.Sin(t * 0.05f), tableHeight + 0.4f, -0.8f);
        }

        void BuildTable()
        {
            var wood = CardboardTextures.LitMaterial(CardboardTextures.CreateWood(), 0.15f);
            wood.mainTextureScale = new Vector2(4f, 3f);

            // Tablero
            var top = GameObject.CreatePrimitive(PrimitiveType.Cube);
            top.name = "TableTop";
            Destroy(top.GetComponent<Collider>());
            top.transform.position = new Vector3(0f, tableHeight - 0.125f, 0f);
            top.transform.localScale = new Vector3(tableSize.x, 0.25f, tableSize.y);
            top.GetComponent<Renderer>().sharedMaterial = wood;

            // Patas
            float lx = tableSize.x * 0.5f - 0.7f, lz = tableSize.y * 0.5f - 0.7f;
            float legH = tableHeight - 0.25f;
            for (int i = 0; i < 4; i++)
            {
                var leg = GameObject.CreatePrimitive(PrimitiveType.Cube);
                leg.name = "Leg" + i;
                Destroy(leg.GetComponent<Collider>());
                leg.transform.position = new Vector3((i % 2 == 0 ? -lx : lx), legH * 0.5f, (i < 2 ? -lz : lz));
                leg.transform.localScale = new Vector3(0.55f, legH, 0.55f);
                leg.GetComponent<Renderer>().sharedMaterial = wood;
            }

            // Tapete de cartón
            var mat = GameObject.CreatePrimitive(PrimitiveType.Cube);
            mat.name = "CardboardMat";
            Destroy(mat.GetComponent<Collider>());
            mat.transform.position = new Vector3(0f, tableHeight + MatThickness * 0.5f, 0f);
            mat.transform.localScale = new Vector3(matSize.x, MatThickness, matSize.y);
            mat.GetComponent<Renderer>().sharedMaterial = CardboardTextures.LitMaterial(MakeMatTexture(), 0.05f);
        }

        /// <summary>Cartón con un borde punteado impreso, como un tapete de juego.</summary>
        Texture2D MakeMatTexture()
        {
            int w = 640;
            int h = Mathf.RoundToInt(w * matSize.y / matSize.x);
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[w * h];
            var kraft = new Color(0.78f, 0.60f, 0.39f);
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    float fx = x / (float)w, fy = y / (float)h;
                    float n = (Mathf.PerlinNoise(fx * 8f, fy * 6f) - 0.5f) * 0.16f
                            + (Mathf.PerlinNoise(fx * 90f, fy * 14f) - 0.5f) * 0.12f;
                    Color c = kraft * (1f + n);

                    int dEdge = Mathf.Min(Mathf.Min(x, w - 1 - x), Mathf.Min(y, h - 1 - y));
                    if (dEdge >= 20 && dEdge <= 25)
                    {
                        bool horizontal = Mathf.Min(y, h - 1 - y) < Mathf.Min(x, w - 1 - x);
                        int along = horizontal ? x : y;
                        if ((along / 18) % 2 == 0) c *= 0.7f;
                    }
                    c.a = 1f;
                    px[y * w + x] = c;
                }
            tex.SetPixels32(px);
            tex.Apply(true);
            return tex;
        }

        // ------------------------------------------------------------------ Criaturas

        CreatureActor SpawnActor(CreatureData data)
        {
            var go = new GameObject(data.Name);
            go.transform.SetParent(transform, false);
            var actor = go.AddComponent<CreatureActor>();
            actor.Init(data, this, edgeMat, plainMat, creatureScale);

            bool arrived = !data.HasPosition;
            Vector2 pos = arrived
                ? (actors.Count > 0 ? Random.insideUnitCircle * 1.5f : Vector2.zero)
                : new Vector2(data.Position.x, data.Position.z);
            pos = ClearSpot(pos, actor.WorldWidth * DecorationRoom);
            actors.Add(actor);
            actor.SpawnAt(pos, arrived);
            if (arrived) { newcomer = actor; newcomerTime = NewcomerSeconds; greeted.Clear(); }
            if (arrived) SmokePuff.Spawn(new Vector3(pos.x, SurfaceY + 0.4f, pos.y), 1f);
            return actor;
        }

        void AddTestCreature()
        {
            int idx = Random.Range(1, SampleShapes.Names.Length);
            if (!PolygonUtils.TryClean(SampleShapes.Get(idx), 0.0005f, 1e-4f, out var clean, out _)) return;
            var poly = PolygonUtils.NormalizeToBase(clean, CreatureStore.StandardSize);
            Color tint = Color.HSVToRGB(Random.value, 0.55f, 0.95f);
            var face = CardboardTextures.CreateTinted(tint, 256, Random.Range(1, 999));
            var data = CreatureStore.Add(poly, face, Viewer.ExtrusionViewer.DefaultThickness, "Prueba");
            SpawnActor(data);
        }

        void ClearTable()
        {
            held = null;
            foreach (var a in actors) if (a != null) Destroy(a.gameObject);
            actors.Clear();
            CreatureStore.Clear();
            SaveSystem.Save();
        }

        /// <summary>Guarda posiciones y partida completa en disco.</summary>
        void SaveNow()
        {
            SavePositions();
            SaveSystem.Save();
            saveTimer = 0f;
        }

        /// <summary>Quita de la mesa (y del guardado) las criaturas que ya cayeron al tacho.</summary>
        void RemoveTrashed()
        {
            if (menuMode) return;
            bool removed = false;
            for (int i = actors.Count - 1; i >= 0; i--)
            {
                var a = actors[i];
                if (a != null && !a.IsGone) continue;
                if (a != null)
                {
                    CreatureStore.Remove(a.Data);
                    Destroy(a.gameObject);
                }
                actors.RemoveAt(i);
                removed = true;
            }
            if (removed) SaveNow();
        }

        void SavePositions()
        {
            foreach (var a in actors)
            {
                if (a == null || a.Data == null) continue;
                a.Data.HasPosition = true;
                // Si estaba en el suelo o tendida, se guarda en el centro de la mesa (vuelve de pie).
                Vector2 g = a.IsDownOrAway ? (a.OnTable ? a.BodyGround : Vector2.zero) : a.Ground;
                a.Data.Position = new Vector3(g.x, 0f, g.y);
            }
        }

        void OnDestroy()
        {
            if (current == this) current = null;
            if (menuMode)
            {
                // De fondo del menú no se guarda nada ni se toca la partida; solo se libera lo de muestra.
                foreach (var d in demoCreatures) if (d.Face != null) Scenery.Kill(d.Face);
                return;
            }
            ClearFileEntries();
            // Lo que estaba cayendo al cesto ya está descartado: no debe volver en la próxima partida.
            foreach (var a in actors)
                if (a != null && a.CurrentMode == CreatureActor.Mode.Trashed) CreatureStore.Remove(a.Data);
            foreach (var d in decorations)
                if (d != null && d.Trashed) DecorationStore.Remove(d.Data);
            SavePositions();
            SaveSystem.Save();
            if (cursor != null) cursor.Destroy();
            if (bin != null) bin.Destroy();
            Cursor.visible = true;
        }

        // ITableContext
        public bool CanLeap(Vector2 from, Vector2 to, CreatureActor who) => PathClear(from, to, who.WorldWidth * DecorationRoom);

        public Vector2 PickWanderTarget(CreatureActor who)
        {
            var kind = who.Character.Kind;
            // Si hay una pelota en la mesa, a veces van hacia ella (a jugar).
            if (BallOnTable && Random.value < who.Character.BallSeek)
            {
                Vector2 bg = ball.Ground;
                Vector2 away = who.Ground - bg;
                away = away.sqrMagnitude > 1e-4f ? away.normalized : Vector2.right;
                return bg + away * (who.HalfWidth + BallToy.Radius + 0.1f);
            }
            float margin = Mathf.Max(0.3f, who.HalfWidth + 0.2f);
            Rect r = MatRect;
            float x0 = r.xMin + margin, x1 = Mathf.Max(x0, r.xMax - margin);
            float y0 = r.yMin + margin, y1 = Mathf.Max(y0, r.yMax - margin);

            // La cariñosa busca compañía y la curiosa, algo que mirar.
            if (kind == Personality.Affectionate && Random.value < 0.7f && TryPickBeside(who, RandomOther(who), out Vector2 friend)) return friend;
            if (kind == Personality.Curious && Random.value < 0.65f && TryPickSight(who, out Vector2 sight)) return sight;

            bool loner = kind == Personality.Shy || kind == Personality.Grumpy;            // prefieren donde no hay nadie
            bool homebody = kind == Personality.Calm || kind == Personality.Sleepy;        // paseos cortos

            Vector2 best = who.Ground;
            float bestScore = float.MinValue;
            for (int i = 0; i < (loner ? 16 : 6); i++)
            {
                var cand = new Vector2(Random.Range(x0, x1), Random.Range(y0, y1));
                if (homebody)
                {
                    cand = who.Ground + Random.insideUnitCircle * 3f;
                    cand = new Vector2(Mathf.Clamp(cand.x, x0, x1), Mathf.Clamp(cand.y, y0, y1));
                }
                float score = 1000f;
                foreach (var o in actors)
                    if (o != null && o != who) score = Mathf.Min(score, Vector2.Distance(cand, o.Ground));
                if (!PathClear(who.Ground, cand, who.WorldWidth * DecorationRoom)) score -= 2000f;   // con una decoración en el medio, no
                if (score > bestScore) { bestScore = score; best = cand; }
            }
            return best;
        }

        CreatureActor RandomOther(CreatureActor who)
        {
            var others = new List<CreatureActor>();
            foreach (var o in actors) if (o != null && o != who && o.IsStanding) others.Add(o);
            return others.Count > 0 ? others[Random.Range(0, others.Count)] : null;
        }

        /// <summary>Un sitio libre al lado de otra criatura.</summary>
        bool TryPickBeside(CreatureActor who, CreatureActor other, out Vector2 spot)
        {
            spot = default;
            if (other == null) return false;
            return TryPickNear(who, other.Ground, (who.HalfWidth + other.HalfWidth) * 0.9f + 0.2f, out spot);
        }

        /// <summary>Algo que mirar: la recién llegada o una decoración.</summary>
        bool TryPickSight(CreatureActor who, out Vector2 spot)
        {
            spot = default;
            if (newcomerTime > 0f && newcomer != null && newcomer != who) return TryPickBeside(who, newcomer, out spot);
            if (decorations.Count == 0) return false;
            var d = decorations[Random.Range(0, decorations.Count)];
            if (d == null || d.Held || d.Trashed) return false;
            return TryPickNear(who, d.Ground, d.HalfWidth + who.WorldWidth * DecorationRoom + 0.3f, out spot);
        }

        /// <summary>Un punto a cierta distancia de otro, por el lado desde el que se llega, dentro del tapete y con paso libre.</summary>
        bool TryPickNear(CreatureActor who, Vector2 center, float distance, out Vector2 spot)
        {
            Vector2 from = who.Ground - center;
            from = from.sqrMagnitude > 1e-4f ? from.normalized : Vector2.down;
            spot = center + from * distance;
            Rect r = MatRect;
            spot = new Vector2(Mathf.Clamp(spot.x, r.xMin + 0.3f, r.xMax - 0.3f), Mathf.Clamp(spot.y, r.yMin + 0.3f, r.yMax - 0.3f));
            return PathClear(who.Ground, spot, who.WorldWidth * DecorationRoom);
        }

        /// <summary>Lo que cada personalidad hace por su cuenta además de pasear: apartarse, encararse o saludar a la nueva.</summary>
        void TickManners(float dt)
        {
            newcomerTime = Mathf.Max(0f, newcomerTime - dt);
            foreach (var a in actors)
            {
                if (a == null || a.Asleep || a.Attentive || a.CurrentMode != CreatureActor.Mode.Idle) continue;
                var kind = a.Character.Kind;

                if (kind == Personality.Shy)
                {
                    foreach (var o in actors)
                        if (o != null && o != a && o.IsStanding && Vector2.Distance(o.Ground, a.Ground) < a.HalfWidth + o.HalfWidth + 1.1f)
                        { a.Flee(o.Ground); break; }
                }
                else if (kind == Personality.Grumpy && a.CanStartBehavior)
                {
                    foreach (var o in actors)
                        if (o != null && o != a && o.IsStanding && !o.Attentive && o.HitImmunity <= 0f &&
                            Vector2.Distance(o.Ground, a.Ground) < a.HalfWidth + o.HalfWidth + 0.45f && Random.value < 1.2f * dt)
                        { a.BeginCharge(o); break; }
                }
                else if (kind == Personality.Curious && a.CanStartBehavior && newcomerTime > 0f && newcomer != null && newcomer != a &&
                         newcomer.IsStanding && !greeted.Contains(a))
                {
                    greeted.Add(a);
                    a.BeginVisit(newcomer);
                }
            }
        }

        const float NewcomerSeconds = 25f;
        CreatureActor newcomer;                                        // la última que llegó del taller, mientras es novedad
        float newcomerTime;
        readonly HashSet<CreatureActor> greeted = new HashSet<CreatureActor>();

        /// <summary>Empuja suavemente a las criaturas que se amontonan.</summary>
        void Separate(float dt)
        {
            for (int i = 0; i < actors.Count; i++)
                for (int j = i + 1; j < actors.Count; j++)
                {
                    var a = actors[i]; var b = actors[j];
                    if (a == null || b == null) continue;
                    if (!Movable(a) || !Movable(b)) continue;

                    Vector2 d = b.Ground - a.Ground;
                    float min = (a.WorldWidth + b.WorldWidth) * 0.3f;
                    float dist = d.magnitude;
                    if (dist >= min) continue;
                    Vector2 dir = dist > 1e-3f ? d / dist : Vector2.right;
                    float push = (min - dist) * 2f * dt;
                    if (!a.Attentive) a.Ground -= dir * (b.Attentive ? push * 2f : push);       // la de la ficha no se mueve
                    if (!b.Attentive) b.Ground += dir * (a.Attentive ? push * 2f : push);
                }
        }

        static bool Movable(CreatureActor a) =>
            a.CurrentMode == CreatureActor.Mode.Idle || a.CurrentMode == CreatureActor.Mode.Hopping;

        // ------------------------------------------------------------------ Entrada

        float GuiScale() => UiKit.GuiScale;

        Vector2 MouseGui()
        {
            return new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y) / GuiScale();
        }

        Vector2 GuiSize() => new Vector2(Screen.width, Screen.height) / GuiScale();

        /// <summary>El panel de la izquierda (y el cesto, mientras no se sostiene nada) bloquean la cámara y el agarre.</summary>
        bool PointerOverPanel()
        {
            if (UiKit.PointerBlocked(Input.mousePosition)) return true;           // indicador de pasos, ficha, diálogos...
            Vector2 gui = MouseGui();
            if (panelRect.Contains(gui)) return true;
            Vector2 size = GuiSize();
            return held == null && heldDecoration == null && TrashBin.HitRect(size.x, size.y).Contains(gui);
        }

        /// <summary>¿El cursor está sobre la zona del cesto (abajo a la derecha de la pantalla)?</summary>
        bool CursorOverBin()
        {
            Vector2 size = GuiSize();
            return TrashBin.HitRect(size.x, size.y).Contains(MouseGui());
        }

        /// <summary>Punto del mundo (a la profundidad dada) que se ve sobre el centro del cesto: hacia ahí vuela lo que se tira.</summary>
        Vector3 BinWorldTarget(float depth)
        {
            Vector2 size = GuiSize();
            Vector2 px = TrashBin.CenterScreenPixels(size.x, size.y, GuiScale());
            return cam.ScreenPointToRay(new Vector3(px.x, px.y, 0f)).GetPoint(depth);
        }

        void Update()
        {
            float dt = Time.deltaTime;
            if (menuMode) MenuCamera(dt);
            else
            {
                bool overUi = PointerOverPanel();
                HandleCamera(dt, overUi);
                HandleGrab(overUi);
            }

            if (debugPointer.HasValue && debugHeld != null) DragHeld(debugHeld, cam.ScreenPointToRay(debugPointer.Value));
            TickCard(Mathf.Min(Time.unscaledDeltaTime, 0.1f));
            foreach (var a in actors) if (a != null) a.Tick(dt);
            Separate(dt);
            TickDecorations(dt);
            SeparateFromDecorations(dt);
            TickToys(dt);
            TickBehaviors(dt);
            TickManners(dt);
            TickSleep(dt);
            RespawnFallen();
            TickBin(dt);
            RemoveTrashed();
            ApplyCamera(dt);

            if (menuMode) return;
            saveTimer += dt;
            if (saveTimer > 30f) SaveNow();                        // guardado automático cada tanto
        }

        /// <summary>Las que cayeron al suelo y ya pasaron su tiempo reaparecen tendidas sobre la mesa, igual que cayeron.</summary>
        void RespawnFallen()
        {
            foreach (var a in actors)
            {
                if (a == null) continue;
                // Quedó sobre la mesa (la lanzaron hacia adentro, o la golpearon sin sacarla): se para ahí mismo.
                if (a.ReadyToStandInPlace) { Debug.Log($"[Mesa] «{a.Data.Name}» se para donde cayó"); a.StandUpInPlace(); continue; }
                if (!a.ReadyToRespawn) continue;
                SmokePuff.Spawn(a.transform.position + Vector3.up * 0.2f, 0.9f);             // desaparece del suelo...
                Vector2 pos = actors.Count > 1 ? Random.insideUnitCircle * 1.2f : Vector2.zero;
                pos = ClearSpot(pos, a.WorldWidth * DecorationRoom);
                a.AppearOnTable(pos);                                                         // ...y aparece en la mesa
                SmokePuff.Spawn(new Vector3(pos.x, SurfaceY + 0.3f, pos.y), 1f);
            }
        }

        /// <summary>El cesto: tapa sincronizada con la tirada de la criatura que se está descartando.</summary>
        void TickBin(float dt)
        {
            if (bin == null) return;
            float progress = -1f;
            foreach (var a in actors)
                if (a != null && a.CurrentMode == CreatureActor.Mode.Trashed) { progress = Mathf.Max(progress, a.TrashProgress); }
            foreach (var d in decorations) if (d.Trashed) progress = Mathf.Max(progress, d.TrashProgress);
            bool anyHeld = held != null || heldBall != null || heldDecoration != null;
            bool hovering = anyHeld && CursorOverBin();
            bin.Tick(dt, hovering, progress, anyHeld);
        }

        void HandleCamera(float dt, bool overUi)
        {
            if (!overUi)
            {
                if (Input.GetMouseButton(1))
                {
                    camYaw += Input.GetAxis("Mouse X") * 3f;
                    camPitch = Mathf.Clamp(camPitch - Input.GetAxis("Mouse Y") * 3f, 20f, 78f);
                }
                if (heldDecoration == null)                              // con una decoración en la mano, la rueda la gira
                    camDist = Mathf.Clamp(camDist - Input.mouseScrollDelta.y * 1.2f, 6f, 18f);

                if (Input.GetMouseButton(2))
                    Pan(-Input.GetAxis("Mouse X") * camDist * 0.05f, -Input.GetAxis("Mouse Y") * camDist * 0.05f);
            }

            if (GUIUtility.keyboardControl != 0) { /* escribiendo en un campo de texto */ }
            float h = (Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow) ? 1f : 0f)
                    - (Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow) ? 1f : 0f);
            float v = (Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.UpArrow) ? 1f : 0f)
                    - (Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.DownArrow) ? 1f : 0f);
            if ((h != 0f || v != 0f) && GUIUtility.keyboardControl == 0) Pan(h * 9f * dt, v * 9f * dt);     // no mover la cámara al escribir un nombre
        }

        void Pan(float right, float forward)
        {
            float r = camYaw * Mathf.Deg2Rad;
            Vector3 fwd = new Vector3(Mathf.Sin(r), 0f, Mathf.Cos(r));
            Vector3 rgt = new Vector3(Mathf.Cos(r), 0f, -Mathf.Sin(r));
            camTarget += rgt * right + fwd * forward;
            camTarget.x = Mathf.Clamp(camTarget.x, topRect.xMin, topRect.xMax);
            camTarget.z = Mathf.Clamp(camTarget.z, topRect.yMin, topRect.yMax);
        }

        void ApplyCamera(float dt)
        {
            float k = dt <= 0f ? 1f : 1f - Mathf.Exp(-12f * dt);
            sYaw = Mathf.LerpAngle(sYaw, camYaw, k);
            sPitch = Mathf.Lerp(sPitch, camPitch, k);
            sDist = Mathf.Lerp(sDist, camDist, k);
            sTarget = Vector3.Lerp(sTarget, camTarget, k);

            Quaternion rot = Quaternion.Euler(sPitch, sYaw, 0f);
            Vector3 fwd = rot * Vector3.forward;
            float d = Mathf.Min(sDist, MaxDistanceInRoom(sTarget, fwd));      // la cámara se acerca si el cuarto no le deja más lugar
            cam.transform.SetPositionAndRotation(sTarget - fwd * d, rot);
        }

        const float RoomMargin = 1.2f;

        /// <summary>
        /// Distancia máxima a la que puede quedar la cámara "detrás" del objetivo (mirando hacia fwd) sin salir de la
        /// habitación: ni atravesar paredes, ni el techo, ni el suelo. Así nunca se ve el cuarto desde afuera.
        /// </summary>
        public static float MaxDistanceInRoom(Vector3 target, Vector3 fwd, float margin = RoomMargin, float minDistance = 2f)
        {
            Vector3 lo = new Vector3(-RoomBuilder.HalfX + margin, margin, -RoomBuilder.HalfZ + margin);
            Vector3 hi = new Vector3(RoomBuilder.HalfX - margin, RoomBuilder.Height - margin, RoomBuilder.HalfZ - margin);
            float best = float.MaxValue;
            for (int i = 0; i < 3; i++)
            {
                float f = fwd[i];
                if (Mathf.Abs(f) < 1e-4f) continue;
                // posición de la cámara en este eje: target - f * d
                float limit = f > 0f ? (target[i] - lo[i]) / f : (hi[i] - target[i]) / -f;
                best = Mathf.Min(best, limit);
            }
            return Mathf.Max(minDistance, best);
        }

        // ---- ficha de la criatura (clic corto): nombre, editar y borrar
        CreatureActor selected;
        string nameAtSelect;
        float pressTime;
        Vector2 pressMouse;

        void Select(CreatureActor a)
        {
            if (selected == a) return;
            Deselect();
            selected = a;
            cardIdle = 0f;
            cardRect = default;
            nameAtSelect = a.Data.Name;
        }

        const float CardTimeout = 5f;                      // segundos sin tocar la ficha antes de cerrarse sola
        float cardIdle;
        Rect cardRect;                                     // en coordenadas de interfaz, para saber si el cursor está encima
        GUIStyle closeStyle;

        /// <summary>Cierra la ficha olvidada y avisa a la criatura elegida que se quede quieta mirando a la cámara.</summary>
        void TickCard(float dt)
        {
            if (selected != null)
            {
                Vector2 mouse = MouseGui();
                bool busy = UiKit.ModalOpen || cardRect.Contains(mouse) ||
                            (GUIUtility.keyboardControl != 0 && Input.anyKeyDown);
                cardIdle = busy ? 0f : cardIdle + dt;
                if (cardIdle >= CardTimeout) { Debug.Log($"[Mesa] ficha de «{selected.Data.Name}» cerrada sola a los {cardIdle:0.0} s"); CloseCard(); }
            }
            foreach (var a in actors)
            {
                if (a == null) continue;
                a.Attentive = a == selected;
                if (!a.Attentive) continue;
                Vector3 from = a.transform.position - cam.transform.position;
                a.AttentionYaw = Mathf.DeltaAngle(CameraYaw, Mathf.Atan2(from.x, from.z) * Mathf.Rad2Deg);
            }
        }

        void CloseCard()
        {
            Deselect();
            GUIUtility.keyboardControl = 0;
        }

        void Deselect()
        {
            selectedDecoration = null;
            if (selected == null) return;
            var a = selected;
            selected = null;
            if (a.Data != null && string.IsNullOrWhiteSpace(a.Data.Name)) a.Data.Name = CreatureStore.DefaultName;
            if (a.Data != null && a.Data.Name != nameAtSelect) SaveNow();
        }

        // ---- archivos .scrapling

        bool filesOpen;
        GUIStyle filesLabel, filesEmpty;
        Vector2 filesScroll;

        class FileEntry { public System.IO.FileInfo Info; public string Name; public Texture2D Thumb; }
        readonly List<FileEntry> files = new List<FileEntry>();

        void SaveFile(CreatureActor a)
        {
            string path = CreatureCode.SaveToFile(a.Data);
            if (path == null) { UiKit.Toast("No se pudo guardar el archivo", 3f); return; }
            if (WebBridge.IsWeb) WebBridge.Download(System.IO.Path.GetFileName(path), System.IO.File.ReadAllBytes(path));
            UiKit.Toast($"«{a.Data.Name}» guardada como {System.IO.Path.GetFileName(path)}", 3.5f);
        }

        void OpenFiles()
        {
            RefreshFiles();
            filesScroll = Vector2.zero;
            filesOpen = true;
        }

        /// <summary>Vuelve a leer la carpeta (nombre y vista previa de cada archivo).</summary>
        void RefreshFiles()
        {
            ClearFileEntries();
            foreach (var f in CreatureCode.ListFiles())
            {
                var e = new FileEntry { Info = f, Name = System.IO.Path.GetFileNameWithoutExtension(f.Name) };
                if (CreatureCode.TryPeekFile(f.FullName, out string creatureName, out byte[] jpg))
                {
                    e.Name = creatureName;
                    if (jpg == null) jpg = ThumbnailFor(f);              // archivo de antes de las vistas previas: se dibuja al abrir
                    if (jpg != null)
                    {
                        var t = new Texture2D(2, 2, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear };
                        if (t.LoadImage(jpg)) e.Thumb = t; else Scenery.Kill(t);
                    }
                }
                files.Add(e);
            }
        }

        // Vistas previas de archivos viejos ya dibujadas (por ruta y fecha), para no leerlos de nuevo cada vez que se abre la lista.
        static readonly Dictionary<string, (long stamp, byte[] jpg)> thumbCache = new Dictionary<string, (long, byte[])>();

        static byte[] ThumbnailFor(System.IO.FileInfo f)
        {
            long stamp = f.LastWriteTimeUtc.Ticks;
            if (thumbCache.TryGetValue(f.FullName, out var hit) && hit.stamp == stamp) return hit.jpg;
            byte[] jpg = CreatureCode.BuildThumbnailFromFile(f.FullName);
            thumbCache[f.FullName] = (stamp, jpg);
            return jpg;
        }

        void ClearFileEntries()
        {
            foreach (var e in files) if (e.Thumb != null) Scenery.Kill(e.Thumb);
            files.Clear();
        }

        // Al volver al juego tras copiar un archivo a la carpeta, la lista se pone al día sola.
        // En la web se guarda al salir del juego: cerrar la pestaña no avisa.
        void OnApplicationFocus(bool focus)
        {
            if (focus && filesOpen) RefreshFiles();
            if (!focus && WebBridge.IsWeb && !menuMode) SaveNow();
        }

        /// <summary>En la web no hay carpeta a la vista: se elige el archivo en el navegador.</summary>
        void PickFile()
        {
            WebBridge.PickFile(CreatureCode.FileExtension, 32 * 1024 * 1024, (fileName, bytes) =>
            {
                if (this == null) return;
                string path = CreatureCode.AddFile(fileName, bytes);
                if (path == null) { UiKit.Toast("No se pudo abrir el archivo", 3f); return; }
                if (!CreatureCode.TryLoadFile(path, out _, out string error))
                {
                    System.IO.File.Delete(path);
                    WebBridge.Flush();
                    UiKit.Toast(error, 3.5f);
                    return;
                }
                ImportFile(path);
            });
        }

        void OpenFolder()
        {
            try
            {
                System.IO.Directory.CreateDirectory(CreatureCode.DefaultFolder);
                Application.OpenURL("file:///" + CreatureCode.DefaultFolder.Replace('\\', '/'));
            }
            catch (System.Exception e) { Debug.LogWarning("[CardboardPets] No se pudo abrir la carpeta: " + e.Message); }
        }

        void ImportFile(string path)
        {
            if (!CreatureCode.TryLoadFile(path, out var data, out string error)) { UiKit.Toast(error, 3.5f); return; }
            CreatureStore.AddExisting(data);
            SpawnActor(data);
            SaveNow();
            CloseFiles();
            UiKit.Toast($"«{data.Name}» llegó a la mesa", 3f);
        }

        void CloseFiles() { filesOpen = false; ClearFileEntries(); }

        void AskDeleteFile(FileEntry f)
        {
            string path = f.Info.FullName, creature = f.Name;
            UiKit.Confirm("Borrar el archivo de «" + creature + "»", "No se puede recuperar. Las criaturas que ya están en la mesa no se tocan.", "Borrar", () =>
            {
                if (!CreatureCode.DeleteFile(path)) { UiKit.Toast("No se pudo borrar el archivo", 3f); return; }
                if (filesOpen) RefreshFiles();
                UiKit.Toast($"Archivo de «{creature}» borrado");
            });
        }

        /// <summary>Lista de los archivos .scrapling con vista previa: se elige uno para traer esa criatura a la mesa.</summary>
        void DrawFilesPanel(Vector2 gs)
        {
            if (!filesOpen) return;
            if (filesLabel == null)
            {
                filesLabel = new GUIStyle(GUI.skin.label) { richText = true, alignment = TextAnchor.MiddleLeft };
                filesEmpty = new GUIStyle(GUI.skin.label) { richText = true, wordWrap = true, alignment = TextAnchor.MiddleCenter };
            }
            const float w = 460f;
            float h = Mathf.Min(430f, gs.y - 120f);
            var r = new Rect((gs.x - w) * 0.5f, Mathf.Max(60f, (gs.y - h) * 0.5f), w, h);
            GUI.Box(r, "Importar una criatura");
            UiKit.AddBlock(r);

            var list = new Rect(r.x + 14f, r.y + 40f, w - 28f, h - 40f - 62f);
            if (files.Count == 0)
            {
                string add = WebBridge.IsWeb ? "o trae los que te manden con <b>Elegir archivo</b>." : "o pon aquí los archivos que te manden (icono de carpeta).";
                GUI.Label(list, "Todavía no hay archivos .scrapling.\nGuarda una criatura con <b>Guardar</b> en su ficha,\n" + add, filesEmpty);
            }
            else
            {
                const float rowH = 68f;
                var content = new Rect(0f, 0f, list.width - 18f, files.Count * rowH);
                filesScroll = GUI.BeginScrollView(list, filesScroll, content);
                for (int i = 0; i < files.Count; i++)
                {
                    var f = files[i];
                    var row = new Rect(0f, i * rowH, content.width, rowH - 6f);
                    var thumb = new Rect(row.x + 2f, row.y + 2f, row.height - 4f, row.height - 4f);
                    GUI.Box(thumb, GUIContent.none, UiTheme.Slot);
                    if (f.Thumb != null) GUI.DrawTexture(new Rect(thumb.x + 2f, thumb.y + 2f, thumb.width - 4f, thumb.height - 4f), f.Thumb, ScaleMode.ScaleToFit);
                    GUI.Label(new Rect(thumb.xMax + 10f, row.y, row.width - thumb.width - 172f, row.height),
                              $"<b>{f.Name}</b>\n<size=11><color=#d8c7a8>{Mathf.Max(1, (int)(f.Info.Length / 1024))} KB · {f.Info.LastWriteTime:dd/MM HH:mm}</color></size>", filesLabel);
                    var import = new Rect(row.xMax - 100f, row.y + (row.height - 36f) * 0.5f, 96f, 36f);
                    if (UiKit.IconButton(new Rect(import.x - 46f, import.y, 40f, 36f), UiIcon.Trash, false, "<b>Borrar</b> este archivo")) AskDeleteFile(f);
                    if (GUI.Button(import, "Importar")) { ImportFile(f.Info.FullName); break; }
                }
                GUI.EndScrollView();
            }

            // Abajo: elegir o abrir la carpeta, y cerrar.
            float by = r.yMax - 50f;
            if (WebBridge.IsWeb) { if (GUI.Button(new Rect(r.x + 14f, by, 150f, 38f), "Elegir archivo")) PickFile(); }
            else if (UiKit.IconButton(new Rect(r.x + 14f, by, 40f, 38f), UiIcon.Folder, false, "<b>Abrir la carpeta</b> de criaturas (para copiar o pegar archivos .scrapling)")) OpenFolder();
            if (GUI.Button(new Rect(r.xMax - 134f, by, 120f, 38f), "Cerrar")) CloseFiles();
            if (Event.current.type == EventType.KeyDown && Event.current.keyCode == KeyCode.Escape && !UiKit.ModalOpen) { CloseFiles(); Event.current.Use(); }
        }

        void TrashCreature(CreatureActor a)
        {
            if (a == null || !actors.Contains(a)) return;
            if (selected == a) selected = null;
            string name = a.Data.Name;
            float depth = Vector3.Distance(cam.transform.position, a.transform.position);
            a.Trash(() => BinWorldTarget(depth));
            UiKit.Toast("«" + name + "» se fue al cesto");
        }

        const float DoubleClickTime = 0.4f, ClickTime = 0.3f;
        Vector2 pressGround;
        CreatureActor lastClicked;
        float lastClickTime;

        /// <summary>Lleva la criatura de vuelta a "Personalizar" para cambiar su pintura, sus accesorios o su nombre.</summary>
        void EditCreature(CreatureActor a)
        {
            Deselect();
            SaveNow();
            EditSession.Begin(a.Data);
            SceneManager.LoadScene(SceneNames.Personalizar);
        }

        void HandleGrab(bool overUi)
        {
            var ray = cam.ScreenPointToRay(Input.mousePosition);

            if (heldBall != null) { HandleBallHeld(ray); return; }
            if (heldDecoration != null) { HandleDecorationHeld(ray); return; }

            if (held == null)
            {
                CreatureActor under = null;
                float underDist = float.MaxValue;
                Physics.SyncTransforms();
                if (!overUi && Physics.Raycast(ray, out RaycastHit hit, 100f, 1 << CreatureActor.CreatureLayer, QueryTriggerInteraction.Collide))
                {
                    under = hit.collider.GetComponentInParent<CreatureActor>();
                    underDist = hit.distance;
                }

                if (under != null && !under.CanBeGrabbed) under = null;               // tendidas o cayendo: no se agarran
                if (under == null) underDist = float.MaxValue;

                // La pelota: si está más cerca que la criatura bajo el cursor, es la que se agarra.
                BallToy ballUnder = null;
                if (!overUi && ball != null && !ball.Held &&
                    Physics.Raycast(ray, out RaycastHit bh, 100f, 1 << BallToy.BallLayer, QueryTriggerInteraction.Ignore) && bh.distance < underDist)
                    ballUnder = ball;
                if (ballUnder != null) under = null;
                if (ball != null) ball.Hovered = ballUnder != null;

                // Una decoración por delante de la criatura o la pelota se lleva el clic.
                DecorationActor decorationUnder = null;
                if (!overUi)
                {
                    float limit = ballUnder != null ? Vector3.Distance(ray.origin, ball.transform.position) : underDist;
                    decorationUnder = DecorationUnder(ray, limit);
                    if (decorationUnder != null)
                    {
                        under = null;
                        ballUnder = null;
                        if (ball != null) ball.Hovered = false;
                    }
                }
                foreach (var d in decorations) d.Hovered = d == decorationUnder;

                // El interruptor del fondo de la mesa: solo si no hay nada más debajo del cursor.
                bool overSwitch = !overUi && under == null && ballUnder == null && decorationUnder == null && lighting != null && lighting.RaySwitch(ray);
                hoverSwitch = overSwitch;
                if (lighting != null) lighting.SetSwitchHover(overSwitch);

                foreach (var a in actors) if (a != null) a.Hovered = a == under;
                CursorOverCreature = under != null || ballUnder != null || decorationUnder != null || overSwitch;

                if (Input.GetKeyDown(KeyCode.Escape)) Deselect();
                // Un clic en el vacío cierra la ficha y suelta el foco de los campos de texto.
                if (!overUi && under == null && Input.GetMouseButtonDown(0)) { Deselect(); GUIUtility.keyboardControl = 0; }

                if (decorationUnder != null && Input.GetMouseButtonDown(0)) { PressDecoration(decorationUnder, ray); return; }

                if (ballUnder != null && Input.GetMouseButtonDown(0))
                {
                    heldBall = ballUnder;
                    heldBall.Grab();
                    return;
                }

                // Luz: clic en el interruptor o la tecla L.
                bool typingNow = GUIUtility.keyboardControl != 0;
                if (lighting != null && ((overSwitch && Input.GetMouseButtonDown(0)) || (!typingNow && Input.GetKeyDown(KeyCode.L))))
                {
                    lighting.Toggle();
                    UiKit.Toast(lighting.LampOn ? "Luz encendida" : "Luz apagada", 1.4f);
                    return;
                }

                // N: salta entre día y noche (para probar la sala a cualquier hora).
                if (lighting != null && !WebBridge.IsWeb && !typingNow && Input.GetKeyDown(KeyCode.N))
                    UiKit.Toast(lighting.JumpDayNight() ? "Noche (hora a mano: 23:00)" : "Día (hora a mano: 13:00)", 1.8f);

                // Editar: doble click sobre la criatura, o la tecla E mientras se la señala.
                bool typing = GUIUtility.keyboardControl != 0;
                if (!typing && Input.GetKeyDown(KeyCode.E) && (under != null || selected != null)) { EditCreature(under != null ? under : selected); return; }
                if (!typing && Input.GetKeyDown(KeyCode.E) && (decorationUnder != null || selectedDecoration != null))
                { EditDecoration(decorationUnder != null ? decorationUnder : selectedDecoration); return; }
                if (under != null && Input.GetMouseButtonDown(0))
                {
                    if (under == lastClicked && Time.unscaledTime - lastClickTime < DoubleClickTime) { EditCreature(under); return; }
                    lastClicked = under;
                    lastClickTime = Time.unscaledTime;
                    pressTime = Time.unscaledTime;
                    pressMouse = Input.mousePosition;
                    pressGround = under.Ground;
                    Deselect();
                    held = under;
                    held.Hovered = false;
                    StartDrag(held, ray);
                    held.Grab(holdLift);
                }
                return;
            }

            CursorOverCreature = true;

            // E con la criatura en la mano: la suelta donde está y la edita.
            if (Input.GetKeyDown(KeyCode.E) && GUIUtility.keyboardControl == 0) { var a = held; held = null; a.Drop(); EditCreature(a); return; }

            // ¿El cursor está sobre el cesto de la pantalla (abajo a la derecha)?
            bool overTrash = CursorOverBin();

            if (Input.GetMouseButton(0))
            {
                // El punto por el que se la agarró sigue al cursor: no pega ningún salto, sea cual sea su forma o el zoom.
                // Mientras todavía puede ser un clic (corto y sin mover el ratón) no se corre de su lugar.
                bool maybeClick = Time.unscaledTime - pressTime < ClickTime && Vector2.Distance(Input.mousePosition, pressMouse) < 8f;
                DragHeld(held, ray, !maybeClick);
            }
            else
            {
                Vector2 at = held.Ground;
                if (overTrash)
                {
                    // Se tira: vuela hacia el cesto (siguiendo su posición en pantalla), cae dentro y se borra.
                    float depth = Vector3.Distance(cam.transform.position, held.transform.position);
                    held.Trash(() => BinWorldTarget(depth));
                }
                else if (topRect.Contains(at))
                {
                    held.Drop();
                    // Un clic corto sin mover el mouse no es arrastrar: abre la ficha de la criatura.
                    bool wasClick = Time.unscaledTime - pressTime < ClickTime && Vector2.Distance(Input.mousePosition, pressMouse) < 8f;
                    if (wasClick) Select(held);
                }
                else
                {
                    // Soltada fuera de la mesa: pasa a ser un cuerpo rígido de cartón. Cae al suelo, rebota lo que rebotaría
                    // una pieza de verdad y queda tendida; luego reaparece en la mesa en esa misma pose.
                    held.FallToFloor(RoomRect);
                }
                held = null;
            }
        }

        // ------------------------------------------------------------------ Juguetes

        /// <summary>La pelota está sobre la mesa (no en el aire fuera de ella ni en el suelo) y nadie la tiene en la mano.</summary>
        bool BallOnTable => ball != null && !ball.Held && ball.Body.position.y > SurfaceY - 0.5f && topRect.Contains(ball.Ground);

        Vector3 RandomBallSpot()
        {
            Rect r = MatRect;
            return new Vector3(Random.Range(r.xMin + 1.5f, r.xMax - 1.5f), SurfaceY + 1.6f, Random.Range(r.yMin + 1.5f, r.yMax - 1.5f));
        }

        /// <summary>Herramienta de pruebas: saca la pelota y la dispara contra la primera criatura (para las capturas de la interfaz).</summary>
        public void DebugBallShot()
        {
            SpawnBall(false);
            if (actors.Count == 0 || actors[0] == null) return;
            Vector2 t = actors[0].Ground;
            ball.PlaceAt(new Vector3(t.x - 3.5f, SurfaceY + BallToy.Radius + 0.05f, t.y));
            ball.Body.linearVelocity = new Vector3(9.5f, 0f, 0f);
        }

        /// <summary>Herramienta de pruebas: pone la cámara de golpe (para las capturas): inclinación, giro, distancia y altura a la que mira.</summary>
        public void DebugCamera(float pitch, float yaw, float dist, float targetY)
        {
            camPitch = pitch; camYaw = yaw; camDist = dist;
            camTarget = new Vector3(0f, targetY, 0f);
            sPitch = pitch; sYaw = yaw; sDist = dist; sTarget = camTarget;
            ApplyCamera(0f);
        }

        /// <summary>Herramienta de pruebas: pone la cámara mirando a un punto cualquiera (para ver de cerca el interruptor).</summary>
        public void DebugCameraAt(float pitch, float yaw, float dist, float tx, float ty, float tz)
        {
            camPitch = pitch; camYaw = yaw; camDist = dist;
            camTarget = new Vector3(tx, ty, tz);
            sPitch = pitch; sYaw = yaw; sDist = dist; sTarget = camTarget;
            ApplyCamera(0f);
        }

        /// <summary>Herramienta de pruebas: ¿el interruptor está bajo este punto de la pantalla (en píxeles de la ventana)? Escribe el resultado en el registro.</summary>
        public void DebugPick(float x, float y)
        {
            var ray = cam.ScreenPointToRay(new Vector3(x, y, 0f));
            Debug.Log($"[Pick] pantalla ({x:0},{y:0}) -> interruptor: {(lighting != null && lighting.RaySwitch(ray))}");
        }

        /// <summary>Herramienta de pruebas: la primera criatura embiste a la segunda (para las capturas).</summary>
        public void DebugCharge()
        {
            if (actors.Count < 2) return;
            actors[0].Ground = new Vector2(-3f, 0f);
            actors[1].Ground = new Vector2(1.5f, 0f);
            actors[0].BeginCharge(actors[1]);
        }

        void SpawnBall(bool announce)
        {
            if (ball != null) return;
            Vector3 at = RandomBallSpot();
            ball = BallToy.Create(transform, at);
            if (!menuMode) PlayerPrefs.SetInt(BallPref, 1);
            if (announce) { SmokePuff.Spawn(at, 0.8f); UiKit.Toast("Hay una pelota en la mesa"); }
        }

        void RemoveBall(bool announce)
        {
            if (ball == null) return;
            if (announce) SmokePuff.Spawn(ball.transform.position, 0.8f);
            if (heldBall == ball) heldBall = null;
            Destroy(ball.gameObject);
            ball = null;
            if (!menuMode) PlayerPrefs.SetInt(BallPref, 0);
        }

        /// <summary>Cayó al suelo y quedó quieta: vuelve a la mesa con un puf.</summary>
        void RespawnBall()
        {
            SmokePuff.Spawn(ball.transform.position + Vector3.up * 0.2f, 0.7f);
            Vector3 at = RandomBallSpot();
            ball.PlaceAt(at);
            SmokePuff.Spawn(at, 0.7f);
        }

        void HandleBallHeld(Ray ray)
        {
            CursorOverCreature = true;
            if (Input.GetMouseButton(0))
            {
                var plane = new Plane(Vector3.up, new Vector3(0f, SurfaceY + holdLift * 0.6f, 0f));
                if (plane.Raycast(ray, out float enter))
                {
                    Vector3 p = ray.GetPoint(enter);
                    Rect room = RoomRect;
                    p.x = Mathf.Clamp(p.x, room.xMin, room.xMax);
                    p.z = Mathf.Clamp(p.z, room.yMin, room.yMax);
                    heldBall.HoldAt(p, Time.deltaTime);
                }
                return;
            }
            if (CursorOverBin()) { RemoveBall(true); UiKit.Toast("Pelota guardada"); }       // sobre el cesto: se guarda
            else heldBall.Release();
            heldBall = null;
        }

        /// <summary>La pelota con las criaturas: patadas, golpes y a veces se animan a jugar.</summary>
        void TickToys(float dt)
        {
            if (ball == null) return;
            if (heldBall == null && ball.Stranded(dt, SurfaceY)) RespawnBall();
            if (ball.Held) return;

            Physics.SyncTransforms();
            bool onTable = BallOnTable;
            foreach (var a in actors)
            {
                if (a == null) continue;
                if (a.KickReady) { a.KickReady = false; DoKick(a); }

                var contact = BallToy.ResolveContact(ball, a, RoomRect);
                if (contact == BallToy.Contact.Knock)
                {
                    Debug.Log($"[Toys] la pelota derribó a «{a.Data.Name}»");
                    SmokePuff.Spawn(Vector3.Lerp(ball.Body.position, a.transform.position + Vector3.up * 0.4f, 0.5f), 0.6f);
                }

                // Una criatura que está al lado de la pelota, a veces la patea.
                if (onTable && a.CanKick && Vector2.Distance(a.Ground, ball.Ground) < a.HalfWidth + BallToy.Radius + 0.55f && Random.value < 1.4f * a.Character.KickRate * dt)
                    a.BeginKick(ball.Ground);
            }
        }

        // ------------------------------------------------------------------ Dormir

        /// <summary>Probabilidad por segundo de que una criatura quieta se duerma (así no caen todas a la vez: tardan unos 4 s en promedio).</summary>
        const float SleepChancePerSecond = 0.25f;

        /// <summary>De noche con el foco de la mesa apagado las criaturas se duermen; con el foco prendido (o de día) se despiertan.</summary>
        public bool SleepTime => lighting != null && lighting.IsDark && !lighting.LampOn;

        void TickSleep(float dt)
        {
            bool sleepTime = SleepTime;
            foreach (var a in actors)
            {
                if (a == null) continue;
                if (sleepTime)
                {
                    if (a.Napping) a.EndNapTimer();                       // anocheció durante la siesta: sigue de largo
                    if (a.CanFallAsleep && Random.value < SleepChancePerSecond * a.Character.SleepRate * dt) a.FallAsleep();
                }
                else if (a.Asleep && !a.Napping && !a.WakePending) a.WakeUp(Random.Range(0.1f, 1.4f));        // despiertan de a una, no todas juntas
                else if (a.Character.Kind == Personality.Sleepy && a.CanFallAsleep && Random.value < NapsPerSecond * dt)
                    a.Nap(Random.Range(9f, 18f));
            }
        }

        /// <summary>Probabilidad por segundo de que una dormilona quieta se eche una siesta de día (una cada 40 s, más o menos).</summary>
        const float NapsPerSecond = 0.025f;

        /// <summary>Herramienta de pruebas: agarra a la primera criatura dormida y la despierta de golpe (para ver el susto).</summary>
        public void DebugStartle()
        {
            if (actors.Count == 0 || actors[0] == null) return;
            var a = actors[0];
            a.Ground = new Vector2(0f, 0f);
            a.FallAsleep();
            a.Grab(holdLift);
            a.WakeUp();
        }

        /// <summary>Herramientas de pruebas: la lista de archivos y el pedido de borrar el primero (para las capturas).</summary>
        public void DebugFiles() { OpenFiles(); }
        public void DebugDeleteFile() { if (files.Count > 0) AskDeleteFile(files[0]); }

        /// <summary>Herramienta de pruebas: abre la ficha de la primera criatura (para las capturas).</summary>
        public void DebugSelect() { if (actors.Count > 0 && actors[0] != null) Select(actors[0]); }

        /// <summary>Herramienta de pruebas: manda a dormir a todas las criaturas de golpe (para las capturas).</summary>
        public void DebugSleepAll()
        {
            foreach (var a in actors) if (a != null && a.CanFallAsleep) a.FallAsleep();
        }

        // ------------------------------------------------------------------ Comportamientos entre criaturas

        /// <summary>Probabilidad por segundo de que una criatura quieta se anime a hacer algo con otra.</summary>
        const float BehaviorChancePerSecond = 0.1f;
        float BehaviorChance => BehaviorChancePerSecond * (menuMode ? 2.5f : 1f);      // de fondo del menú pasan más cosas

        /// <summary>
        /// De vez en cuando una criatura que está quieta se lanza contra otra (la derriba como la pelota) o va a visitarla y le
        /// da saltitos al lado. También atiende el choque de las embestidas en curso.
        /// </summary>
        void TickBehaviors(float dt)
        {
            foreach (var a in actors)
            {
                if (a == null) continue;

                if (a.ChargeImpact) { a.ChargeImpact = false; ResolveCharge(a); continue; }
                if (!a.CanStartBehavior || Random.value >= BehaviorChance * a.Character.BehaviorRate * dt) continue;

                // Con quién: otra criatura de pie, ni muy pegada ni muy lejos.
                var others = new List<CreatureActor>();
                foreach (var o in actors)
                    if (o != null && o != a && !o.Attentive && (o.CurrentMode == CreatureActor.Mode.Idle || o.CurrentMode == CreatureActor.Mode.Hopping))
                    {
                        float d = Vector2.Distance(o.Ground, a.Ground);
                        if (d > 2f && d < 9f) others.Add(o);
                    }
                if (others.Count == 0) continue;

                var target = others[Random.Range(0, others.Count)];
                if (Random.value < a.Character.ChargeShare) a.BeginCharge(target); else a.BeginVisit(target);
            }
        }

        /// <summary>El choque de una embestida: si el otro sigue ahí, sale despedido como cuando lo golpea la pelota.</summary>
        void ResolveCharge(CreatureActor attacker)
        {
            var t = attacker.ChargeTarget;
            if (t == null || !t.IsStanding || t.Attentive || t.HitImmunity > 0f) return;
            if (Vector2.Distance(attacker.Ground, t.Ground) > attacker.HalfWidth + t.HalfWidth + 0.35f) return;      // falló: el otro se movió

            Vector2 dir = t.Ground - attacker.Ground;
            dir = dir.sqrMagnitude > 1e-4f ? dir.normalized : Vector2.right;
            t.Knock(new Vector3(dir.x, 0f, dir.y) * Random.Range(6.5f, 9f), RoomRect);
            t.HitImmunity = 0.5f;
            SmokePuff.Spawn(Vector3.Lerp(attacker.transform.position, t.transform.position, 0.5f) + Vector3.up * 0.4f, 0.6f);
            Debug.Log($"[Mesa] «{attacker.Data.Name}» embistió a «{t.Data.Name}»");
        }

        /// <summary>El golpe de pie: hacia otra criatura (para tirársela) o hacia un punto cualquiera del tapete.</summary>
        void DoKick(CreatureActor kicker)
        {
            if (!BallOnTable) return;
            Vector2 from = ball.Ground, target;
            bool aimed = false;
            var targets = new List<CreatureActor>();
            foreach (var o in actors)
                if (o != null && o != kicker && o.IsStanding && !o.Attentive && Vector2.Distance(o.Ground, from) > 2.5f) targets.Add(o);

            if (targets.Count > 0 && Random.value < kicker.Character.AimAtOthers)
            {
                target = targets[Random.Range(0, targets.Count)].Ground + Random.insideUnitCircle * 0.3f;
                aimed = true;                                  // se la tira a otra criatura: más fuerte, para que llegue con ganas
            }
            else
            {
                Rect r = MatRect;
                target = new Vector2(Random.Range(r.xMin + 1.5f, r.xMax - 1.5f), Random.Range(r.yMin + 1.5f, r.yMax - 1.5f));
            }
            Vector2 d = target - from;
            float dist = d.magnitude;
            Vector2 dir = Quaternion.Euler(0f, 0f, Random.Range(-9f, 9f)) * (dist > 0.01f ? d / dist : Vector2.right);
            ball.Kick(dir, Mathf.Clamp(aimed ? BallToy.AimedSpeedFor(dist) : BallToy.KickSpeedFor(dist), 3f, 12f));
        }

        /// <summary>Qué parte de la altura de la cámara puede ocupar, como mucho, el punto por el que se sostiene a una criatura.</summary>
        const float HoldUnderCamera = 0.6f;
        const float MinHoldLift = 0.3f;
        float grabHeight;          // a qué altura de la criatura se la agarró
        Vector2 grabOffset;        // desde ese punto hasta sus pies

        /// <summary>Anota por dónde se agarra a la criatura: el punto de ella que está bajo el cursor.</summary>
        void StartDrag(CreatureActor who, Ray ray)
        {
            // Plano vertical de frente a la cámara que pasa por la criatura.
            Vector3 feet = new Vector3(who.Ground.x, SurfaceY, who.Ground.y);
            var plane = new Plane(Vector3.ProjectOnPlane(cam.transform.forward, Vector3.up).normalized, feet);
            Vector3 p = plane.Raycast(ray, out float enter) ? ray.GetPoint(enter) : feet;
            grabHeight = Mathf.Clamp(p.y - SurfaceY, 0f, who.TopHeight);
            grabOffset = who.Ground - new Vector2(p.x, p.z);
        }

        /// <summary>
        /// Lleva a la criatura sostenida de modo que el punto por el que se la agarró siga bajo el cursor. Se la levanta holdLift,
        /// o menos si con mucho zoom eso la dejaba a la altura de la cámara. follow = false la deja donde estaba (todavía puede
        /// ser un clic).
        /// </summary>
        void DragHeld(CreatureActor who, Ray ray, bool follow = true)
        {
            float camHeight = cam.transform.position.y - SurfaceY;
            float lift = Mathf.Clamp(camHeight * HoldUnderCamera - grabHeight, MinHoldLift, holdLift);
            who.SetHeldLift(lift);
            if (!follow) { who.SetHeldTarget(pressGround); return; }

            var plane = new Plane(Vector3.up, new Vector3(0f, SurfaceY + Mathf.Min(lift + grabHeight, camHeight * 0.8f), 0f));
            if (!plane.Raycast(ray, out float enter)) return;                   // sin cruce se queda donde estaba
            Vector3 p = ray.GetPoint(enter);
            Rect room = RoomRect;
            Vector2 at = new Vector2(p.x, p.z) + grabOffset;
            who.SetHeldTarget(new Vector2(Mathf.Clamp(at.x, room.xMin + 0.5f, room.xMax - 0.5f), Mathf.Clamp(at.y, room.yMin + 0.5f, room.yMax - 0.5f)));
        }

        Vector3? debugPointer;
        CreatureActor debugHeld;

        /// <summary>Herramienta de pruebas: agarra a la primera criatura por un costado y mueve el cursor (dx, dy) píxeles.</summary>
        public void DebugHold(float dx, float dy)
        {
            if (actors.Count == 0 || actors[0] == null) return;
            debugHeld = actors[0];
            debugHeld.Ground = Vector2.zero;
            Vector3 side = Vector3.ProjectOnPlane(cam.transform.right, Vector3.up).normalized;
            Vector3 sp = cam.WorldToScreenPoint(new Vector3(0f, SurfaceY + 0.8f, 0f) - side * 0.5f);
            StartDrag(debugHeld, cam.ScreenPointToRay(sp));
            debugHeld.Grab(holdLift);
            debugPointer = sp + new Vector3(dx, dy, 0f);
        }

        /// <summary>Herramienta de pruebas: anota a cuántos píxeles del cursor de prueba quedó el punto agarrado.</summary>
        public void DebugHeldReport()
        {
            if (debugPointer == null || debugHeld == null) return;
            Vector2 at = debugHeld.Ground - grabOffset;
            Vector3 sp = cam.WorldToScreenPoint(new Vector3(at.x, SurfaceY + debugHeld.Lift + grabHeight, at.y));
            Debug.Log($"[Agarre] cursor ({debugPointer.Value.x:0}, {debugPointer.Value.y:0}) · punto agarrado ({sp.x:0}, {sp.y:0}) · cámara a {cam.transform.position.y - SurfaceY:0.00} de alto");
        }

        // ------------------------------------------------------------------ UI

        /// <summary>Nombre flotante sobre la criatura señalada, con fundido suave.</summary>
        void DrawNameTags(float s)
        {
            if (Event.current.type != EventType.Repaint) return;
            var style = UiTheme.Tag;
            Color prev = GUI.color;
            foreach (var a in actors)
            {
                if (a == null || a.NameAlpha <= 0.01f) continue;
                Vector3 sp = cam.WorldToScreenPoint(a.NameAnchor);
                if (sp.z <= 0f) continue;

                float t = a.NameAlpha * a.NameAlpha * (3f - 2f * a.NameAlpha);          // suavizado
                Vector2 size = style.CalcSize(new GUIContent(a.Data.Name));
                size.y += 6f;
                float x = sp.x / s;
                float y = (Screen.height - sp.y) / s - size.y + (1f - t) * 10f;          // sube al aparecer
                GUI.color = new Color(1f, 1f, 1f, t);
                GUI.Label(new Rect(x - size.x * 0.5f, y, size.x, size.y), a.Data.Name, style);
            }
            GUI.color = prev;
        }

        void OnGUI()
        {
            if (menuMode) return;                                   // la interfaz del menú la dibuja MainMenuController
            float s = GuiScale();
            GUI.matrix = Matrix4x4.Scale(new Vector3(s, s, 1f));
            UiKit.BeginUi();
            Vector2 gs = GuiSize();
            DrawNameTags(s);

            // Si la criatura de la ficha ya no está (cayó, se borró...), se cierra.
            if (selected != null && (selected.IsGone || !actors.Contains(selected) || !selected.CanBeGrabbed)) selected = null;

            UiKit.Hint(hoverSwitch && held == null && heldBall == null ? "<b>Clic</b> para encender o apagar la luz de la mesa  <b>[L]</b>"
                     : heldDecoration != null ? "Suéltala donde quieras · <b>Rueda</b> o <b>Q / R</b> para girarla · arrástrala al cesto para borrarla"
                     : selectedDecoration != null ? "<b>Esc</b> cerrar la ficha · <b>E</b> pintarla · arrástrala para moverla"
                     : heldBall != null ? "Suelta la pelota · muévela rápido y suéltala para <b>tirarla</b> · sobre el cesto se guarda"
                     : held != null ? "Suéltala sobre la mesa · fuera de la mesa cae al suelo · arrástrala al cesto para borrarla"
                     : selected != null ? "<b>Esc</b> cerrar la ficha · <b>E</b> editar · escribe arriba para cambiar el nombre"
                     : "<b>Clic</b> agarrar y mover · <b>Doble clic</b> o <b>E</b> editar · <b>Clic der</b> rotar la vista · <b>Clic central</b> o <b>WASD</b> desplazar · <b>Rueda</b> zoom");

            float extra = showTests ? 68f + (RoomLighting.Mode == RoomLighting.TimeMode.Manual ? 78f : 0f) : 0f;
            // Con la interfaz agrandada puede no entrar entero: el panel se corta antes de la barra de ayuda y se desliza.
            panelRect = new Rect(10, 52, 250, Mathf.Min((WebBridge.IsWeb ? 386f : 424f) + extra, gs.y - 52f - 56f));
            UiTheme.BeginPanel(ref panelRect, "Sala de estar");

            GUILayout.Label($"Criaturas en la mesa: {actors.Count}");
            GUILayout.Label(SaveSystem.HasSaved ? $"<color=#bfe3a8>Guardado automático · {SaveSystem.LastSaved:HH:mm:ss}</color>"
                                                 : "<color=#d8c7a8>Guardado automático activado</color>");

            panelScroll = GUILayout.BeginScrollView(panelScroll, GUIStyle.none, GUI.skin.verticalScrollbar);
            GUILayout.Label("Crear", UiTheme.Heading);
            // Hacer una criatura nueva en el taller (parte de un cartón limpio).
            if (GUILayout.Button("+  Nueva criatura", GUILayout.Height(34))) { SaveNow(); DecorationDraft.Active = false; ShapeStore.Clear(); SceneManager.LoadScene(SceneNames.Recorte); }
            if (GUILayout.Button("+  Nueva decoración", GUILayout.Height(34))) NewDecoration();
            if (Event.current.type == EventType.Repaint && GUILayoutUtility.GetLastRect().Contains(Event.current.mousePosition))
                UiKit.Hint("En cruz (un pino, un hongo) o con base redonda (un cartel, un farol)");
            if (GUILayout.Button("Importar criatura")) OpenFiles();
            if (Event.current.type == EventType.Repaint && GUILayoutUtility.GetLastRect().Contains(Event.current.mousePosition))
                UiKit.Hint("Trae a la mesa una criatura guardada como archivo <b>.scrapling</b>");

            GUILayout.Label("Sala", UiTheme.Heading);
            if (lighting != null && GUILayout.Button(lighting.LampOn ? "Luz de la mesa: encendida  [L]" : "Luz de la mesa: apagada  [L]"))
            {
                lighting.Toggle();
                UiKit.Toast(lighting.LampOn ? "Luz encendida" : "Luz apagada", 1.4f);
            }
            if (Event.current.type == EventType.Repaint && GUILayoutUtility.GetLastRect().Contains(Event.current.mousePosition))
                UiKit.Hint("Prende o apaga el foco de la mesa (también con el interruptor del fondo de la mesa, o la tecla <b>L</b>)");
            if (GUILayout.Button(ball == null ? "Sacar la pelota" : "Guardar la pelota"))
            {
                if (ball == null) SpawnBall(true); else { RemoveBall(true); UiKit.Toast("Pelota guardada"); }
            }

            if (!WebBridge.IsWeb)                                              // lo de probar no va en la versión para jugar en la web
            {
                GUILayout.Space(10);
                if (GUILayout.Button(showTests ? "▼  Pruebas" : "►  Pruebas")) toggleTests = true;
                if (Event.current.type == EventType.Repaint && GUILayoutUtility.GetLastRect().Contains(Event.current.mousePosition))
                    UiKit.Hint("La hora del día y una criatura de muestra, para probar cosas");
                if (showTests) DrawTestControls();
            }
            GUILayout.EndScrollView();                                     // ocupa lo que sobra: "Vaciar" queda abajo

            var tint = GUI.backgroundColor;
            GUI.backgroundColor = new Color(1f, 0.55f, 0.48f);             // aparte y en rojizo: borra cosas
            if (GUILayout.Button("Vaciar mesa"))
                UiKit.Confirm("Vaciar la mesa", "Se borran todas las criaturas de la mesa. No se puede deshacer.", "Vaciar", () => { ClearTable(); UiKit.Toast("Mesa vaciada"); });
            GUI.backgroundColor = tint;
            GUILayout.EndArea();

            // Se pliega al terminar de dibujar: cambiar los controles a mitad de un evento descuadra el diseño de IMGUI.
            if (toggleTests && Event.current.type == EventType.Repaint) { showTests = !showTests; toggleTests = false; }

            DrawCreatureCard(gs, s);
            DrawDecorationCard(gs, s);
            DrawFilesPanel(gs);

            int step = UiKit.Stepper(gs.x, UiKit.StepTable);
            if (step >= 0)
            {
                SaveNow();
                DecorationDraft.Active = false;
                if (step == UiKit.StepCreate) ShapeStore.Clear();               // desde la mesa, "Crear" empieza un cartón limpio
                SceneManager.LoadScene(UiKit.SceneForStep(step));
            }
            UiKit.ScaleButtons(gs.x);

            // Cesto de basura en la esquina inferior derecha de la pantalla.
            bin.Draw(gs.x, gs.y);

            UiKit.EndUi();

            // El cursor se dibuja el último para quedar sobre todo.
            cursor.Draw(CursorOverCreature && held == null && heldDecoration == null, held != null || heldDecoration != null);
        }

        static bool showTests;                                      // "Pruebas" abierto o plegado (dura mientras se juega)
        bool toggleTests;
        Vector2 panelScroll;

        /// <summary>Lo que solo sirve para probar: elegir la hora y sumar una criatura de muestra.</summary>
        void DrawTestControls()
        {
            if (lighting != null && GUILayout.Button($"Hora: {RoomLighting.ModeLabel(RoomLighting.Mode)} ({RoomLighting.HourText(lighting.Hour)})"))
            {
                var m = lighting.NextMode();
                UiKit.Toast("Hora del día: " + RoomLighting.ModeLabel(m), 2f);
            }
            if (Event.current.type == EventType.Repaint && GUILayoutUtility.GetLastRect().Contains(Event.current.mousePosition))
                UiKit.Hint("<b>Real</b>: sigue la hora de tu reloj · <b>Rápida</b>: un día cada 4 minutos · <b>A mano</b>: tú eliges la hora · <b>[N]</b> salta entre día y noche");
            if (RoomLighting.Mode == RoomLighting.TimeMode.Manual)
            {
                float hour = RoomLighting.ManualHour;
                float newHour = UiTheme.LabeledSlider("Hora", hour, 0f, 24f, RoomLighting.HourText(hour), 48f);
                if (!Mathf.Approximately(newHour, hour)) lighting.SetManualHour(newHour);
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("Día")) lighting.SetManualHour(13f);
                if (GUILayout.Button("Atardecer")) lighting.SetManualHour(19.5f);
                if (GUILayout.Button("Noche")) lighting.SetManualHour(23f);
                GUILayout.EndHorizontal();
            }
            if (GUILayout.Button("Agregar criatura de prueba")) AddTestCreature();
        }

        /// <summary>Ficha junto a la criatura elegida con un clic: su nombre (editable), Editar y Borrar.</summary>
        void DrawCreatureCard(Vector2 gs, float s)
        {
            if (selected == null) return;
            Vector3 sp = cam.WorldToScreenPoint(selected.CardAnchor);
            if (sp.z <= 0f) return;
            Vector2 anchor = new Vector2(sp.x / s, (Screen.height - sp.y) / s);

            const float w = 252f, h = 134f;
            var r = new Rect(Mathf.Clamp(anchor.x - w * 0.5f, 10f, Mathf.Max(10f, gs.x - w - 10f)),
                             Mathf.Clamp(anchor.y - h - 20f, 50f, Mathf.Max(50f, gs.y - h - 70f)), w, h);
            GUI.Box(r, GUIContent.none);
            UiKit.AddBlock(r);
            cardRect = r;

            // La X de la esquina (también se cierra con Esc, con un clic fuera o sola a los pocos segundos).
            if (closeStyle == null) closeStyle = new GUIStyle(GUI.skin.button) { padding = new RectOffset(0, 0, 0, 0), fontSize = 13, fontStyle = FontStyle.Bold };
            var close = new Rect(r.xMax - 30f, r.y + 6f, 24f, 24f);
            if (GUI.Button(close, "X", closeStyle)) { CloseCard(); return; }
            if (close.Contains(Event.current.mousePosition)) UiKit.Hint("Cerrar la ficha");

            var nameRect = new Rect(r.x + 12f, r.y + 12f, w - 48f, 34f);
            selected.Data.Name = UiTheme.NameField(nameRect, selected.Data.Name, WebBridge.Safe("Ponle un nombre…"), 20, "cardName");
            if (nameRect.Contains(Event.current.mousePosition)) UiKit.Hint("Escribe para cambiar el nombre");

            // Su personalidad (se cambia al editarla).
            var traitRect = new Rect(r.x + 12f, r.y + 51f, w - 24f, 22f);
            GUI.Label(traitRect, WebBridge.Safe(selected.Character.Name), UiTheme.Centered);
            if (traitRect.Contains(Event.current.mousePosition))
                UiKit.Hint(WebBridge.Safe($"<b>{selected.Character.Name}</b>: {selected.Character.Habits}. Se cambia al editarla."));

            // Tres iconos: editar, guardar y borrar (la ayuda de cada uno sale en la barra de abajo).
            float bw = (w - 24f - 12f) / 3f;
            var edit = new Rect(r.x + 12f, r.y + 80f, bw, 40f);
            var keep = new Rect(edit.xMax + 6f, edit.y, bw, 40f);
            var del = new Rect(keep.xMax + 6f, edit.y, bw, 40f);
            if (UiKit.IconButton(edit, UiIcon.Pencil, false, "<b>Editar</b>: pintura, accesorios, nombre y personalidad (o doble clic)", "E")) EditCreature(selected);
            if (UiKit.IconButton(keep, UiIcon.Save, false, WebBridge.IsWeb ? "<b>Guardar</b>: descarga el archivo <b>.scrapling</b> para respaldarla o mandarla"
                                                                             : "<b>Guardar</b>: crea el archivo <b>.scrapling</b> de la criatura para respaldarla o mandarla")) SaveFile(selected);
            if (UiKit.IconButton(del, UiIcon.Trash, false, "<b>Borrar</b>: se va al cesto y no se puede recuperar"))
            {
                var target = selected;
                UiKit.Confirm("Borrar a «" + target.Data.Name + "»", "Se va al cesto y no se puede recuperar.", "Borrar", () => TrashCreature(target));
            }
        }
    }
}
