using System.Collections.Generic;
using CardboardPets.Core;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace CardboardPets.Workshop
{
    /// <summary>
    /// Prototipo 1 — Dibujar un contorno y recortarlo siguiendo la línea con unas tijeras.
    /// Flujo: Dibujar -> Cortar -> Listo. Al terminar el polígono limpio queda en ShapeStore.
    /// En una decoración en cruz, o con el espejo prendido, se dibuja y se corta solo media silueta y el resto sale reflejado.
    /// </summary>
    public partial class WorkshopController : MonoBehaviour
    {
        enum State { Draw, Cut, Done }

        // ---- Parámetros (ajustables desde el panel o el inspector)
        [Header("Modo")]
        [Tooltip("Escena de accesorios: el recorte no es la criatura sino una pieza para pegarle.")]
        public bool accessoryMode;

        [Header("Hoja de cartón (mundo)")]
        public Vector2 sheetSize = new Vector2(15f, 9f);

        [Header("Dibujo")]
        public float strokeSpacing = 0.06f;
        public float presetSize = 6.5f;                   // tamaño de las formas predeterminadas (mundo)
        public Vector2 presetOffset = new Vector2(1.2f, 0f); // desplazadas para no quedar bajo el panel

        [Header("Corte")]
        [Range(0f, 1f)] public float assist = 1f;        // cuánto "imanta" la tijera a la línea
        public float startRadius = 0.7f;                  // radio para empezar/continuar un corte
        public float closeRadius = 0.5f;                  // radio para cerrar el corte
        public float trailSpacing = 0.04f;
        public float cleanEpsilon = 0.03f;
        public float minArea = 0.3f;
        public float followSharpness = 25f;               // suavizado de la tijera

        [Header("Pieza recortada")]
        public float pieceThickness = 0.06f;

        State state = State.Draw;
        Camera cam;

        readonly List<Vector2> stroke = new List<Vector2>();
        List<Vector2> contour;                            // línea dibujada (cerrada)
        readonly List<Vector2> trail = new List<Vector2>();
        List<Vector2> cutPolygon;

        LineRenderer strokeLine, trailLine, trailFiber, trailCore, startRing, startDot;
        CardKnife knife;
        GameObject sheetObj, pieceObj, holeObj;
        float pieceT = 1f;                                // 0..1: la pieza se despega y se aparta del hueco
        float bladeMoved;                                 // avance de la hoja en el último cuadro

        // Progreso del corte medido a lo largo del contorno (longitud de arco). La hoja solo avanza por una
        // ventana alrededor de ese punto: así no salta a otro tramo cercano (p. ej. si el final del trazo cae
        // pegado al inicio) y el corte puede llegar hasta el final.
        CutFollower follower;                             // la hoja siguiendo la línea (en cualquiera de los dos sentidos)
        static readonly Vector2 PieceOffset = new Vector2(0.9f, -0.6f);
        Material cardboardFace, cardboardEdge, lineMat;

        bool drawing, cutting;
        Vector2 bladePos, bladeDir = Vector2.right;
        float cutDistance, contourLength;
        float precision;                                  // 0..100
        string message = "";

        Rect panelRect;
        static readonly string[] PresetNames = System.Array.ConvertAll(
            System.Array.FindAll(SampleShapes.Names, n => n != SampleShapes.Names[0]), n => n);

        // ------------------------------------------------------------------ Setup

        void Awake()
        {
            cam = Camera.main;
            cam.orthographic = true;
            cam.orthographicSize = 5f;
            cam.transform.position = new Vector3(0, 0, -10);
            cam.transform.rotation = Quaternion.identity;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = WorkshopSet.Dark;

            // Taller: escritorio visto desde arriba, iluminado por una lámpara de escritorio.
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.22f, 0.17f, 0.13f);
            var oldLight = FindFirstObjectByType<Light>();
            if (oldLight != null && oldLight.type == LightType.Directional) oldLight.enabled = false;
            QualitySettings.shadowDistance = 60f;

            // El marco del escritorio: "arriba" del escritorio apunta a la cámara (-Z).
            var desk = new GameObject("Desk").transform;
            desk.SetParent(transform, false);
            desk.position = new Vector3(0f, 0f, 1.5f);
            desk.rotation = Quaternion.Euler(-90f, 0f, 0f);
            WorkshopSet.Build(desk, true);
            CameraBackdrop.Create(cam, Scenery.Unlit(Scenery.CreateVignette(new Color(0.03f, 0.02f, 0.015f, 0.55f), 0.6f, 1.15f), Color.white), 5f, "LampVignette");

            var face = CardboardTextures.CreateFace(512, 3);
            cardboardFace = CardboardTextures.LitMaterial(face);
            cardboardEdge = CardboardTextures.LitMaterial(CardboardTextures.CreateEdge());
            lineMat = CardboardTextures.UnlitMaterial(Color.white);

            BuildSheet(face);
            strokeLine = MakeLine("Stroke", new Color(0.18f, 0.12f, 0.1f), 0.07f, -0.3f);
            // El corte se ve como una ranura: fibras claras en los bordes, surco oscuro y fondo negro.
            trailFiber = MakeLine("CutFiber", new Color(0.98f, 0.84f, 0.60f, 0.75f), 0.17f, -0.33f);
            trailLine = MakeLine("CutTrail", new Color(0.17f, 0.10f, 0.05f), 0.08f, -0.35f);
            trailCore = MakeLine("CutCore", new Color(0.03f, 0.02f, 0.01f), 0.032f, -0.37f);
            knife = new CardKnife(transform);

            // Marca amarilla del punto desde donde se puede empezar (o seguir) a cortar.
            var yellow = new Color(1f, 0.88f, 0.12f);
            startRing = MakeLine("StartRing", new Color(yellow.r, yellow.g, yellow.b, 0.85f), 0.028f, -0.45f);
            startRing.loop = true;
            startRing.positionCount = 48;
            startRing.enabled = false;
            startDot = MakeLine("StartDot", yellow, 0.12f, -0.46f);
            startDot.numCapVertices = 10;
            startDot.positionCount = 2;
            startDot.enabled = false;

            decorationMode = !accessoryMode && DecorationDraft.Active;
            based = decorationMode && DecorationDraft.ChooseBase;
            BuildMirrorLines();
            if (decorationMode) BuildDecorationGuides();
            LayGuides();

            // Si volvemos desde otra escena con el recorte ya hecho (criatura o accesorio en curso), se muestra de nuevo.
            bool hasCut = accessoryMode ? AccessoryDraft.Active && AccessoryDraft.HasShape : !decorationMode && ShapeStore.HasShape;
            if (accessoryMode && AccessoryDraft.Active && AccessoryDraft.Cutting) ShowFinishedAccessory();
            else if (hasCut)
            {
                cutPolygon = new List<Vector2>(accessoryMode ? AccessoryDraft.Polygon : ShapeStore.Current);
                if (accessoryMode) { RestoreParts(AccessoryDraft.Parts); RestoreHoles(AccessoryDraft.Holes); holeMirror = mirrorMode; }
                SpawnPiece(cutPolygon, false);
                precision = -1f;
                state = State.Done;
                ShowGuides(false);
                RefreshHoleLines();
            }
            if (decorationMode && (based ? DecorationDraft.CutOutline != null : DecorationDraft.CutHalf != null))
                ShowDecorationCut();                                                        // volviendo de pintarla
        }

        void BuildSheet(Texture faceTexture)
        {
            sheetObj = GameObject.CreatePrimitive(PrimitiveType.Quad);
            sheetObj.name = "Sheet";
            Destroy(sheetObj.GetComponent<Collider>());
            sheetObj.transform.position = new Vector3(0, 0, 0.5f);
            sheetObj.transform.localScale = new Vector3(sheetSize.x, sheetSize.y, 1f);
            var mat = CardboardTextures.LitMaterial(faceTexture);
            mat.mainTextureScale = new Vector2(sheetSize.x / 6f, sheetSize.y / 6f);
            sheetObj.GetComponent<Renderer>().sharedMaterial = mat;
            // La hoja no proyecta sombra real (se auto-sombrearía); recibe la del cúter y la pieza.
            sheetObj.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            // Sombra suave de la hoja sobre el escritorio.
            var drop = GameObject.CreatePrimitive(PrimitiveType.Quad);
            drop.name = "SheetShadow";
            Destroy(drop.GetComponent<Collider>());
            drop.transform.position = new Vector3(0.2f, -0.24f, 1.0f);
            drop.transform.localScale = new Vector3(sheetSize.x * 1.01f, sheetSize.y * 1.01f, 1f);
            var dr = drop.GetComponent<Renderer>();
            dr.sharedMaterial = CardboardTextures.UnlitMaterial(new Color(0f, 0f, 0f, 0.38f));
            dr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            dr.receiveShadows = false;
        }

        LineRenderer MakeLine(string lineName, Color color, float width, float z)
        {
            var go = new GameObject(lineName);
            go.transform.SetParent(transform, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.sharedMaterial = lineMat;
            lr.startColor = lr.endColor = color;
            lr.startWidth = lr.endWidth = width;
            lr.useWorldSpace = true;
            lr.numCapVertices = 4;
            lr.numCornerVertices = 3;
            lr.positionCount = 0;
            var p = lr.transform.position; p.z = z; lr.transform.position = p;
            lr.alignment = LineAlignment.TransformZ;
            lr.transform.rotation = Quaternion.identity;
            return lr;
        }

        // ------------------------------------------------------------------ Entrada

        Vector2 MouseWorld()
        {
            Vector3 m = Input.mousePosition;
            m.z = -cam.transform.position.z;
            return cam.ScreenToWorldPoint(m);
        }

        Vector2 ClampToSheet(Vector2 p)
        {
            return new Vector2(Mathf.Clamp(p.x, -sheetSize.x * 0.5f, sheetSize.x * 0.5f),
                               Mathf.Clamp(p.y, -sheetSize.y * 0.5f, sheetSize.y * 0.5f));
        }

        bool PointerOverPanel()
        {
            Vector2 gui = new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y) / UiKit.GuiScale;
            return panelRect.Contains(gui) || UiKit.PointerBlocked(Input.mousePosition);
        }

        void Update()
        {
            HandleUndoKeys();
            switch (state)
            {
                case State.Draw: UpdateDraw(); break;
                case State.Cut: UpdateCut(); break;
            }
            if (state != State.Cut) UpdateKnife(Vector2.zero);
            AnimatePiece();
            SyncTrail();
            if (decorationMode) UpdateBasePreview();
            else
            {
                if (pendingJoined.HasValue) { SetJoined(pendingJoined.Value); pendingJoined = null; }
                if (pendingMirror.HasValue) { SetMirror(pendingMirror.Value); pendingMirror = null; }
                if (state == State.Draw && !drawing && !UiKit.ModalOpen && Input.GetKeyDown(KeyCode.M)) SetMirror(!mirrorMode);
            }
            UpdatePresetPreview();
            if (accessoryMode) UpdateHoles();
        }

        void OnDestroy() { Cursor.visible = true; }

        /// <summary>Las líneas de fibra y de fondo copian el recorrido de la ranura.</summary>
        void SyncTrail()
        {
            if (trailFiber.positionCount == trailLine.positionCount) return;
            int n = trailLine.positionCount;
            var pts = new Vector3[n];
            trailLine.GetPositions(pts);
            trailFiber.positionCount = trailCore.positionCount = n;
            trailFiber.SetPositions(pts);
            trailCore.SetPositions(pts);
            if (Mirroring) SyncMirrorTrail(pts);
        }

        void AnimatePiece()
        {
            if (pieceObj == null) return;
            pieceT = Mathf.MoveTowards(pieceT, 1f, Time.deltaTime / 0.55f);
            float e = 1f - Mathf.Pow(1f - pieceT, 3f);
            pieceObj.transform.position = new Vector3(PieceOffset.x * e * aside, PieceOffset.y * e * aside, -0.1f - (state == State.Done ? 0.3f * e : 0f));
        }

        // ------------------------------------------------------------------ Deshacer / rehacer

        List<Vector2> undoneStroke;                // la figura que se acaba de deshacer (para rehacerla)

        /// <summary>Se puede deshacer mientras se dibuja o se recorta (con el recorte terminado se usa "Empezar de nuevo").</summary>
        bool CanUndo => drawing || (state == State.Cut && !cutting) || (HolesAllowed && history.Count > 0);
        bool CanRedo => (state == State.Draw && !drawing && undoneStroke != null) || (HolesAllowed && future.Count > 0);

        /// <summary>Ctrl+Z deshace; Ctrl+Y o Ctrl+Shift+Z rehace.</summary>
        void HandleUndoKeys()
        {
            bool ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl) ||
                        Input.GetKey(KeyCode.LeftCommand) || Input.GetKey(KeyCode.RightCommand);
            if (!ctrl || UiKit.ModalOpen) return;
            bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            if (Input.GetKeyDown(KeyCode.Z)) { if (shift) RedoStep(); else UndoStep(); }
            else if (Input.GetKeyDown(KeyCode.Y)) RedoStep();
        }

        /// <summary>
        /// Paso atrás: si se está trazando, se cancela el trazo; si ya se cortó algo, el cúter vuelve al inicio de la línea;
        /// si no, se quita la figura y se vuelve a dibujar (queda guardada para rehacer).
        /// </summary>
        public void UndoStep()
        {
            if (!CanUndo) return;
            if (state == State.Done) { UndoHole(); return; }
            if (drawing)
            {
                drawing = false;
                stroke.Clear();
                RefreshStrokeLine(false);
                return;
            }
            if (trail.Count > 1)
            {
                BeginCut();
                message = "Corte deshecho";
                return;
            }
            undoneStroke = new List<Vector2>(stroke);
            stroke.Clear();
            ClearTrail();
            trailLine.positionCount = 0;
            contour = null;
            follower = null;
            cutDistance = 0f;
            RefreshStrokeLine(false);
            state = State.Draw;
        }

        /// <summary>Vuelve a poner la figura que se deshizo, lista para recortar.</summary>
        public void RedoStep()
        {
            if (!CanRedo) return;
            if (state == State.Done) { RedoHole(); return; }
            stroke.Clear();
            stroke.AddRange(undoneStroke);
            undoneStroke = null;
            BeginCut();
        }

        // ------------------------------------------------------------------ Dibujo

        void UpdateDraw()
        {
            Vector2 m = ClampToSheet(MouseWorld());

            if (Input.GetMouseButtonDown(0) && !PointerOverPanel())
            {
                drawing = true;
                undoneStroke = null;                    // un trazo nuevo reemplaza lo que se podía rehacer
                if (wholeFigure) { wholeFigure = false; LayGuides(); }
                stroke.Clear();
                stroke.Add(m);
                if (Symmetric) StartHalfStroke(m);
                else if (Twin) { rawStroke.Clear(); stroke.Clear(); AddTwinPoint(m); }
                message = "";
                RefreshStrokeLine(false);
            }
            else if (drawing && Input.GetMouseButton(0))
            {
                if (based) m.y = Mathf.Max(m.y, FloorY);                  // nada baja del piso
                if (Vector2.Distance(Mirroring ? rawStroke[rawStroke.Count - 1] : stroke[stroke.Count - 1], m) >= strokeSpacing)
                {
                    if (Symmetric) AddHalfPoint(m); else if (Twin) AddTwinPoint(m); else stroke.Add(m);
                    RefreshStrokeLine(false);
                }
            }
            else if (drawing && Input.GetMouseButtonUp(0))
            {
                drawing = false;
                CloseStroke();
            }
        }

        /// <summary>El trazo terminó: si sirve, queda listo para recortar.</summary>
        void CloseStroke()
        {
            float len = 0f;
            for (int i = 1; i < stroke.Count; i++) len += Vector2.Distance(stroke[i - 1], stroke[i]);
            if (stroke.Count < 10 || len < 2f)
            {
                message = "El trazo es muy corto. Dibujá una forma más grande.";
                stroke.Clear();
                RefreshStrokeLine(false);
                return;
            }
            if (Symmetric && !CloseHalf()) return;
            if (Adding && !FitsAmongPieces(stroke))
            {
                message = "Se pisa con otra pieza: dibújala en un lugar libre.";
                stroke.Clear();
                RefreshStrokeLine(false);
                return;
            }
            if (based) CloseFoot();
            BeginCut();
        }

        /// <summary>Coloca una forma predeterminada como línea de corte lista para recortar.</summary>
        void UsePreset(int shapeIndex)
        {
            var pts = PresetOutline(shapeIndex);
            if (pts == null)
            {
                if (Adding) message = "No queda lugar libre para esa forma: dibújala a mano.";
                return;
            }

            undoneStroke = null;
            wholeFigure = true;
            stroke.Clear();
            stroke.AddRange(PolygonUtils.Resample(pts, strokeSpacing));
            drawing = false;
            BeginCut();
        }

        /// <summary>La forma predeterminada ya puesta en el cartón, al tamaño en que se va a recortar.</summary>
        List<Vector2> PresetOutline(int shapeIndex)
        {
            if (!PolygonUtils.TryClean(SampleShapes.Get(shapeIndex), 0.0005f, 1e-4f, out var clean, out _)) return null;
            Rect b = PolygonUtils.Bounds(clean);
            // Las piezas sueltas van más chicas: tienen que caber varias (y, con espejo, de a dos).
            float size = presetSize * (Adding ? 0.42f : Twin ? 0.58f : 1f);
            float scale = size / Mathf.Max(b.width, b.height);
            var pts = new List<Vector2>(clean.Count);
            foreach (var p in clean) pts.Add((p - b.center) * scale);
            Vector2 at = Twin ? new Vector2(2.6f, 0f) : mirrorMode && !decorationMode && !Separate ? Vector2.zero : presetOffset;
            if (Adding)
            {
                var spot = FreeSpot(pts);
                if (spot == null) return null;
                at = spot.Value;
            }
            for (int i = 0; i < pts.Count; i++) pts[i] += at;
            return pts;
        }

        // ------------------------------------------------------------------ Vista previa (el mouse sobre el botón de una forma)

        int hoverPick = -1, testPick = -1, shownPreview = -1;
        readonly List<LineRenderer> previewDashes = new List<LineRenderer>();

        /// <summary>Herramienta de pruebas: como si el mouse estuviera sobre el botón de esa forma (el primero es el 0).</summary>
        public void DebugHover(int pick) { testPick = pick; }

        /// <summary>Qué botón de una grilla de formas está debajo del mouse (-1 ninguno).</summary>
        static int CellUnderMouse(Rect grid, int count, int columns)
        {
            Vector2 m = Event.current.mousePosition;
            if (!grid.Contains(m)) return -1;
            int rows = (count + columns - 1) / columns;
            int i = (int)((m.y - grid.y) / grid.height * rows) * columns + (int)((m.x - grid.x) / grid.width * columns);
            return i < count ? i : -1;
        }

        /// <summary>Dibuja punteada la forma que señala el mouse, donde quedaría si se la elige.</summary>
        void UpdatePresetPreview()
        {
            int pick = state == State.Draw && !drawing && !UiKit.ModalOpen ? (testPick >= 0 ? testPick : hoverPick) : -1;
            int key = pick < 0 ? -1 : pick + (based ? 200 : decorationMode ? 100 : 0);
            if (key == shownPreview) return;
            shownPreview = key;

            var outline = pick < 0 ? null : based ? BaseOutline(pick) : decorationMode ? HalfOutline(pick) : PresetOutline(pick + 1);
            int used = outline != null ? DashOutline(outline) : 0;
            for (int i = used; i < previewDashes.Count; i++) previewDashes[i].enabled = false;
        }

        /// <summary>Reparte trazos parejos por todo el contorno. Devuelve cuántos usó.</summary>
        int DashOutline(List<Vector2> outline)
        {
            const float spacing = 0.32f, filled = 0.55f;
            var path = new ContourPath(outline);
            int count = Mathf.Max(1, Mathf.RoundToInt(path.Length / spacing));
            float period = path.Length / count;
            for (int i = 0; i < count; i++)
            {
                if (i == previewDashes.Count)
                    previewDashes.Add(MakeLine("PresetPreview", new Color(0.18f, 0.12f, 0.1f, 0.85f), 0.06f, -0.31f));
                var dash = previewDashes[i];
                dash.enabled = true;
                dash.positionCount = 5;
                for (int k = 0; k < 5; k++)
                {
                    Vector2 q = path.PointAt((i + filled * k / 4f) * period);
                    dash.SetPosition(k, new Vector3(q.x, q.y, -0.31f));
                }
            }
            return count;
        }

        void RefreshStrokeLine(bool closed)
        {
            strokeLine.loop = closed;
            strokeLine.positionCount = stroke.Count;
            for (int i = 0; i < stroke.Count; i++)
                strokeLine.SetPosition(i, new Vector3(stroke[i].x, stroke[i].y, -0.3f));
            mirrorStroke.loop = closed && Twin;
            if (Mirroring) RefreshMirrorStroke(); else mirrorStroke.positionCount = 0;
        }

        void BeginCut()
        {
            contour = new List<Vector2>(stroke);
            follower = new CutFollower(contour, Symmetric);
            contourLength = follower.Length;
            if (!Mirroring) ClearMirrorLines();
            ShowGuides(Mirroring || decorationMode);        // una forma entera no usa la línea del medio
            RefreshStrokeLine(!Symmetric);
            ClearTrail();
            trailLine.positionCount = 0;
            cutDistance = 0f;
            cutting = false;
            state = State.Cut;
            message = "";
        }

        // ------------------------------------------------------------------ Corte

        void UpdateCut()
        {
            Vector2 raw = ClampToSheet(MouseWorld());
            // Desde aquí se empieza o se sigue: el último punto del corte (si ya se cortó algo) o el inicio de la línea.
            Vector2 anchor = trail.Count > 1 ? trail[trail.Count - 1] : follower.Anchor;

            if (Input.GetMouseButtonDown(0) && !PointerOverPanel())
            {
                if (Vector2.Distance(raw, anchor) <= startRadius)
                {
                    cutting = true;
                    follower.Begin(raw);
                    bladePos = raw;
                    if (trail.Count == 0)
                    {
                        // El corte arranca justo en el inicio del trazo (no donde cayó el mouse): cierra mejor la forma.
                        // Además se fija el primer punto: si no, LineRenderer lo deja en (0,0) y aparece una línea desde el centro.
                        trail.Add(anchor);
                        trailLine.positionCount = 1;
                        trailLine.SetPosition(0, new Vector3(anchor.x, anchor.y, -0.35f));
                    }
                    message = "";
                }
                else
                {
                    message = "Empieza el corte dentro del círculo amarillo.";
                }
            }

            if (cutting && Input.GetMouseButton(0))
            {
                Vector2 prev = bladePos;
                follower.Step(raw, assist, Time.deltaTime, followSharpness);
                bladePos = follower.Blade;

                Vector2 delta = bladePos - prev;
                bladeMoved = delta.magnitude;
                if (delta.sqrMagnitude > 1e-8f) bladeDir = Vector2.Lerp(bladeDir, delta.normalized, 0.4f).normalized;

                if (follower.Direction != 0)
                {
                    // Si la hoja avanzó de golpe (mouse rápido), se rellenan los puntos intermedios sobre la línea:
                    // así el corte no atraviesa las esquinas en línea recta.
                    // Cada punto mezcla la parte "a pulso" (el mouse, interpolado) con la parte asistida (la línea), según la asistencia.
                    float s0 = trailParam, sNow = follower.Param;
                    Vector2 rawNow = follower.SmoothRaw;
                    while (trailParam + trailSpacing < sNow)
                    {
                        trailParam += trailSpacing;
                        float t = Mathf.InverseLerp(s0, sNow, trailParam);
                        Vector2 rawPart = Vector2.Lerp(trailRaw, rawNow, t);
                        AddTrailPoint(Vector2.Lerp(rawPart, follower.PointOnPath(trailParam), assist));
                    }
                    trailRaw = rawNow;
                    if (Vector2.Distance(trail[trail.Count - 1], bladePos) >= trailSpacing) AddTrailPoint(bladePos);
                    if (ReachedEnd()) { cutting = false; FinishCut(trail); }
                }
            }
            else if (cutting && Input.GetMouseButtonUp(0))
            {
                cutting = false;
                // Soltar casi al final también cierra la forma (así no hay que clavar el último milímetro).
                if (follower.Remaining <= Mathf.Max(closeRadius * 1.2f, 0.04f * contourLength) &&
                    Vector2.Distance(bladePos, follower.End) <= closeRadius * 1.6f)
                    FinishCut(trail);
            }
            if (!cutting) bladeMoved = 0f;

            UpdateStartMarker(anchor);
            UpdateKnife(raw);
        }

        /// <summary>¿La hoja recorrió todo el contorno y volvió al inicio?</summary>
        bool ReachedEnd() => follower.ReachedEnd(closeRadius);

        /// <summary>Círculo amarillo con punto central: dónde se puede empezar (o seguir) el corte.</summary>
        void UpdateStartMarker(Vector2 anchor)
        {
            bool show = state == State.Cut && !cutting;
            startRing.enabled = startDot.enabled = show;
            if (!show) return;

            // Minimalista: aro fino y punto pequeño, con un latido suave. El aro es algo más chico que la zona
            // real de inicio (startRadius), así que dentro del aro siempre funciona.
            float pulse = 1f + 0.04f * Mathf.Sin(Time.time * 3.2f);
            float r = startRadius * 0.62f * pulse;
            for (int i = 0; i < 48; i++)
            {
                float a = i / 48f * Mathf.PI * 2f;
                startRing.SetPosition(i, new Vector3(anchor.x + Mathf.Cos(a) * r, anchor.y + Mathf.Sin(a) * r, -0.45f));
            }
            startDot.SetPosition(0, new Vector3(anchor.x, anchor.y, -0.46f));
            startDot.SetPosition(1, new Vector3(anchor.x + 0.001f, anchor.y, -0.46f));
        }

        void UpdateKnife(Vector2 mouse)
        {
            bool show = state == State.Cut;
            if (!show) { startRing.enabled = startDot.enabled = false; }
            knife.SetVisible(show);
            // Con el cúter a la vista se oculta el cursor del sistema (salvo sobre el panel).
            Cursor.visible = !(show && !PointerOverPanel());
            if (!show) return;

            Vector2 pos = cutting ? bladePos : mouse;
            knife.Place(pos, bladeDir, cutting, bladeMoved > 0.004f, Time.deltaTime);
        }

        static Vector2 Rotate(Vector2 v, float degrees)
        {
            float r = degrees * Mathf.Deg2Rad, c = Mathf.Cos(r), s = Mathf.Sin(r);
            return new Vector2(v.x * c - v.y * s, v.x * s + v.y * c);
        }

        void AutoCut()
        {
            if (state != State.Cut) return;
            ClearTrail();
            trail.AddRange(contour);
            trailLine.positionCount = 0;
            FinishCut(contour);
        }

        float trailParam;                                 // hasta dónde del contorno ya hay puntos en el rastro
        Vector2 trailRaw;                                 // el mouse suavizado en el último punto del rastro

        void ClearTrail() { trail.Clear(); trailParam = 0f; trailRaw = contour != null && contour.Count > 0 ? contour[0] : Vector2.zero; }

        void AddTrailPoint(Vector2 p)
        {
            cutDistance += Vector2.Distance(trail[trail.Count - 1], p);
            trail.Add(p);
            trailLine.positionCount = trail.Count;
            trailLine.SetPosition(trail.Count - 1, new Vector3(p.x, p.y, -0.35f));
        }

        void FinishCut(IList<Vector2> raw)
        {
            List<Vector2> poly;
            string error;
            bool ok = Symmetric ? TryMirrorCut(raw, out poly, out error)
                                     : PolygonUtils.TryClean(raw, cleanEpsilon, minArea, out poly, out error);
            if (ok && Adding && !FitsAmongPieces(poly)) { ok = false; error = "se pisa con otra pieza."; }
            if (!ok)
            {
                message = "Corte inválido: " + error + " Probá de nuevo.";
                ClearTrail();
                trailLine.positionCount = 0;
                cutDistance = 0f;
                follower = new CutFollower(contour, Symmetric);
                return;
            }

            // Precisión: desviación media de lo cortado respecto a lo dibujado (en una decoración, solo la mitad cortada).
            var measured = Symmetric ? CutHalfOnSheet() : poly;
            float sum = 0f;
            foreach (var p in measured)
            {
                PolygonUtils.ClosestPointOnClosed(contour, p, out float d);
                sum += d;
            }
            float mean = sum / measured.Count;
            precision = Mathf.Clamp01(1f - mean / 0.3f) * 100f;

            if (accessoryMode) AddPieces(poly);
            else { cutPolygon = poly; ClearHoles(); holeMirror = mirrorMode; }
            if (!accessoryMode && !decorationMode) ShapeStore.Set(poly);
            if (Symmetric && decorationMode) DecorationDraft.SetCut(cutHalf, side);
            else if (based) DecorationDraft.SetCutOutline(poly);
            SpawnPiece(cutPolygon);
            ShowGuides(false);
            state = State.Done;
            if (Separate) { ClearCutLines(); aside = 0f; }
            RefreshHoleLines();
            message = "";
        }

        void SpawnPiece(List<Vector2> poly, bool animate = true)
        {
            DestroyPiece();

            // Hueco que queda en el cartón: se ve el escritorio oscuro por debajo.
            holeObj = new GameObject("CutHole");
            holeObj.AddComponent<MeshFilter>().sharedMesh = CardboardMeshBuilder.BuildFlat(poly, parts: cutParts);
            var hr = holeObj.AddComponent<MeshRenderer>();
            hr.sharedMaterial = CardboardTextures.UnlitMaterial(new Color(0.03f, 0.06f, 0.05f, 0.96f));
            hr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            holeObj.transform.position = new Vector3(0f, 0f, 0.42f);

            pieceObj = new GameObject("CutPiece");
            pieceObj.AddComponent<MeshFilter>().sharedMesh =
                CardboardMeshBuilder.Build(poly, pieceThickness, uvArea: paintArea, holes: holes, parts: cutParts);
            pieceObj.AddComponent<MeshRenderer>().sharedMaterials = new[] { paintedFace != null ? paintedFace : cardboardFace, cardboardEdge, cardboardFace };
            pieceT = animate ? 0f : 1f;
            AnimatePiece();
        }

        void DestroyPiece()
        {
            if (pieceObj != null) Destroy(pieceObj);
            if (holeObj != null) Destroy(holeObj);
        }

        void Discard()
        {
            DestroyPiece();
            ClearHoles();
            cutParts.Clear();
            wholeFigure = false;
            ClearMirrorLines();
            LayGuides();
            undoneStroke = null;
            stroke.Clear();
            ClearTrail();
            contour = null;
            cutPolygon = null;
            RefreshHoleLines();
            drawing = cutting = false;
            cutDistance = 0f;
            precision = 0f;
            RefreshStrokeLine(false);
            trailLine.positionCount = 0;
            state = State.Draw;
            message = "Cartón descartado. Podés dibujar de nuevo.";
            if (accessoryMode) AccessoryDraft.Clear();
            else if (decorationMode) { DecorationDraft.Clear(); DecorationDraft.Active = true; }
            else ShapeStore.Clear();
        }

        // ------------------------------------------------------------------ UI (IMGUI)

        /// <summary>Pasa el accesorio recortado a la extrusión (y luego a la pintura).</summary>
        void NextForAccessory()
        {
            if (cutPolygon == null) return;
            AccessoryDraft.Begin(cutPolygon, holes, cutParts);
            SceneManager.LoadScene(SceneNames.Extrusion);
        }

        /// <summary>Cancela el accesorio en curso y vuelve a personalizar la criatura.</summary>
        void CancelAccessory()
        {
            AccessoryDraft.Clear();
            SceneManager.LoadScene(SceneNames.Personalizar);
        }

        void OnGUI()
        {
            float s = UiKit.GuiScale;
            GUI.matrix = Matrix4x4.Scale(new Vector3(s, s, 1f));
            UiKit.BeginUi();
            Vector2 gs = UiKit.ScreenGui;

            if (Event.current.type == EventType.Repaint) hoverPick = -1;

            // Los mensajes de la lógica salen como avisos breves.
            if (!string.IsNullOrEmpty(message) && Event.current.type == EventType.Layout) { UiKit.Toast(message); message = ""; }

            float height = state == State.Draw ? (decorationMode ? 306 : accessoryMode ? (Adding ? 366 : 320) : 286)
                : state == State.Done ? (decorationMode ? 292 : accessoryMode ? (Separate && !EditingHoles ? 492 : 424) : 236)
                : Adding ? 272 : 236;
            panelRect = new Rect(10, 52, 320, height);
            UiTheme.BeginPanel(ref panelRect, EditingHoles ? "Accesorios · Recortar" : accessoryMode ? "Accesorios · Recorta una pieza" : based ? "Decoración · Con base" : decorationMode ? "Decoración · Media silueta" : "Crear · Dibujo y recorte");

            switch (state)
            {
                case State.Draw:
                    bool mirrorHint = false;
                    if (decorationMode)
                    {
                        GUILayout.BeginHorizontal();
                        if (GUILayout.Toggle(!based, "En cruz", GUI.skin.button, GUILayout.Height(28)) && based) pendingBased = false;
                        if (GUILayout.Toggle(based, "Con base", GUI.skin.button, GUILayout.Height(28)) && !based) pendingBased = true;
                        GUILayout.EndHorizontal();
                        GUILayout.Space(4);
                    }
                    else
                    {
                        bool on = GUILayout.Toggle(mirrorMode, mirrorMode ? "Espejo: activado" : "Espejo: desactivado", GUI.skin.button, GUILayout.Height(28));
                        if (on != mirrorMode) pendingMirror = on;
                        if (GUILayoutUtility.GetLastRect().Contains(Event.current.mousePosition))
                            mirrorHint = true;
                        if (accessoryMode && !Adding) DrawJoinedToggle();
                        GUILayout.Space(4);
                    }
                    GUILayout.Label(Adding ? "Otra pieza" : "Elige una forma para recortar", UiTheme.Heading);
                    var names = based ? BasePresetNames : decorationMode ? HalfPresetNames : PresetNames;
                    int pick = GUILayout.SelectionGrid(-1, names, 3);
                    if (Event.current.type == EventType.Repaint) hoverPick = CellUnderMouse(GUILayoutUtility.GetLastRect(), names.Length, 3);
                    if (pick >= 0) { if (based) UseBasePreset(pick); else if (decorationMode) UseHalfPreset(pick); else UsePreset(pick + 1); }
                    if (hoverPick >= 0) UiKit.Hint($"<b>Clic</b> para recortar: {names[hoverPick]}");
                    else if (mirrorHint) UiKit.Hint(Separate ? "<b>Espejo (M):</b> cada pieza que cortes sale también del otro lado"
                                                             : "<b>Espejo (M):</b> dibujas y cortas media figura, y la otra mitad sale igual");
                    else if (Twin) UiKit.Hint("<b>Mantén el clic</b> y dibuja una pieza entera a un lado de la línea: la otra sale reflejada");
                    else if (Separate) UiKit.Hint(Adding ? "<b>Mantén el clic</b> y dibuja otra pieza en un lugar libre del cartón"
                                                         : "<b>Mantén el clic</b> y dibuja una pieza · después puedes sumar más");
                    else if (!decorationMode && mirrorMode) UiKit.Hint("<b>Mantén el clic</b> y dibuja media figura a un lado de la línea punteada, empezando y terminando junto a ella");
                    else UiKit.Hint(based
                        ? "<b>Mantén el clic</b> y dibuja la figura entera · lo de abajo se aplana para entrar en la base"
                        : decorationMode
                        ? "<b>Mantén el clic</b> y dibuja media figura, de abajo hacia arriba, a un lado de la línea del medio"
                        : accessoryMode
                        ? "<b>Mantén el clic</b> y dibuja el contorno del accesorio, o elige una forma del panel"
                        : "<b>Mantén el clic</b> y dibuja el contorno de tu criatura, o elige una forma del panel");
                    break;
                case State.Cut:
                    GUILayout.Label("Recorte", UiTheme.Heading);
                    float progress = Mathf.Clamp01(follower != null ? 1f - follower.Remaining / Mathf.Max(contourLength, 0.01f) : 0f);
                    ProgressBar(progress);
                    UiKit.Hint(Symmetric
                        ? "<b>Clic</b> dentro del círculo amarillo y corta tu mitad hasta arriba: la otra se corta sola"
                        : Twin
                        ? "<b>Clic</b> dentro del círculo amarillo y corta tu pieza hasta cerrarla: la del otro lado se corta sola"
                        : "<b>Clic</b> dentro del círculo amarillo y arrastra el cúter por la línea hasta cerrar la forma · puedes soltar y seguir desde donde quedaste");
                    break;
                case State.Done:
                    GUILayout.Label(EditingHoles ? AccessoryDraft.Editing.Name : accessoryMode ? "¡Pieza lista!" : "¡Recorte listo!", UiTheme.Heading);
                    if (precision >= 0f) GUILayout.Label($"Precisión del corte: {precision:0}%");
                    if (decorationMode)
                        GUILayout.Label(based ? "La base redonda se corta sola." : "Salen dos láminas iguales que se encastran en cruz.", RichLabel());
                    if (accessoryMode) DrawHolePanel();
                    else UiKit.Hint(decorationMode ? "Todo listo · <b>píntala</b> o llévala así a la mesa" : "Todo listo · sigue con <b>Siguiente</b>");
                    break;
            }

            if (state != State.Done)
            {
                GUILayout.Space(6);
                assist = UiTheme.LabeledSlider("Asistencia", assist, 0f, 1f, $"{assist * 100f:0}%", 110f);
                var sliderRect = GUILayoutUtility.GetLastRect();
                if (sliderRect.Contains(Event.current.mousePosition)) UiKit.Hint("<b>Asistencia:</b> 0% = a pulso · 100% = el cúter se pega a la línea");
            }

            GUILayout.FlexibleSpace();
            if (state == State.Cut && GUILayout.Button("Corte automático")) AutoCut();
            if (Adding && GUILayout.Button("Listo, sin más piezas")) FinishAdding();
            if (state == State.Done && Separate && !EditingHoles)
            {
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("+ Otra pieza", GUILayout.Height(30))) StartAnotherPiece();
                bool was = GUI.enabled;
                GUI.enabled = was && CanRemovePiece;
                if (GUILayout.Button("Quitar la última", GUILayout.Height(30))) RemoveLastPiece();
                GUI.enabled = was;
                GUILayout.EndHorizontal();
            }
            if ((state != State.Draw || Adding) && !EditingHoles && GUILayout.Button("Empezar de nuevo")) AskDiscard();

            if (EditingHoles)
            {
                if (GUILayout.Button(WebBridge.Safe("Listo  ▶"), GUILayout.Height(34))) FinishHoleEdit();
                if (GUILayout.Button(WebBridge.Safe("◀  Volver"))) LeaveHoleEdit();
            }
            else if (accessoryMode)
            {
                if (state == State.Done && GUILayout.Button(WebBridge.Safe("Siguiente  ▶"), GUILayout.Height(34))) NextForAccessory();
                if (GUILayout.Button(WebBridge.Safe("◀  Volver"))) CancelAccessory();
            }
            else if (decorationMode)
            {
                if (state == State.Done)
                {
                    if (GUILayout.Button(WebBridge.Safe("Pintar  ▶"), GUILayout.Height(34))) PaintDecoration();
                    if (GUILayout.Button(DecorationDraft.Final != null ? WebBridge.Safe("Encastrar en la mesa  ▶") : WebBridge.Safe("Encastrar sin pintar  ▶"), GUILayout.Height(34))) DecorationToTable();
                }
                if (GUILayout.Button(WebBridge.Safe("◀  Volver a la mesa")))
                {
                    if (DecorationDraft.Final == null) LeaveDecoration();
                    else UiKit.Confirm("Volver a la mesa", "La decoración que pintaste todavía no está en la mesa y se va a perder.", "Descartar", LeaveDecoration);
                }
            }
            else if (state == State.Done && GUILayout.Button(WebBridge.Safe("Siguiente  ▶"), GUILayout.Height(34)))
                SceneManager.LoadScene(SceneNames.Extrusion);
            GUILayout.EndArea();

            if (accessoryMode)
            {
                UiKit.ModeBanner(gs.x, EditingHoles ? "Recortando un accesorio" : "Haciendo un accesorio");
                if (EditingHoles && UiKit.TopTabs(gs.x, "Pintar", "Recortar", 1, out _) == 0) FinishHoleEdit();
            }
            else if (decorationMode) UiKit.ModeBanner(gs.x, "Haciendo una decoración");
            else
            {
                int step = UiKit.Stepper(gs.x, UiKit.StepCreate);
                if (step >= 0) GoStep(step);
            }
            UiKit.ScaleButtons(gs.x);
            int undoRedo = UiKit.UndoRedoButtons(gs.x, CanUndo, CanRedo);
            if (undoRedo == 0) UndoStep(); else if (undoRedo == 1) RedoStep();
            UiKit.EndUi();
        }

        /// <summary>Barra de progreso del corte.</summary>
        void ProgressBar(float t)
        {
            Rect r = GUILayoutUtility.GetRect(10f, 16f, GUILayout.ExpandWidth(true), GUILayout.Height(16f));
            if (Event.current.type == EventType.Repaint)
            {
                var prev = GUI.color;
                GUI.color = new Color(0.07f, 0.05f, 0.04f, 1f);
                GUI.DrawTexture(r, Texture2D.whiteTexture);
                GUI.color = UiTheme.Orange;
                GUI.DrawTexture(new Rect(r.x + 2f, r.y + 2f, (r.width - 4f) * t, r.height - 4f), Texture2D.whiteTexture);
                GUI.color = prev;
            }
            GUI.Label(r, $"{t * 100f:0}%", UiTheme.Centered);
        }

        void AskDiscard()
        {
            if (state == State.Done || Adding)
                UiKit.Confirm("Empezar de nuevo", "Se descarta este recorte y vuelves a dibujar desde un cartón limpio.", "Descartar", Discard);
            else Discard();
        }

        /// <summary>Un clic en el indicador de pasos.</summary>
        void GoStep(int step)
        {
            switch (step)
            {
                case UiKit.StepExtrude: if (state == State.Done) SceneManager.LoadScene(SceneNames.Extrusion); break;
                case UiKit.StepPaint: if (state == State.Done) SceneManager.LoadScene(SceneNames.Personalizar); break;
                case UiKit.StepTable: SceneManager.LoadScene(SceneNames.Mesa); break;
                case UiKit.StepMenu: SceneManager.LoadScene(SceneNames.Menu); break;
            }
        }

        GUIStyle richLabel;
        GUIStyle RichLabel()
        {
            if (richLabel == null) richLabel = new GUIStyle(GUI.skin.label) { richText = true, wordWrap = true };
            return richLabel;
        }
    }
}
