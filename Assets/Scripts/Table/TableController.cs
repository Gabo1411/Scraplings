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
    public class TableController : MonoBehaviour, ITableContext
    {
        [Header("Mesa")]
        // No serializados: así un cambio de tamaño aquí no queda tapado por valores viejos guardados en la escena.
        [System.NonSerialized] public Vector2 tableSize = new Vector2(16.5f, 11.2f);
        [System.NonSerialized] public Vector2 matSize = new Vector2(14.8f, 9.8f);
        public float tableHeight = 2f;

        [Header("Criaturas")]
        public float creatureScale = 0.5f;
        public float holdLift = 1.4f;

        const float MatThickness = 0.06f;

        public float SurfaceY => tableHeight + MatThickness;
        public Rect MatRect { get; private set; }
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
            RoomBuilder.Build(transform, FindFirstObjectByType<Light>());
            bin = new TrashBin();
            bin.ExcludeFromSceneLights(cam);                       // la luz de la sala no toca al cesto (y al revés)

            // Físicas: colliders de suelo, paredes y mesa (la gravedad la aplica cada criatura; ver CreatureActor.ApplyGravity).
            PhysicsWorld.Build(transform, tableSize, tableHeight, SurfaceY);

            cursor = new GameCursor();
            cursor.Hide();

            plainMat = CardboardTextures.LitMaterial(CardboardTextures.CreateFace(512, 11));
            edgeMat = CardboardTextures.LitMaterial(CardboardTextures.CreateEdge());

            BuildTable();

            camTarget = sTarget = new Vector3(0f, tableHeight, 0f);
            sYaw = camYaw = 0f;

            foreach (var data in CreatureStore.All) SpawnActor(data);
            ApplyCamera(0f);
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
            actors.Add(actor);
            actor.SpawnAt(pos, arrived);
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
                Vector2 g = a.IsDownOrAway ? Vector2.zero : a.Ground;
                a.Data.Position = new Vector3(g.x, 0f, g.y);
            }
        }

        void OnDestroy()
        {
            // Lo que estaba cayendo al cesto ya está descartado: no debe volver en la próxima partida.
            foreach (var a in actors)
                if (a != null && a.CurrentMode == CreatureActor.Mode.Trashed) CreatureStore.Remove(a.Data);
            SavePositions();
            SaveSystem.Save();
            if (cursor != null) cursor.Destroy();
            if (bin != null) bin.Destroy();
            Cursor.visible = true;
        }

        // ITableContext
        public Vector2 PickWanderTarget(CreatureActor who)
        {
            float margin = Mathf.Max(0.3f, who.HalfWidth + 0.2f);
            Rect r = MatRect;
            float x0 = r.xMin + margin, x1 = Mathf.Max(x0, r.xMax - margin);
            float y0 = r.yMin + margin, y1 = Mathf.Max(y0, r.yMax - margin);

            Vector2 best = who.Ground;
            float bestScore = -1f;
            for (int i = 0; i < 6; i++)
            {
                var cand = new Vector2(Random.Range(x0, x1), Random.Range(y0, y1));
                float score = 1000f;
                foreach (var o in actors)
                    if (o != null && o != who) score = Mathf.Min(score, Vector2.Distance(cand, o.Ground));
                if (score > bestScore) { bestScore = score; best = cand; }
            }
            return best;
        }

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
                    a.Ground -= dir * push;
                    b.Ground += dir * push;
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
            return held == null && TrashBin.HitRect(size.x, size.y).Contains(gui);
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
            bool overUi = PointerOverPanel();

            HandleCamera(dt, overUi);
            HandleGrab(overUi);

            foreach (var a in actors) if (a != null) a.Tick(dt);
            Separate(dt);
            RespawnFallen();
            TickBin(dt);
            RemoveTrashed();
            ApplyCamera(dt);

            saveTimer += dt;
            if (saveTimer > 30f) SaveNow();                        // guardado automático cada tanto
        }

        /// <summary>Las que cayeron al suelo y ya pasaron su tiempo reaparecen tendidas sobre la mesa, igual que cayeron.</summary>
        void RespawnFallen()
        {
            foreach (var a in actors)
            {
                if (a == null || !a.ReadyToRespawn) continue;
                SmokePuff.Spawn(a.transform.position + Vector3.up * 0.2f, 0.9f);             // desaparece del suelo...
                Vector2 pos = actors.Count > 1 ? Random.insideUnitCircle * 1.2f : Vector2.zero;
                a.AppearOnTable(pos);                                                         // ...y aparece en la mesa
                SmokePuff.Spawn(new Vector3(pos.x, SurfaceY + 0.3f, pos.y), 1f);
            }
        }

        /// <summary>El cesto: tapa sincronizada con la tirada de la criatura que se está descartando.</summary>
        void TickBin(float dt)
        {
            float progress = -1f;
            foreach (var a in actors)
                if (a != null && a.CurrentMode == CreatureActor.Mode.Trashed) { progress = Mathf.Max(progress, a.TrashProgress); }
            bool hovering = held != null && CursorOverBin();
            bin.Tick(dt, hovering, progress, held != null);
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
            nameAtSelect = a.Data.Name;
        }

        void Deselect()
        {
            if (selected == null) return;
            var a = selected;
            selected = null;
            if (a.Data != null && string.IsNullOrWhiteSpace(a.Data.Name)) a.Data.Name = CreatureStore.DefaultName;
            if (a.Data != null && a.Data.Name != nameAtSelect) SaveNow();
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

        const float DoubleClickTime = 0.4f;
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

            if (held == null)
            {
                CreatureActor under = null;
                Physics.SyncTransforms();
                if (!overUi && Physics.Raycast(ray, out RaycastHit hit, 100f, 1 << CreatureActor.CreatureLayer, QueryTriggerInteraction.Collide))
                    under = hit.collider.GetComponentInParent<CreatureActor>();

                if (under != null && !under.CanBeGrabbed) under = null;               // tendidas o cayendo: no se agarran
                foreach (var a in actors) if (a != null) a.Hovered = a == under;
                CursorOverCreature = under != null;

                if (Input.GetKeyDown(KeyCode.Escape)) Deselect();
                // Un clic en el vacío cierra la ficha y suelta el foco de los campos de texto.
                if (!overUi && under == null && Input.GetMouseButtonDown(0)) { Deselect(); GUIUtility.keyboardControl = 0; }

                // Editar: doble click sobre la criatura, o la tecla E mientras se la señala.
                bool typing = GUIUtility.keyboardControl != 0;
                if (!typing && Input.GetKeyDown(KeyCode.E) && (under != null || selected != null)) { EditCreature(under != null ? under : selected); return; }
                if (under != null && Input.GetMouseButtonDown(0))
                {
                    if (under == lastClicked && Time.unscaledTime - lastClickTime < DoubleClickTime) { EditCreature(under); return; }
                    lastClicked = under;
                    lastClickTime = Time.unscaledTime;
                    pressTime = Time.unscaledTime;
                    pressMouse = Input.mousePosition;
                    Deselect();
                    held = under;
                    held.Hovered = false;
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
                // Se agarra por el punto más alto: ese punto sigue al cursor y la criatura cuelga debajo.
                held.SetHeldTarget(held.GroundForTop(RayToHoldPlane(ray, held)));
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
                    bool wasClick = Time.unscaledTime - pressTime < 0.3f && Vector2.Distance(Input.mousePosition, pressMouse) < 8f;
                    if (wasClick) Select(held);
                }
                else
                {
                    // Soltada fuera de la mesa: pasa a ser un cuerpo rígido de cartón. Cae al suelo, rebota lo que rebotaría
                    // una pieza de verdad y queda tendida; luego reaparece en la mesa en esa misma pose.
                    held.FallToFloor(new Rect(-(RoomBuilder.HalfX - 1.5f), -(RoomBuilder.HalfZ - 1.5f),
                                              (RoomBuilder.HalfX - 1.5f) * 2f, (RoomBuilder.HalfZ - 1.5f) * 2f));
                }
                held = null;
            }
        }

        /// <summary>Punto (X,Z) del rayo del cursor sobre el plano a la altura del punto más alto de la criatura sostenida.</summary>
        Vector2 RayToHoldPlane(Ray ray, CreatureActor who)
        {
            float height = SurfaceY + holdLift + who.TopHeight;
            var plane = new Plane(Vector3.up, new Vector3(0f, height, 0f));
            if (plane.Raycast(ray, out float enter))
            {
                Vector3 p = ray.GetPoint(enter);
                return new Vector2(p.x, p.z);
            }
            return who.Ground;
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
            float s = GuiScale();
            GUI.matrix = Matrix4x4.Scale(new Vector3(s, s, 1f));
            UiKit.BeginUi();
            Vector2 gs = GuiSize();
            DrawNameTags(s);

            // Si la criatura de la ficha ya no está (cayó, se borró...), se cierra.
            if (selected != null && (selected.IsGone || !actors.Contains(selected) || !selected.CanBeGrabbed)) selected = null;

            UiKit.Hint(held != null ? "Suéltala sobre la mesa · fuera de la mesa cae al suelo · arrástrala al cesto para borrarla"
                     : selected != null ? "<b>Esc</b> cerrar la ficha · <b>E</b> editar · escribe arriba para cambiar el nombre"
                     : "<b>Clic</b> agarrar y mover · <b>Doble clic</b> o <b>E</b> editar · <b>Clic der</b> rotar la vista · <b>Clic central</b> o <b>WASD</b> desplazar · <b>Rueda</b> zoom");

            panelRect = new Rect(10, 52, 250, 232);
            UiTheme.BeginPanel(ref panelRect, "Sala de estar");

            GUILayout.Label($"Criaturas en la mesa: {actors.Count}");
            GUILayout.Label(SaveSystem.HasSaved ? $"<color=#bfe3a8>Guardado automático · {SaveSystem.LastSaved:HH:mm:ss}</color>"
                                                 : "<color=#d8c7a8>Guardado automático activado</color>");

            GUILayout.FlexibleSpace();
            // Hacer una criatura nueva en el taller (parte de un cartón limpio).
            if (GUILayout.Button("+  Nueva criatura", GUILayout.Height(34))) { SaveNow(); ShapeStore.Clear(); SceneManager.LoadScene(SceneNames.Recorte); }
            if (GUILayout.Button("Agregar criatura de prueba")) AddTestCreature();
            if (GUILayout.Button("Vaciar mesa"))
                UiKit.Confirm("Vaciar la mesa", "Se borran todas las criaturas de la mesa. No se puede deshacer.", "Vaciar", () => { ClearTable(); UiKit.Toast("Mesa vaciada"); });
            GUILayout.EndArea();

            DrawCreatureCard(gs, s);

            int step = UiKit.Stepper(gs.x, UiKit.StepTable);
            if (step >= 0)
            {
                SaveNow();
                if (step == UiKit.StepDraw) ShapeStore.Clear();
                SceneManager.LoadScene(UiKit.SceneForStep(step));
            }
            UiKit.ScaleButtons(gs.x);

            // Cesto de basura en la esquina inferior derecha de la pantalla.
            bin.Draw(gs.x, gs.y);

            UiKit.EndUi();

            // El cursor se dibuja el último para quedar sobre todo.
            cursor.Draw(CursorOverCreature && held == null, held != null);
        }

        /// <summary>Ficha junto a la criatura elegida con un clic: su nombre (editable), Editar y Borrar.</summary>
        void DrawCreatureCard(Vector2 gs, float s)
        {
            if (selected == null) return;
            Vector3 sp = cam.WorldToScreenPoint(selected.NameAnchor);
            if (sp.z <= 0f) return;
            Vector2 anchor = new Vector2(sp.x / s, (Screen.height - sp.y) / s);

            const float w = 244f, h = 112f;
            var r = new Rect(Mathf.Clamp(anchor.x - w * 0.5f, 10f, Mathf.Max(10f, gs.x - w - 10f)),
                             Mathf.Clamp(anchor.y - h - 20f, 50f, Mathf.Max(50f, gs.y - h - 70f)), w, h);
            GUI.Box(r, GUIContent.none);
            UiKit.AddBlock(r);

            var nameRect = new Rect(r.x + 12f, r.y + 12f, w - 24f, 34f);
            selected.Data.Name = UiTheme.NameField(nameRect, selected.Data.Name, "Ponle un nombre…", 20, "cardName");
            if (nameRect.Contains(Event.current.mousePosition)) UiKit.Hint("Escribe para cambiar el nombre");

            var edit = new Rect(r.x + 12f, r.y + 58f, (w - 30f) * 0.5f, 40f);
            var del = new Rect(edit.xMax + 6f, edit.y, edit.width, 40f);
            if (GUI.Button(edit, "Editar")) EditCreature(selected);
            if (edit.Contains(Event.current.mousePosition)) UiKit.Hint("<b>Editar</b>: pintura, accesorios y nombre (o doble clic / <b>E</b>)");
            if (GUI.Button(del, "Borrar"))
            {
                var target = selected;
                UiKit.Confirm("Borrar a «" + target.Data.Name + "»", "Se va al cesto y no se puede recuperar.", "Borrar", () => TrashCreature(target));
            }
        }
    }
}
