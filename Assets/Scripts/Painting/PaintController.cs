using System.Collections.Generic;
using System.IO;
using CardboardPets.Core;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace CardboardPets.Painting
{
    /// <summary>
    /// Prototipo 3 — Pintar la cara visible de la pieza recortada.
    /// El mouse se proyecta sobre el plano de la cara frontal -> UV -> sellos sobre PaintCanvas.
    /// Se puede pintar mientras el pincel (su radio) toque la pieza, aunque el centro del cursor quede fuera.
    /// </summary>
    public class PaintController : MonoBehaviour
    {
        enum Tool { Brush, Eraser, Picker }
        enum Tab { Paint, Accessories }

        [Header("Pieza")]
        public float creatureSize = 4f;
        public int canvasSize = 1024;

        [Header("Pincel")]
        public float radiusWorld = 0.12f;
        [Range(0f, 1f)] public float opacity = 1f;
        [Range(0f, 1f)] public float hardness = 0.7f;

        // Mismo grosor relativo que el visor de extrusión (0.25 sobre una pieza de 3 unidades).
        // Un accesorio recuerda el grosor (relativo a su tamaño) elegido en la extrusión.
        float Thickness => decorationMode ? piece.Thickness * PieceScale
                         : ActiveWork.IsAccessory ? AccessoryDraft.Thickness * creatureSize : ExtrusionDefaults.ThicknessFor(creatureSize);

        // Pintando una decoración: una sola pintura para las dos láminas cruzadas, con espejo si se quiere.
        bool decorationMode, decorationIsNew;
        DecorationData piece;
        bool mirror = true;
        GameObject axisGuide, previewPiece;
        LineRenderer mirrorRing;
        float PieceScale => creatureSize / DecorationStore.StandardSize;           // de la mesa a esta escena
        float AxisPx => sourceBounds.width * 0.5f * uvScale * canvas.Size;         // la línea del medio, en el lienzo

        static readonly string[] PresetNames = System.Array.FindAll(SampleShapes.Names, n => n != SampleShapes.Names[0]);

        Camera cam;
        GameObject creature;
        Mesh mesh;
        Material edgeMat, plainMat, paintMat, litPaintMat;          // paintMat: sin luces (para pintar); litPaintMat: con luces (vista previa)
        Color32[] basePixels;
        PaintCanvas canvas;
        ColorWheel wheel;
        LineRenderer cursorRing;
        AccessoryEditor accessories;
        Tab tab = Tab.Paint;

        List<Vector2> source;
        Rect sourceBounds;
        float uvScale;
        int sampleIndex;
        string status = "";

        Tool tool = Tool.Brush;
        bool holding, strokeOpen, hasLast;
        Vector2 lastPx;

        float yaw, pitch = 4f, dist = 9.5f;
        Vector2 pan;                                      // desplazamiento libre de la vista (derecha / arriba de la cámara)
        Rect panelRect;
        Vector2 panelScroll;
        string lastExport = "";

        Color Color => wheel.Color;

        // ------------------------------------------------------------------ Setup

        void Awake()
        {
            decorationMode = ActiveWork.IsDecoration;
            if (decorationMode)
            {
                piece = DecorationDraft.Piece;
                decorationIsNew = DecorationDraft.IsNew;
                mirror = !piece.Based;                        // una figura suelta suele ser despareja
            }
            AccessoryView.Flat = true;                       // aquí los accesorios se ven sin luces, igual que la pintura de la pieza
            cam = Camera.main;
            cam.orthographic = false;
            cam.fieldOfView = 30f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.10f, 0.075f, 0.06f);

            // La criatura flota en el centro; el fondo es el taller desenfocado (luces bokeh cálidas).
            CameraBackdrop.Create(cam, Scenery.Unlit(Scenery.CreateBokehBackdrop(4), Color.white), 60f, "BlurredWorkshop");

            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.50f, 0.43f, 0.37f);
            var light = FindFirstObjectByType<Light>();
            if (light != null)
            {
                light.type = LightType.Directional;
                light.color = new Color(1f, 0.92f, 0.80f);
                light.intensity = 0.95f;
                light.shadows = LightShadows.None;
                light.transform.rotation = Quaternion.Euler(25f, -15f, 0f);
            }
            // Contraluz suave para despegar la pieza del fondo.
            var rim = new GameObject("RimLight").AddComponent<Light>();
            rim.transform.SetParent(transform, false);
            rim.type = LightType.Directional;
            rim.color = new Color(1f, 0.70f, 0.45f);
            rim.intensity = 0.45f;
            rim.shadows = LightShadows.None;
            rim.transform.rotation = Quaternion.Euler(-20f, 160f, 0f);

            var baseTex = CardboardTextures.CreateFace(canvasSize, 11);
            basePixels = baseTex.GetPixels32();
            Destroy(baseTex);

            PrepareExistingPaint();
            if (ActiveWork.IsAccessory && AccessoryDraft.Editing != null)
                accessoryName = AccessoryDraft.Editing.Name == AccessoryStore.DefaultName ? "" : AccessoryDraft.Editing.Name;
            // Editando una criatura: sus accesorios pasan al editor (una sola vez; después ya viven en memoria).
            if (EditSession.Active && !ActiveWork.IsAccessory && EditSession.ConsumeInit()) EditSession.LoadPlaced(creatureSize);

            plainMat = CardboardTextures.LitMaterial(CardboardTextures.CreateFace(512, 11));
            edgeMat = CardboardTextures.LitMaterial(CardboardTextures.CreateEdge());

            wheel = new ColorWheel();
            wheel.SetColor(new Color(0.88f, 0.18f, 0.16f));
            cursorRing = MakeRing();

            sampleIndex = ActiveWork.HasShape ? 0 : 3;
            LoadShape(sampleIndex);
            if (decorationMode) BuildMirrorGuides();
        }

        /// <summary>La línea del medio (en cruz, por ahí cruza la otra lámina) y el segundo aro del pincel.</summary>
        void BuildMirrorGuides()
        {
            axisGuide = new GameObject("AxisGuide");
            axisGuide.transform.SetParent(transform, false);
            var ink = CardboardTextures.UnlitMaterial(Color.white);
            const float dash = 0.12f, gap = 0.09f;
            float z = -Thickness * 0.5f - 0.015f;
            for (float y = sourceBounds.yMin; y < sourceBounds.yMax; y += dash + gap)
            {
                var line = new GameObject("Dash").AddComponent<LineRenderer>();
                line.transform.SetParent(axisGuide.transform, false);
                line.sharedMaterial = ink;
                line.useWorldSpace = true;
                line.positionCount = 2;
                line.startWidth = line.endWidth = 0.018f;
                line.startColor = line.endColor = new Color(0.22f, 0.12f, 0.05f, 0.5f);
                line.SetPosition(0, new Vector3(sourceBounds.center.x, y, z));
                line.SetPosition(1, new Vector3(sourceBounds.center.x, Mathf.Min(sourceBounds.yMax, y + dash), z));
            }
            mirrorRing = MakeRing();
        }

        /// <summary>
        /// Si se repinta algo que ya existe (una criatura de la mesa o un accesorio de la bandeja) y no se guardó su capa de
        /// pintura, se reconstruye a partir de su cara. Así se puede borrar y retocar como cualquier otra pintura.
        /// </summary>
        void PrepareExistingPaint()
        {
            Texture2D face = null;
            bool need = false;
            if (ActiveWork.IsAccessory)
            {
                var ed = AccessoryDraft.Editing;
                if (ed != null && ed.Face != null && AccessoryDraft.Layer == null) { face = ed.Face; need = true; }
            }
            else if (EditSession.Active && EditSession.Editing.Face != null && PaintStore.Layer == null)
            {
                face = EditSession.Editing.Face;
                need = true;
            }
            if (!need) return;

            var layer = PaintCanvas.ExtractLayer(ResampleFace(face, canvasSize), basePixels);
            ActiveWork.SavePaint(layer, canvasSize, face);
        }

        static Color32[] ResampleFace(Texture2D face, int size)
        {
            if (face.width == size && face.height == size && face.isReadable) return face.GetPixels32();
            var px = new Color32[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                    px[y * size + x] = face.GetPixelBilinear((x + 0.5f) / size, (y + 0.5f) / size);
            return px;
        }

        LineRenderer MakeRing()
        {
            var go = new GameObject("BrushRing");
            go.transform.SetParent(transform, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.sharedMaterial = CardboardTextures.UnlitMaterial(Color.white);
            lr.useWorldSpace = true;
            lr.loop = true;
            lr.positionCount = 48;
            lr.startWidth = lr.endWidth = 0.025f;
            lr.enabled = false;
            return lr;
        }

        void LoadShape(int index)
        {
            sampleIndex = index;
            List<Vector2> poly = index == 0 && ActiveWork.HasShape
                ? new List<Vector2>(ActiveWork.Shape)
                : SampleShapes.Get(Mathf.Max(1, index));

            if (!PolygonUtils.TryClean(poly, 0.0005f, 1e-4f, out var clean, out string err))
            {
                status = "Silueta inválida: " + err;
                return;
            }
            source = PolygonUtils.NormalizeToBase(clean, creatureSize);
            sourceBounds = PolygonUtils.Bounds(source);
            uvScale = 1f / Mathf.Max(sourceBounds.width, sourceBounds.height);

            if (creature == null)
            {
                creature = new GameObject("PaintablePiece");
                creature.AddComponent<MeshFilter>();
                creature.AddComponent<MeshRenderer>();
            }
            if (mesh != null) Destroy(mesh);
            mesh = CardboardMeshBuilder.Build(source, Thickness);
            creature.GetComponent<MeshFilter>().sharedMesh = mesh;

            // Lienzo: retoma la pintura previa solo para la pieza del taller.
            Color32[] existing = index == 0 && ActiveWork.PaintLayer != null && ActiveWork.PaintSize == canvasSize
                ? ActiveWork.PaintLayer : null;
            canvas = new PaintCanvas(canvasSize, basePixels, existing);
            if (paintMat == null) paintMat = CardboardTextures.FlatPaintedMaterial(canvas.Texture);
            else paintMat.mainTexture = canvas.Texture;
            if (litPaintMat != null) litPaintMat.mainTexture = canvas.Texture;

            creature.GetComponent<MeshRenderer>().sharedMaterials = new[] { paintMat, edgeMat, plainMat };
            status = index == 0 ? "" : "Silueta de prueba (no se guarda para el taller).";

            // Los accesorios viven pegados a esta criatura: si la silueta cambia por una de prueba, se descartan.
            if (index != 0) AccessoryStore.ClearPlaced();
            RecreateAccessories();
        }

        void RecreateAccessories()
        {
            if (ActiveWork.IsAccessory || decorationMode) return;     // fabricando un accesorio o una decoración: sin accesorios pegados
            if (accessories != null) accessories.Dispose();
            accessories = new AccessoryEditor(cam, creature.transform, creatureSize, sourceBounds.height, Thickness);
            accessories.BeforeLeave = SaveToStore;
            accessories.EditRequested = BeginEditAccessory;
            if (tab == Tab.Accessories) accessories.Enter(yaw, pitch, dist);
        }

        void SetTab(Tab t)
        {
            if (t == tab || accessories == null) return;
            if (strokeOpen) { canvas.EndStroke(); strokeOpen = false; }
            holding = false;
            if (t == Tab.Accessories) accessories.Enter(yaw, pitch, dist);
            else { accessories.SyncAll(); accessories.Exit(); }
            tab = t;
        }

        // Tras guardar un accesorio se limpia el borrador; sin esto OnDestroy guardaría su lienzo como la
        // pintura de la criatura (ya no sería "contexto accesorio") y la criatura saldría pintada igual.
        bool skipSaveOnLeave;

        void SaveToStore()
        {
            if (skipSaveOnLeave) return;
            if (sampleIndex == 0 && canvas != null) ActiveWork.SavePaint(canvas.Layer, canvas.Size, canvas.Texture);
        }

        void OnDestroy()
        {
            AccessoryView.Flat = false;                      // en la mesa y en las demás escenas, con las luces de la sala
            SaveToStore();
            if (decorationMode) DecorationDraft.Painting = false;
            if (wheel != null) wheel.Destroy();
        }

        // ------------------------------------------------------------------ Entrada

        bool PointerOverPanel()
        {
            Vector2 gui = new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y) / UiKit.GuiScale;
            return panelRect.Contains(gui) || UiKit.PointerBlocked(Input.mousePosition);
        }

        /// <summary>Proyecta el mouse sobre el plano de la cara frontal (z = -grosor/2).</summary>
        bool TryPickPlane(out Vector3 point)
        {
            point = default;
            var ray = cam.ScreenPointToRay(Input.mousePosition);
            if (ray.direction.z <= 1e-4f) return false;
            float t = (-Thickness * 0.5f - ray.origin.z) / ray.direction.z;
            if (t < 0f) return false;
            point = ray.origin + ray.direction * t;
            return true;
        }

        /// <summary>¿El pincel (con su radio) toca la pieza? El centro del cursor puede estar fuera de la silueta.</summary>
        bool BrushTouchesPiece(Vector3 p)
        {
            return PolygonUtils.DistanceToPolygon(source, p) <= radiusWorld;
        }

        Vector2 ToPixel(Vector3 p) =>
            new Vector2((p.x - sourceBounds.xMin) * uvScale, (p.y - sourceBounds.yMin) * uvScale) * canvas.Size;

        float RadiusPx => radiusWorld / creatureSize * canvas.Size;

        void Update()
        {
            if (canvas == null) return;
            if (previewing) { UpdatePreview(); return; }
            if (tab == Tab.Accessories && accessories != null)
            {
                cursorRing.enabled = false;
                accessories.Tick(PointerOverPanel(), Time.deltaTime);
                return;
            }
            HandleShortcuts();
            UpdateCamera();
            if (axisGuide != null) axisGuide.SetActive(!piece.Based || mirror);

            bool overUi = PointerOverPanel();
            Vector3 pt = default;
            bool onPlane = !overUi && TryPickPlane(out pt);
            bool canPaint = onPlane && BrushTouchesPiece(pt);
            UpdateRing(canPaint, pt);

            // Mientras se arrastra el selector de color no se pinta (y al revés: pintando, la rueda no responde).
            if (wheel.Dragging)
            {
                if (strokeOpen) { canvas.EndStroke(); strokeOpen = false; }
                holding = false;
                hasLast = false;
            }
            wheel.Locked = holding;

            // Gotero: con Ctrl apretado (o con la herramienta, tecla I). Toma el color pintado bajo el cursor.
            bool ctrlHeld = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
            bool picking = !overUi && Input.GetMouseButtonDown(0) && (tool == Tool.Picker || ctrlHeld);
            if (picking)
            {
                if (onPlane && PolygonUtils.DistanceToPolygon(source, pt) <= 1e-4f) PickColorAt(pt);
                if (tool == Tool.Picker) tool = Tool.Brush;
            }
            else if (!overUi && !wheel.Dragging && Input.GetMouseButtonDown(0) && tool != Tool.Picker)
            {
                holding = true;
                hasLast = false;
            }

            if (holding && Input.GetMouseButton(0))
            {
                if (canPaint)
                {
                    if (!strokeOpen) { canvas.BeginStroke(); strokeOpen = true; }
                    Vector2 px = ToPixel(pt);
                    DoStamp(hasLast ? lastPx : px, px);
                    lastPx = px;
                    hasLast = true;
                }
                else hasLast = false;
            }

            if (Input.GetMouseButtonUp(0))
            {
                if (strokeOpen)
                {
                    canvas.EndStroke();
                    strokeOpen = false;
                    if (tool == Tool.Brush) ColorHistory.Add(Color);          // recuerda el color usado
                }
                holding = false;
                hasLast = false;
            }

            canvas.Apply();
        }

        /// <summary>Gotero: el color de la pintura bajo el cursor (si ahí hay cartón sin pintar, el color del cartón).</summary>
        void PickColorAt(Vector3 pt)
        {
            Vector2 px = ToPixel(pt);
            int x = Mathf.Clamp((int)px.x, 0, canvas.Size - 1), y = Mathf.Clamp((int)px.y, 0, canvas.Size - 1);
            Color32 paint = canvas.PixelAt(x, y);
            Color32 c = paint.a > 8 ? paint : canvas.FinalAt(x, y);
            wheel.SetColor(new Color32(c.r, c.g, c.b, 255));
        }

        void DoStamp(Vector2 from, Vector2 to)
        {
            bool erase = tool == Tool.Eraser;
            canvas.StampSegment(from, to, RadiusPx, Color, opacity, hardness, erase);
            if (decorationMode && mirror)
                canvas.StampSegment(Mirrored(from), Mirrored(to), RadiusPx, Color, opacity, hardness, erase);
        }

        Vector2 Mirrored(Vector2 px) => new Vector2(2f * AxisPx - px.x, px.y);

        void HandleShortcuts()
        {
            if (Input.GetKeyDown(KeyCode.B)) tool = Tool.Brush;
            if (Input.GetKeyDown(KeyCode.E)) tool = Tool.Eraser;
            if (Input.GetKeyDown(KeyCode.I)) tool = Tool.Picker;
            if (decorationMode && Input.GetKeyDown(KeyCode.M)) mirror = !mirror;
            if (Input.GetKeyDown(KeyCode.LeftBracket)) radiusWorld = Mathf.Max(0.02f, radiusWorld * 0.8f);
            if (Input.GetKeyDown(KeyCode.RightBracket)) radiusWorld = Mathf.Min(0.6f, radiusWorld * 1.25f);
            if (Input.GetKeyDown(KeyCode.F)) { yaw = 0f; pitch = 4f; dist = 9.5f; pan = Vector2.zero; }

            bool ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
            if (ctrl && Input.GetKeyDown(KeyCode.Z)) canvas.Undo();
            if (ctrl && Input.GetKeyDown(KeyCode.Y)) canvas.Redo();
        }

        void UpdateCamera()
        {
            if (Input.GetMouseButton(1) && !PointerOverPanel())
            {
                if (!(Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)))      // con Mayús es desplazar, no orbitar
                    yaw = Mathf.Clamp(yaw + Input.GetAxis("Mouse X") * 3f, -70f, 70f);
                if (!(Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)))
                    pitch = Mathf.Clamp(pitch - Input.GetAxis("Mouse Y") * 3f, -45f, 60f);
            }
            if (!PointerOverPanel()) dist = Mathf.Clamp(dist - Input.mouseScrollDelta.y * 0.6f, 4f, 16f);

            // Mover la criatura libremente: botón central + arrastrar (o Mayús + clic derecho + arrastrar).
            bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            if (!PointerOverPanel() && (Input.GetMouseButton(2) || (shift && Input.GetMouseButton(1))))
            {
                float k = dist * 0.0021f;                                  // más lejos, más rápido (sigue al cursor)
                pan.x = Mathf.Clamp(pan.x - Input.GetAxis("Mouse X") * k * 4f, -9f, 9f);
                pan.y = Mathf.Clamp(pan.y - Input.GetAxis("Mouse Y") * k * 4f, -9f, 9f);
            }

            Vector3 target = new Vector3(0f, sourceBounds.height * 0.5f, 0f);
            Quaternion rot = Quaternion.Euler(pitch, yaw, 0f);
            target += rot * new Vector3(pan.x, pan.y, 0f);
            Vector3 pos = target - rot * Vector3.forward * dist;
            pos -= rot * Vector3.right * (1.7f * UiTheme.PanelOpenAmount);    // a la derecha del panel; centrada si el panel está plegado
            cam.transform.SetPositionAndRotation(pos, rot);
        }

        void UpdateRing(bool visible, Vector3 point)
        {
            cursorRing.enabled = visible;
            if (mirrorRing != null) mirrorRing.enabled = visible && mirror && Mathf.Abs(point.x - sourceBounds.center.x) > 0.03f;
            if (!visible) return;

            Vector3 center = new Vector3(point.x, point.y, -Thickness * 0.5f - 0.02f);
            float lum = 0.299f * Color.r + 0.587f * Color.g + 0.114f * Color.b;
            Color ringColor = (tool == Tool.Eraser || lum < 0.5f) ? Color.white : new Color(0.1f, 0.1f, 0.1f);
            cursorRing.startColor = cursorRing.endColor = ringColor;

            for (int i = 0; i < 48; i++)
            {
                float a = i / 48f * Mathf.PI * 2f;
                cursorRing.SetPosition(i, center + new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f) * radiusWorld);
            }

            if (mirrorRing == null) return;
            ringColor.a = 0.4f;
            mirrorRing.startColor = mirrorRing.endColor = ringColor;
            for (int i = 0; i < 48; i++)
            {
                Vector3 p = cursorRing.GetPosition(i);
                mirrorRing.SetPosition(i, new Vector3(2f * sourceBounds.center.x - p.x, p.y, p.z));
            }
        }

        // ------------------------------------------------------------------ UI

        // ------------------------------------------------------------------ Interfaz

        string hexText = "";
        Texture2D brushPreview;
        int brushPreviewKey;

        void OnGUI()
        {
            float s = UiKit.GuiScale;
            GUI.matrix = Matrix4x4.Scale(new Vector3(s, s, 1f));
            UiKit.BeginUi();
            Vector2 gs = UiKit.ScreenGui;
            if (previewing) { DrawPreviewUI(s); UiKit.ScaleButtons(gs.x); UiKit.EndUi(); return; }

            if (!string.IsNullOrEmpty(status) && Event.current.type == EventType.Layout) { UiKit.Toast(status, 3.5f); status = ""; }

            bool onAccessories = tab == Tab.Accessories && accessories != null;
            if (onAccessories) accessories.SetHint(); else SetPaintHint();          // primero la general: lo que se señale después la reemplaza
            float panelH = onAccessories ? 236f : Mathf.Min(660f, gs.y - 62f);
            panelRect = new Rect(10, 52, 330, panelH);

            UiTheme.BeginPanel(ref panelRect, decorationMode ? "Decoración · Pintura" : ActiveWork.IsAccessory ? "Accesorios · Pintura" : "Personalizar a tu criatura", 10f, 34f, 42f);
            panelScroll = GUILayout.BeginScrollView(panelScroll);

            if (accessories != null)
            {
                GUILayout.BeginHorizontal();
                if (GUILayout.Toggle(tab == Tab.Paint, "Pintar", GUI.skin.button, GUILayout.Height(28))) SetTab(Tab.Paint);
                if (GUILayout.Toggle(tab == Tab.Accessories, "Accesorios", GUI.skin.button, GUILayout.Height(28))) SetTab(Tab.Accessories);
                GUILayout.EndHorizontal();
                GUILayout.Space(4);
            }

            if (onAccessories) { accessories.PanelRect = panelRect; accessories.GuiScale = s; accessories.DrawPanel(); }
            else DrawPaintPanel();

            GUILayout.Space(8);
            DrawFooter();
            GUILayout.EndScrollView();
            GUILayout.EndArea();

            // Indicador de pasos (o la etiqueta del modo), tamaño de la interfaz y deshacer / rehacer arriba a la derecha.
            DrawTopBar(gs, onAccessories);
            UiKit.ScaleButtons(gs.x);
            int ur = UiKit.UndoRedoButtons(gs.x,
                onAccessories ? accessories.CanUndo : canvas.CanUndo,
                onAccessories ? accessories.CanRedo : canvas.CanRedo);
            if (ur == 0) { if (onAccessories) accessories.Undo(); else canvas.Undo(); }
            else if (ur == 1) { if (onAccessories) accessories.Redo(); else canvas.Redo(); }

            if (onAccessories)
            {
                accessories.DrawBottomTray(gs.x, gs.y);
                accessories.DrawFloatingBar(gs.x, gs.y);
                accessories.DrawOverlay();                            // miniatura que se arrastra desde la bandeja
            }
            UiKit.EndUi();
        }

        void DrawTopBar(Vector2 gs, bool onAccessories)
        {
            if (decorationMode)
            {
                UiKit.ModeBanner(gs.x, decorationIsNew ? "Pintando una decoración" : "Repintando una decoración");
                return;
            }
            if (ActiveWork.IsAccessory)
            {
                UiKit.ModeBanner(gs.x, AccessoryDraft.Editing != null ? "Repintando un accesorio" : "Haciendo un accesorio");
                return;
            }
            if (EditSession.Active)
            {
                UiKit.ModeBanner(gs.x, "Editando a «" + EditSession.Editing.Name + "»");
                return;
            }
            int step = UiKit.Stepper(gs.x, UiKit.StepPaint);
            if (step < 0) return;
            SaveToStore();
            if (accessories != null) accessories.SyncAll();
            SceneManager.LoadScene(UiKit.SceneForStep(step));
        }

        void SetPaintHint()
        {
            switch (tool)
            {
                case Tool.Eraser:
                    UiKit.Hint("<b>Clic</b> borrar pintura · <b>[ ]</b> tamaño · <b>Clic der</b> orbitar · <b>Clic central</b> mover · <b>Rueda</b> zoom");
                    break;
                case Tool.Picker:
                    UiKit.Hint("<b>Clic</b> sobre la pintura para copiar su color");
                    break;
                default:
                    UiKit.Hint(decorationMode
                        ? "<b>Clic</b> pintar · <b>M</b> espejo · <b>Ctrl+clic</b> copiar color · <b>Clic der</b> orbitar · <b>Rueda</b> zoom · <b>F</b> vista"
                        : "<b>Clic</b> pintar · <b>Ctrl+clic</b> copiar color · <b>Clic der</b> orbitar · <b>Clic central</b> mover · <b>Rueda</b> zoom · <b>F</b> vista");
                    break;
            }
        }

        /// <summary>Herramientas con icono, color (rueda, últimos colores, hex), pincel y siluetas de prueba.</summary>
        void DrawPaintPanel()
        {
            GUILayout.BeginHorizontal();
            if (UiKit.IconButtonLayout(UiIcon.Brush, tool == Tool.Brush, "Pincel", "B", 44f)) tool = Tool.Brush;
            if (UiKit.IconButtonLayout(UiIcon.Eraser, tool == Tool.Eraser, "Borrador", "E", 44f)) tool = Tool.Eraser;
            if (UiKit.IconButtonLayout(UiIcon.Picker, tool == Tool.Picker, "Gotero: copia un color de la pintura (o Ctrl + clic)", "I", 44f)) tool = Tool.Picker;
            if (UiKit.IconButtonLayout(UiIcon.Fill, false, "Rellenar toda la pieza con el color actual", null, 44f))
            {
                canvas.FillAll(Color, opacity, false);
                ColorHistory.Add(Color);
            }
            if (UiKit.IconButtonLayout(UiIcon.Trash, false, "Borrar toda la pintura", null, 44f))
                UiKit.Confirm("Borrar toda la pintura", "Se quita toda la pintura de esta pieza (puedes deshacerlo con Ctrl+Z).", "Borrar", () => { canvas.FillAll(Color, 1f, true); UiKit.Toast("Pintura borrada"); });
            GUILayout.EndHorizontal();

            if (decorationMode)
            {
                mirror = GUILayout.Toggle(mirror, mirror ? "Espejo: sí  (M)" : "Espejo: no  (M)", GUI.skin.button, GUILayout.Height(28));
                if (GUILayoutUtility.GetLastRect().Contains(Event.current.mousePosition))
                    UiKit.Hint("Con el <b>espejo</b>, lo que pintas de un lado sale igual del otro");
            }

            GUILayout.Space(2);
            // Rueda de color con los últimos colores usados al lado.
            GUILayout.BeginHorizontal();
            if (wheel.OnGUI(170f)) tool = Tool.Brush;
            GUILayout.Space(6);
            GUILayout.BeginVertical(GUILayout.Width(104));
            GUILayout.Label("Últimos colores", UiTheme.Hint);
            DrawRecentColors();
            GUILayout.EndVertical();
            GUILayout.EndHorizontal();

            // Color actual y su código hexadecimal (se puede escribir).
            GUILayout.BeginHorizontal();
            var p2 = GUI.backgroundColor;
            GUI.backgroundColor = Color;
            GUILayout.Button(GUIContent.none, UiTheme.Swatch, GUILayout.Height(26), GUILayout.Width(60));
            GUI.backgroundColor = p2;
            GUI.SetNextControlName("hexField");
            bool editing = GUI.GetNameOfFocusedControl() == "hexField";
            if (!editing) hexText = "#" + ColorUtility.ToHtmlStringRGB(Color);
            string typed = GUILayout.TextField(hexText, 7, GUILayout.Height(26));
            if (typed != hexText)
            {
                hexText = typed;
                string t = typed.TrimStart('#');
                if (t.Length == 6 && ColorUtility.TryParseHtmlString("#" + t, out Color parsed)) { wheel.SetColor(parsed); tool = Tool.Brush; }
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(4);
            GUILayout.BeginHorizontal();
            GUILayout.BeginVertical();
            radiusWorld = Slider("Tamaño", radiusWorld, 0.02f, 0.6f, $"{radiusWorld * 100f:0}");
            opacity = Slider("Opacidad", opacity, 0.05f, 1f, $"{opacity * 100f:0}%");
            hardness = Slider("Dureza", hardness, 0f, 1f, $"{hardness * 100f:0}%");
            GUILayout.EndVertical();
            DrawBrushPreview();
            GUILayout.EndHorizontal();

            if (!decorationMode && (!ActiveWork.HasShape || sampleIndex != 0))
            {
                GUILayout.Space(4);
                GUILayout.Label("Silueta de prueba", UiTheme.Heading);
                int pick = GUILayout.SelectionGrid(-1, PresetNames, 3);
                if (pick >= 0) LoadShape(pick + 1);
            }
        }

        /// <summary>Cuadro con cómo se verá el pincel (tamaño, dureza, opacidad y color).</summary>
        void DrawBrushPreview()
        {
            const int N = 56;
            Rect r = GUILayoutUtility.GetRect(N, N, GUILayout.Width(N), GUILayout.Height(N));
            r.y += 4f;
            Color c = Color;
            int key = Mathf.RoundToInt(radiusWorld * 1000f) * 7919 + Mathf.RoundToInt(hardness * 100f) * 131 + Mathf.RoundToInt(opacity * 100f) * 17
                      + (int)(c.r * 255f) * 3 + (int)(c.g * 255f) * 5 + (int)(c.b * 255f) * 11;
            if (brushPreview == null || key != brushPreviewKey)
            {
                if (brushPreview == null)
                    brushPreview = new Texture2D(N, N, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
                brushPreviewKey = key;
                var px = new Color32[N * N];
                float radius = Mathf.Lerp(3f, N * 0.5f - 2f, Mathf.InverseLerp(0.02f, 0.6f, radiusWorld));
                for (int y = 0; y < N; y++)
                    for (int x = 0; x < N; x++)
                    {
                        float d = Mathf.Sqrt((x + 0.5f - N * 0.5f) * (x + 0.5f - N * 0.5f) + (y + 0.5f - N * 0.5f) * (y + 0.5f - N * 0.5f)) / radius;
                        float f = d >= 1f ? 0f : d <= hardness ? 1f : Mathf.SmoothStep(0f, 1f, (1f - d) / Mathf.Max(1e-3f, 1f - hardness));
                        float a = f * opacity * Mathf.Clamp01((1f - d) * radius);
                        px[y * N + x] = new Color(c.r, c.g, c.b, a);
                    }
                brushPreview.SetPixels32(px);
                brushPreview.Apply(false);
            }
            if (Event.current.type == EventType.Repaint)
            {
                GUI.DrawTexture(r, UiTheme.Slot.normal.background, ScaleMode.StretchToFill, true);
                var prev = GUI.color;
                GUI.color = new Color(0.78f, 0.60f, 0.39f, 1f);                  // el cartón de debajo
                GUI.DrawTexture(new Rect(r.x + 3f, r.y + 3f, r.width - 6f, r.height - 6f), Texture2D.whiteTexture);
                GUI.color = prev;
                GUI.DrawTexture(r, brushPreview, ScaleMode.ScaleToFit, true);
            }
            if (r.Contains(Event.current.mousePosition)) UiKit.Hint("Así queda el pincel: tamaño, dureza y opacidad");
        }

        void DrawFooter()
        {
            if (decorationMode)
            {
                if (GUILayout.Button(decorationIsNew ? WebBridge.Safe("Siguiente  ▶") : WebBridge.Safe("Guardar cambios  ▶"), GUILayout.Height(34))) StartPreview();
                if (GUILayout.Button(decorationIsNew ? WebBridge.Safe("◀  Volver") : WebBridge.Safe("◀  Cancelar y volver a la mesa"))) LeaveDecorationPaint();
                return;
            }
            if (ActiveWork.IsAccessory)
            {
                // Fabricando un accesorio: se le pone nombre y se guarda en la bandeja.
                GUILayout.Label(AccessoryDraft.Editing != null ? "Nombre del accesorio" : "Nombre del accesorio", UiTheme.Heading);
                // Empieza vacío; si se deja así, el accesorio se llama "Accesorio".
                accessoryName = UiTheme.NameFieldLayout(accessoryName, WebBridge.Safe("Ponle un nombre…"), 20, "accessoryName");
                if (AccessoryDraft.Editing != null)
                {
                    if (GUILayout.Button(WebBridge.Safe("Guardar cambios  ▶"), GUILayout.Height(34))) SaveAccessory();
                    if (GUILayout.Button(WebBridge.Safe("◀  Cancelar y volver"))) CancelAccessoryEdit();
                }
                else
                {
                    if (GUILayout.Button(WebBridge.Safe("Guardar accesorio  ▶"), GUILayout.Height(34))) SaveAccessory();
                    if (GUILayout.Button(WebBridge.Safe("◀  Volver"))) { SaveToStore(); SceneManager.LoadScene(SceneNames.Extrusion); }
                }
                return;
            }
            if (GUILayout.Button(EditSession.Active ? WebBridge.Safe("Guardar cambios  ▶") : WebBridge.Safe("Siguiente  ▶"), GUILayout.Height(34))) StartPreview();
            if (EditSession.Active)
            {
                // Editando una criatura de la mesa: volver cancela los cambios.
                if (GUILayout.Button(WebBridge.Safe("◀  Cancelar y volver a la mesa"))) CancelEdit();
            }
            else if (GUILayout.Button(WebBridge.Safe("◀  Volver"))) { SaveToStore(); accessories.SyncAll(); SceneManager.LoadScene(SceneNames.Extrusion); }
        }

        // ------------------------------------------------------------------ Vista previa / entrega a la mesa

        bool previewing;
        float previewT;
        GameObject previewShadow;
        string creatureName = "";
        bool focusName;

        string accessoryName = "";

        /// <summary>Volver: al taller (si es nueva; la pintura se conserva) o a la mesa sin cambiarla.</summary>
        void LeaveDecorationPaint()
        {
            if (decorationIsNew) SaveToStore();
            skipSaveOnLeave = true;
            if (decorationIsNew)
            {
                DecorationDraft.Painting = false;
                SceneManager.LoadScene(SceneNames.Recorte);
            }
            else
            {
                DecorationDraft.Clear();
                SceneManager.LoadScene(SceneNames.Mesa);
            }
        }

        /// <summary>Desde la bandeja: repintar un accesorio que ya existe (abre la misma pantalla que para uno nuevo).</summary>
        void BeginEditAccessory(AccessoryData d)
        {
            accessories.SyncAll();
            SaveToStore();                                       // la pintura de la criatura queda en su puente...
            skipSaveOnLeave = true;                              // ...y al salir no se guarda por encima del accesorio
            AccessoryDraft.BeginEdit(d);
            SceneManager.LoadScene(SceneNames.Personalizar);
        }

        void CancelAccessoryEdit()
        {
            skipSaveOnLeave = true;
            AccessoryDraft.Clear();
            SceneManager.LoadScene(SceneNames.Personalizar);
        }

        /// <summary>Guarda el accesorio pintado en la bandeja y vuelve a personalizar la criatura.</summary>
        void SaveAccessory()
        {
            if (strokeOpen) { canvas.EndStroke(); strokeOpen = false; }
            canvas.Apply();
            SaveToStore();
            var face = Instantiate(canvas.Texture);
            face.name = "AccessoryFace";
            if (AccessoryDraft.Editing != null) AccessoryStore.Update(AccessoryDraft.Editing, accessoryName, face, AccessoryDraft.Thickness);
            else AccessoryStore.Add(source, accessoryName, face, AccessoryDraft.Thickness);
            AccessoryDraft.Clear();
            skipSaveOnLeave = true;
            SaveSystem.Save();
            SceneManager.LoadScene(SceneNames.Personalizar);
        }

        void StartPreview()
        {
            if (strokeOpen) { canvas.EndStroke(); strokeOpen = false; }
            holding = false;
            cursorRing.enabled = false;
            accessories?.SyncAll();
            accessories?.Exit();
            previewing = true;
            previewT = 0f;
            // El campo de nombre empieza vacío (al editar, con el nombre que ya tenía, salvo el genérico).
            creatureName = EditSession.Active && EditSession.Editing.Name != CreatureStore.DefaultName ? EditSession.Editing.Name : "";
            focusName = true;                                    // y listo para escribir
            if (previewShadow == null) previewShadow = BlobShadow.Create("PreviewShadow");
            previewShadow.SetActive(true);
            canvas.Apply();
            if (decorationMode) { ShowAssembled(); return; }

            // La vista previa gira en el aire con luces: ahí la cara sí recibe luz, como en la mesa.
            if (litPaintMat == null) litPaintMat = CardboardTextures.PaintedMaterial(canvas.Texture);
            else litPaintMat.mainTexture = canvas.Texture;
            creature.GetComponent<MeshRenderer>().sharedMaterials = new[] { litPaintMat, edgeMat, plainMat };
        }

        /// <summary>La vista previa de una decoración: las dos láminas ya cruzadas, con la pintura puesta.</summary>
        void ShowAssembled()
        {
            creature.SetActive(false);
            axisGuide.SetActive(false);
            mirrorRing.enabled = false;
            var data = new DecorationData { Half = piece.Half, Outline = piece.Outline, Thickness = piece.Thickness, Face = canvas.Texture };
            previewPiece = DecorationView.Build(data, null, edgeMat, plainMat, 0);
            previewPiece.transform.localScale = Vector3.one * PieceScale;
        }

        void EndPreview()
        {
            previewing = false;
            if (decorationMode)
            {
                Destroy(previewPiece);
                creature.SetActive(true);
                axisGuide.SetActive(!piece.Based || mirror);
            }
            creature.GetComponent<MeshRenderer>().sharedMaterials = new[] { paintMat, edgeMat, plainMat };      // de nuevo sin luces para seguir pintando
            creature.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            if (previewShadow != null) previewShadow.SetActive(false);
        }

        void UpdatePreview()
        {
            previewT += Time.deltaTime;
            if (decorationMode) { UpdateDecorationPreview(); return; }
            float lift = 0.9f + 0.18f * Mathf.Sin(previewT * 1.6f);
            creature.transform.SetPositionAndRotation(new Vector3(0f, lift, 0f), Quaternion.Euler(0f, previewT * 40f, 0f));

            Vector3 target = new Vector3(0f, lift + sourceBounds.height * 0.35f, 0f);
            Quaternion rot = Quaternion.Euler(12f, 0f, 0f);
            cam.transform.SetPositionAndRotation(target - rot * Vector3.forward * (creatureSize * 2.6f), rot);

            float k = Mathf.InverseLerp(0.72f, 1.08f, lift);
            BlobShadow.Place(previewShadow, new Vector3(0f, 0.01f, 0f),
                             creatureSize * 0.42f * Mathf.Lerp(1.05f, 0.9f, k), Mathf.Lerp(0.42f, 0.3f, k));
        }

        void UpdateDecorationPreview()
        {
            float lift = 0.35f + 0.1f * Mathf.Sin(previewT * 1.6f);
            previewPiece.transform.SetPositionAndRotation(new Vector3(0f, lift, 0f), Quaternion.Euler(0f, 30f + previewT * 40f, 0f));

            Vector3 target = new Vector3(0f, 0.35f + sourceBounds.height * 0.45f, 0f);
            Quaternion rot = Quaternion.Euler(12f, 0f, 0f);
            cam.transform.SetPositionAndRotation(target - rot * Vector3.forward * (creatureSize * 3f), rot);
            float shadow = piece.Based ? piece.BaseRadius * PieceScale * 1.15f : sourceBounds.width * 0.48f;
            BlobShadow.Place(previewShadow, new Vector3(0f, 0.01f, 0f), shadow, 0.36f);
        }

        void DrawPreviewUI(float s)
        {
            panelRect = Rect.zero;
            float w = Screen.width / s, h = Screen.height / s;

            GUI.Label(new Rect(0, 18, w, 40), decorationMode ? "Vista previa de tu decoración" : "Vista previa de tu criatura", UiTheme.Title);

            if (!decorationMode)
            {
                // Nombre de la criatura (aparecerá sobre ella en la mesa)
                GUI.Label(new Rect(w * 0.5f - 160, h - 108, 320, 22), "Nombre de tu criatura (opcional)", UiTheme.Centered);
                creatureName = UiTheme.NameField(new Rect(w * 0.5f - 150, h - 82, 300, 34), creatureName, WebBridge.Safe("Ponle un nombre…"), 20, "creatureName");
                if (focusName && Event.current.type == EventType.Repaint) { GUI.FocusControl("creatureName"); focusName = false; }
            }

            bool back = decorationMode ? !decorationIsNew : EditSession.Active;
            if (GUI.Button(new Rect(20, h - 70, 210, 48), WebBridge.Safe("◀  Volver"))) EndPreview();
            if (GUI.Button(new Rect(w - 250, h - 70, 230, 48), back ? WebBridge.Safe("Devolver a la mesa  ▶") : WebBridge.Safe("Llevar a la mesa  ▶"))) BringToTable();
        }

        /// <summary>Descarta los cambios de la criatura que se estaba editando y vuelve a la mesa.</summary>
        void CancelEdit()
        {
            skipSaveOnLeave = true;
            EditSession.End();
            SceneManager.LoadScene(SceneNames.Mesa);
        }

        /// <summary>Guarda los cambios sobre la misma criatura (conserva su nombre, posición y lugar en la mesa).</summary>
        void ApplyEdit()
        {
            accessories.SyncAll();
            var face = Instantiate(canvas.Texture);
            face.name = "CreatureFace";
            EditSession.Apply(creatureName, face, canvas.Layer, canvas.Size, AccessoryStore.Placed, creatureSize);
            skipSaveOnLeave = true;                              // la pintura ya quedó en la criatura: no debe quedar suelta en el puente
            EditSession.End();
            SaveSystem.Save();
            SceneManager.LoadScene(SceneNames.Mesa);
        }

        void BringToTable()
        {
            if (decorationMode)
            {
                SaveToStore();
                skipSaveOnLeave = true;                          // la pintura ya queda en la decoración
                DecorationDraft.Finish();
                SaveSystem.Save();
                SceneManager.LoadScene(SceneNames.Mesa);
                return;
            }
            if (EditSession.Active) { ApplyEdit(); return; }

            var normalized = PolygonUtils.NormalizeToBase(source, CreatureStore.StandardSize);
            var face = Instantiate(canvas.Texture);
            face.name = "CreatureFace";
            var data = CreatureStore.Add(normalized, face, Viewer.ExtrusionViewer.DefaultThickness, creatureName);
            data.PaintLayer = (Color32[])canvas.Layer.Clone();          // para poder editarla después
            data.PaintLayerSize = canvas.Size;

            // Los accesorios viajan a la mesa; la criatura de la mesa mide StandardSize y esta, creatureSize.
            accessories.SyncAll();
            float k = CreatureStore.StandardSize / creatureSize;
            foreach (var pa in AccessoryStore.Placed)
            {
                var c = pa.Clone();
                c.Position *= k;
                c.Scale *= k;
                data.Accessories.Add(c);
            }
            SaveToStore();
            SaveSystem.Save();
            SceneManager.LoadScene(SceneNames.Mesa);
        }

        /// <summary>Cuadrícula de 2×4 con los últimos colores; un clic lo vuelve el color activo.</summary>
        void DrawRecentColors()
        {
            var recent = ColorHistory.Recent;
            for (int row = 0; row < ColorHistory.Max / 2; row++)
            {
                GUILayout.BeginHorizontal();
                for (int col = 0; col < 2; col++)
                {
                    int i = row * 2 + col;
                    bool has = i < recent.Count;
                    var prevEnabled = GUI.enabled;
                    var prevBg = GUI.backgroundColor;
                    GUI.enabled = has;
                    GUI.backgroundColor = has ? recent[i] : new Color(0.28f, 0.22f, 0.17f);
                    if (GUILayout.Button(GUIContent.none, UiTheme.Swatch, GUILayout.Width(46), GUILayout.Height(30)) && has)
                    {
                        wheel.SetColor(recent[i]);
                        tool = Tool.Brush;
                    }
                    GUI.backgroundColor = prevBg;
                    GUI.enabled = prevEnabled;
                }
                GUILayout.EndHorizontal();
            }
        }

        static float Slider(string label, float value, float min, float max, string valueText)
            => UiTheme.LabeledSlider(label, value, min, max, valueText);

        void Export()
        {
            try
            {
                string path = Path.Combine(Application.persistentDataPath, "pintura_cartulina.png");
                File.WriteAllBytes(path, canvas.Texture.EncodeToPNG());
                lastExport = path;
            }
            catch (System.Exception e) { lastExport = "error: " + e.Message; }
        }
    }

    /// <summary>Grosor por defecto de la lámina, expresado relativo al tamaño de la pieza.</summary>
    public static class ExtrusionDefaults
    {
        public static float ThicknessFor(float creatureSize) => Viewer.ExtrusionViewer.DefaultThickness * creatureSize / 3f;
    }
}
