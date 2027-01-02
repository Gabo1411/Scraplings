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
        [Range(0f, 1f)] public float hardness = 1f;
        const float MinRadius = 0.02f, MaxRadius = 0.6f;

        // Mismo grosor relativo que el visor de extrusión (0.25 sobre una pieza de 3 unidades).
        // Un accesorio recuerda el grosor (relativo a su tamaño) elegido en la extrusión.
        float Thickness => decorationMode ? piece.Thickness * PieceScale
                         : ActiveWork.IsAccessory ? AccessoryDraft.Thickness * creatureSize : ExtrusionDefaults.ThicknessFor(creatureSize);

        // Pintando una decoración: una sola pintura para las dos láminas cruzadas.
        bool decorationMode, decorationIsNew;
        DecorationData piece;
        bool mirror;                                  // lo que se pinta de un lado sale igual del otro
        static bool paintMirror;                      // criaturas y accesorios: se recuerda entre pantallas (empieza apagado)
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
        LineRenderer cursorRing, cursorHalo;         // el contorno del pincel: línea clara sobre un borde oscuro
        bool debugRing;
        float sizeFlash;                             // un momento en que se muestra al cambiar el tamaño desde el panel o el teclado
        bool resizing;                               // Mayús + arrastrar: cambiar el tamaño, como en Krita
        float resizeFromRadius, resizeFromX;
        Vector3 resizeAnchor;
        AccessoryEditor accessories;
        Tab tab = Tab.Paint;

        List<Vector2> source;
        List<Vector2[]> sourceHoles;                  // huecos del accesorio que se está pintando
        List<Vector2[]> sourceParts;                  // y sus otras piezas sueltas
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
            else mirror = paintMirror;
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
            if (ActiveWork.IsAccessory && AccessoryDraft.Editing != null) accessoryName = AccessoryDraft.Name ?? "";
            // Editando una criatura: sus accesorios pasan al editor (una sola vez; después ya viven en memoria).
            if (EditSession.Active && !ActiveWork.IsAccessory && EditSession.ConsumeInit()) EditSession.LoadPlaced(creatureSize);

            plainMat = CardboardTextures.LitMaterial(CardboardTextures.CreateFace(512, 11));
            edgeMat = CardboardTextures.LitMaterial(CardboardTextures.CreateEdge());

            wheel = new ColorWheel();
            wheel.SetColor(new Color(0.88f, 0.18f, 0.16f));
            cursorHalo = MakeRing();
            cursorRing = MakeRing();
            cursorHalo.sortingOrder = 10;
            cursorRing.sortingOrder = 11;

            sampleIndex = ActiveWork.HasShape ? 0 : 3;
            LoadShape(sampleIndex);
        }

        /// <summary>La línea del medio (en cruz, por ahí cruza la otra lámina) y el segundo aro del pincel.</summary>
        void BuildMirrorGuides()
        {
            if (axisGuide != null) Destroy(axisGuide);              // cambió la silueta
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
            if (mirrorRing == null) mirrorRing = MakeRing();
            ShowAxis(ShouldShowAxis);
        }

        bool ShouldShowAxis => mirror || (decorationMode && !piece.Based);

        void ShowAxis(bool on) { if (axisGuide != null && axisGuide.activeSelf != on) axisGuide.SetActive(on); }

        void SetMirrorPaint(bool value)
        {
            mirror = value;
            if (!decorationMode) paintMirror = value;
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
                PrepareAccessoryPaint();
                return;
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

        /// <summary>Editando un accesorio: su pintura como capa retocable, encuadrada con la forma que tiene ahora.</summary>
        void PrepareAccessoryPaint()
        {
            var layer = AccessoryDraft.Layer;
            var face = AccessoryDraft.Final;
            bool changed = false;
            var ed = AccessoryDraft.Editing;
            if (layer == null && ed != null && ed.Face != null)
            {
                face = ed.Face;
                layer = PaintCanvas.ExtractLayer(ResampleFace(face, canvasSize), basePixels);
                changed = true;
            }
            if (layer == null) return;

            Rect was = AccessoryDraft.PaintArea;                                     // recortada, abarca menos
            Rect now = PolygonUtils.Bounds(AccessoryDraft.Polygon, AccessoryDraft.Parts);
            if (was.width > 0f && (Vector2.Distance(was.min, now.min) > 1e-4f || Vector2.Distance(was.size, now.size) > 1e-4f))
            {
                layer = PaintCanvas.Reframe(layer, canvasSize, was, now);
                changed = true;
            }
            if (changed) AccessoryDraft.SavePaint(layer, canvasSize, face);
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
            source = PolygonUtils.NormalizeShapeToBase(clean, index == 0 ? ActiveWork.Holes : null, index == 0 ? ActiveWork.Parts : null,
                                                       creatureSize, out sourceHoles, out sourceParts);
            sourceBounds = PolygonUtils.Bounds(source, sourceParts);
            uvScale = 1f / Mathf.Max(sourceBounds.width, sourceBounds.height);

            if (creature == null)
            {
                creature = new GameObject("PaintablePiece");
                creature.AddComponent<MeshFilter>();
                creature.AddComponent<MeshRenderer>();
            }
            if (mesh != null) Destroy(mesh);
            mesh = CardboardMeshBuilder.Build(source, Thickness, holes: sourceHoles, parts: sourceParts);
            creature.GetComponent<MeshFilter>().sharedMesh = mesh;
            BuildMirrorGuides();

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
            if (openOnAccessories) { openOnAccessories = false; tab = Tab.Accessories; }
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
            if (ActiveWork.IsAccessory && AccessoryDraft.Editing != null) AccessoryDraft.Name = accessoryName;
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
            return PolygonUtils.DistanceToShape(source, sourceParts, p) <= radiusWorld;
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
                cursorRing.enabled = cursorHalo.enabled = false;
                if (mirrorRing != null) mirrorRing.enabled = false;
                ShowAxis(false);
                accessories.Tick(PointerOverPanel(), Time.deltaTime);
                return;
            }
            HandleShortcuts();
            UpdateCamera();
            ShowAxis(ShouldShowAxis);

            bool overUi = PointerOverPanel();
            Vector3 pt = default;
            bool onPlane = !overUi && TryPickPlane(out pt);
            bool canPaint = onPlane && BrushTouchesPiece(pt);
            bool shiftHeld = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            if (!resizing && shiftHeld && onPlane && !wheel.Dragging && tool != Tool.Picker && Input.GetMouseButtonDown(0))
            {
                resizing = true;
                resizeFromRadius = radiusWorld;
                resizeFromX = Input.mousePosition.x;
                resizeAnchor = pt;
            }
            if (resizing)
            {
                // El contorno se queda donde se hizo clic y crece o se achica siguiendo al mouse.
                radiusWorld = Mathf.Clamp(resizeFromRadius + (Input.mousePosition.x - resizeFromX) / PixelsPerWorld(resizeAnchor), MinRadius, MaxRadius);
                if (!Input.GetMouseButton(0)) resizing = false;
                UpdateRing(true, resizeAnchor);
                canvas.Apply();
                return;
            }

            sizeFlash -= Time.unscaledDeltaTime;
            bool picker = tool == Tool.Picker || Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
            if (onPlane && !picker && !debugRing) UpdateRing(true, pt);
            else UpdateRing((overUi && sizeFlash > 0f) || debugRing, new Vector3(sourceBounds.center.x, sourceBounds.center.y, 0f));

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
                if (onPlane && PolygonUtils.DistanceToShape(source, sourceParts, pt) <= 1e-4f) PickColorAt(pt);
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
            if (mirror)
                canvas.StampSegment(Mirrored(from), Mirrored(to), RadiusPx, Color, opacity, hardness, erase);
        }

        Vector2 Mirrored(Vector2 px) => new Vector2(2f * AxisPx - px.x, px.y);

        void HandleShortcuts()
        {
            if (Input.GetKeyDown(KeyCode.B)) tool = Tool.Brush;
            if (Input.GetKeyDown(KeyCode.E)) tool = Tool.Eraser;
            if (Input.GetKeyDown(KeyCode.I)) tool = Tool.Picker;
            if (Input.GetKeyDown(KeyCode.M)) SetMirrorPaint(!mirror);
            if (Input.GetKeyDown(KeyCode.LeftBracket)) { radiusWorld = Mathf.Max(MinRadius, radiusWorld * 0.8f); sizeFlash = 1.2f; }
            if (Input.GetKeyDown(KeyCode.RightBracket)) { radiusWorld = Mathf.Min(MaxRadius, radiusWorld * 1.25f); sizeFlash = 1.2f; }
            if (Input.GetKeyDown(KeyCode.F)) { yaw = 0f; pitch = 4f; dist = HomeDist; pan = Vector2.zero; }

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
            if (!PointerOverPanel() && Mathf.Abs(Input.mouseScrollDelta.y) > 0.01f)
                ZoomAt(Input.mousePosition, Mathf.Pow(0.85f, Input.mouseScrollDelta.y));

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
            pos -= rot * Vector3.right * (PanelShift * dist);                 // a la derecha del panel; centrada si está plegado
            cam.transform.SetPositionAndRotation(pos, rot);
            if (axisGuide != null)                                            // de cerca, la línea del espejo no engorda
                foreach (var line in axisGuide.GetComponentsInChildren<LineRenderer>(true)) line.widthMultiplier = Mathf.Min(1f, dist / HomeDist);
        }

        const float HomeDist = 9.5f, MinDist = 1.2f, MaxDist = 16f;          // de cerca se llega a unas 8 veces
        static float PanelShift => 1.7f / HomeDist * UiTheme.PanelOpenAmount; // cuánto se corre la vista por unidad de distancia

        /// <summary>Acerca o aleja dejando quieto lo que está bajo el cursor.</summary>
        void ZoomAt(Vector2 screen, float factor)
        {
            float to = Mathf.Clamp(dist * factor, MinDist, MaxDist);
            float step = dist - to;                                           // cuánto avanza la cámara
            if (Mathf.Abs(step) < 1e-4f) return;
            Vector3 ray = cam.transform.InverseTransformDirection(cam.ScreenPointToRay(screen).direction);
            pan.x = Mathf.Clamp(pan.x + step * (ray.x / ray.z - PanelShift), -9f, 9f);
            pan.y = Mathf.Clamp(pan.y + step * (ray.y / ray.z), -9f, 9f);
            dist = to;
        }

        /// <summary>Herramienta de pruebas: acercar hacia un punto de la pantalla (en fracciones de su tamaño).</summary>
        public void DebugZoom(float x, float y, float factor) => ZoomAt(new Vector2(x * Screen.width, y * Screen.height), factor);

        /// <summary>Cuántos píxeles de pantalla mide una unidad de la pieza a la distancia de ese punto.</summary>
        float PixelsPerWorld(Vector3 point)
        {
            float depth = Mathf.Max(0.1f, Vector3.Dot(point - cam.transform.position, cam.transform.forward));
            return Screen.height / (2f * depth * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad));
        }

        /// <summary>Herramienta de pruebas: un tamaño de pincel, con su contorno a la vista.</summary>
        public void DebugBrush(float radius) { radiusWorld = radius; debugRing = true; }

        /// <summary>El contorno del pincel a su tamaño real, con el mismo grosor de línea a cualquier zoom.</summary>
        void UpdateRing(bool visible, Vector3 point)
        {
            cursorRing.enabled = cursorHalo.enabled = visible;
            if (mirrorRing != null) mirrorRing.enabled = visible && mirror && Mathf.Abs(point.x - sourceBounds.center.x) > 0.03f;
            if (!visible) return;

            Vector3 center = new Vector3(point.x, point.y, -Thickness * 0.5f - 0.02f);
            float pixel = UiKit.GuiScale / PixelsPerWorld(center);
            cursorHalo.startWidth = cursorHalo.endWidth = 3.6f * pixel;
            cursorRing.startWidth = cursorRing.endWidth = 1.5f * pixel;
            cursorHalo.startColor = cursorHalo.endColor = new Color(0.05f, 0.03f, 0.02f, 0.8f);
            cursorRing.startColor = cursorRing.endColor = new Color(1f, 0.98f, 0.93f, 1f);

            for (int i = 0; i < 48; i++)
            {
                float a = i / 48f * Mathf.PI * 2f;
                Vector3 p = center + new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f) * radiusWorld;
                cursorRing.SetPosition(i, p);
                cursorHalo.SetPosition(i, p);
            }

            if (mirrorRing == null) return;
            mirrorRing.startWidth = mirrorRing.endWidth = 1.5f * pixel;
            mirrorRing.startColor = mirrorRing.endColor = new Color(1f, 0.98f, 0.93f, 0.55f);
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
        string brushPreviewKey;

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
            float panelH = onAccessories ? 340f : Mathf.Min(660f, gs.y - 62f);
            panelRect = new Rect(10, 52, 330, panelH);

            UiTheme.BeginPanel(ref panelRect, decorationMode ? "Decoración · Pintura" : ActiveWork.IsAccessory ? "Accesorios · Pintura" : "Personalizar a tu criatura", 10f, 34f, 42f);
            panelScroll = GUILayout.BeginScrollView(panelScroll);

            if (onAccessories) { accessories.PanelRect = panelRect; accessories.GuiScale = s; accessories.DrawPanel(); }
            else DrawPaintPanel();

            GUILayout.Space(8);
            DrawFooter();
            GUILayout.EndScrollView();
            GUILayout.EndArea();

            // Indicador de pasos (o la etiqueta del modo), tamaño de la interfaz y deshacer / rehacer arriba a la derecha.
            DrawTopBar(gs, onAccessories);
            if (accessories != null) DrawTabSwitch(gs.x);
            if (ActiveWork.IsAccessory && AccessoryDraft.Editing != null)
            {
                if (UiKit.TopTabs(gs.x, "Pintar", "Recortar", 0, out var cutRect) == 1) CutAccessory();
                if (cutRect.Contains(Event.current.mousePosition))
                    UiKit.Hint("<b>Recortar:</b> quita cualquier parte de la pieza: bordes, huecos o partirla");
            }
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

        GUIStyle tabStyle;

        /// <summary>Pintar / Accesorios, bien a la vista: dentro del panel pasaban desapercibidas.</summary>
        void DrawTabSwitch(float screenWidth)
        {
            if (tabStyle == null) tabStyle = new GUIStyle(GUI.skin.button) { fontSize = 17, fontStyle = FontStyle.Bold };
            const float w = 168f, h = 38f, y = 42f;
            float x = Mathf.Max((screenWidth - w * 2f - 4f) * 0.5f, 10f + 335f * UiTheme.PanelOpenAmount);
            var paint = new Rect(x, y, w, h);
            var extras = new Rect(x + w + 4f, y, w, h);
            UiKit.AddBlock(new Rect(x - 4f, y - 4f, w * 2f + 12f, h + 8f));

            if (GUI.Toggle(paint, tab == Tab.Paint, "Pintar", tabStyle) && tab != Tab.Paint) SetTab(Tab.Paint);
            int n = accessories.Count;
            var label = n > 0 ? $"Accesorios · {n}" : "+ Accesorios";
            if (GUI.Toggle(extras, tab == Tab.Accessories, label, tabStyle) && tab != Tab.Accessories) SetTab(Tab.Accessories);
            if (extras.Contains(Event.current.mousePosition)) UiKit.Hint("<b>Accesorios:</b> ojos, moños y lo que fabriques, para pegarle a tu criatura");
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
                UiKit.ModeBanner(gs.x, AccessoryDraft.Editing != null ? "Editando un accesorio" : "Haciendo un accesorio");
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
                    UiKit.Hint("<b>Clic</b> borrar pintura · <b>Mayús+arrastrar</b> o <b>[ ]</b> tamaño · <b>Clic der</b> orbitar · <b>Clic central</b> mover · <b>Rueda</b> zoom al cursor · <b>F</b> vista");
                    break;
                case Tool.Picker:
                    UiKit.Hint("<b>Clic</b> sobre la pintura para copiar su color");
                    break;
                default:
                    UiKit.Hint("<b>Clic</b> pintar · <b>Mayús+arrastrar</b> tamaño · <b>M</b> espejo · <b>Ctrl+clic</b> gotero · <b>Clic der</b> orbitar · <b>Rueda</b> zoom · <b>Central</b> mover · <b>F</b> vista");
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

            bool wantMirror = GUILayout.Toggle(mirror, mirror ? "Espejo: activado  (M)" : "Espejo: desactivado  (M)", GUI.skin.button, GUILayout.Height(28));
            if (wantMirror != mirror) SetMirrorPaint(wantMirror);
            if (GUILayoutUtility.GetLastRect().Contains(Event.current.mousePosition))
                UiKit.Hint("Con el <b>espejo</b>, lo que pintas de un lado sale igual del otro");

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
            // El deslizador de tamaño es exponencial: la mitad izquierda da pasos finos para los pinceles chicos.
            float step = Mathf.Log(radiusWorld / MinRadius) / Mathf.Log(MaxRadius / MinRadius);
            float moved = Slider("Tamaño", step, 0f, 1f, $"{Mathf.Max(1, Mathf.RoundToInt(2f * RadiusPx))} px");
            if (Mathf.Abs(moved - step) > 1e-4f) { radiusWorld = MinRadius * Mathf.Pow(MaxRadius / MinRadius, moved); sizeFlash = 1.2f; }
            opacity = Slider("Opacidad", opacity, 0.05f, 1f, $"{opacity * 100f:0}%");
            hardness = Slider("Dureza", hardness, 0f, 1f, $"{hardness * 100f:0}%");
            DrawBrushPreview();

            if (!decorationMode && (!ActiveWork.HasShape || sampleIndex != 0))
            {
                GUILayout.Space(4);
                GUILayout.Label("Silueta de prueba", UiTheme.Heading);
                int pick = GUILayout.SelectionGrid(-1, PresetNames, 3);
                if (pick >= 0) LoadShape(pick + 1);
            }
        }

        /// <summary>Una pincelada de muestra, del mismo grosor con que se ve sobre la pieza (según el zoom).</summary>
        void DrawBrushPreview()
        {
            float real = 2f * radiusWorld * PixelsPerWorld(new Vector3(sourceBounds.center.x, sourceBounds.center.y, 0f)) / UiKit.GuiScale;
            // Con mucho zoom el pincel no entra entero: se topa para no empujar los botones fuera del panel.
            bool crowded = ActiveWork.IsAccessory && AccessoryDraft.Editing != null;
            int H = Mathf.RoundToInt(Mathf.Clamp(real + 14f, 74f, crowded ? 74f : 130f));
            Rect r = GUILayoutUtility.GetRect(100f, H, GUILayout.ExpandWidth(true), GUILayout.Height(H));
            if (Event.current.type == EventType.Repaint && r.width > 20f)
            {
                int w = Mathf.RoundToInt(r.width);
                float d = Mathf.Clamp(real, 2f, H - 8f);
                Color c = Color;
                string key = $"{w}|{d:0.0}|{hardness:0.00}|{opacity:0.00}|{ColorUtility.ToHtmlStringRGB(c)}";
                if (brushPreview == null || key != brushPreviewKey) { PaintStroke(w, H, d * 0.5f, c); brushPreviewKey = key; }

                GUI.DrawTexture(r, UiTheme.Slot.normal.background, ScaleMode.StretchToFill, true);
                var prev = GUI.color;
                GUI.color = new Color(0.78f, 0.60f, 0.39f, 1f);                  // el cartón de debajo
                GUI.DrawTexture(new Rect(r.x + 3f, r.y + 3f, r.width - 6f, r.height - 6f), Texture2D.whiteTexture);
                GUI.color = prev;
                GUI.DrawTexture(r, brushPreview, ScaleMode.StretchToFill, true);
            }
            if (r.Contains(Event.current.mousePosition))
                UiKit.Hint("Así queda el pincel: grosor, dureza y opacidad · <b>Mayús+arrastrar</b> sobre la pieza cambia el tamaño");
        }

        /// <summary>Dibuja en brushPreview una pincelada en forma de ese, con el borde que da la dureza.</summary>
        void PaintStroke(int w, int h, float radius, Color c)
        {
            if (brushPreview == null || brushPreview.width != w || brushPreview.height != h)
            {
                if (brushPreview != null) Scenery.Kill(brushPreview);
                brushPreview = new Texture2D(w, h, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            }
            const int Parts = 40;
            float margin = Mathf.Max(14f, radius + 5f), span = w - margin * 2f, wave = Mathf.Max(0f, h * 0.5f - radius - 5f) * 0.8f;
            var line = new Vector2[Parts + 1];
            for (int i = 0; i <= Parts; i++)
            {
                float t = i / (float)Parts;
                line[i] = new Vector2(margin + span * t, h * 0.5f + Mathf.Sin(t * Mathf.PI * 2f) * wave);
            }

            var px = new Color32[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    var p = new Vector2(x + 0.5f, y + 0.5f);
                    int from = Mathf.Clamp(Mathf.FloorToInt((p.x - radius - margin) / span * Parts) - 1, 0, Parts - 1);
                    int to = Mathf.Clamp(Mathf.CeilToInt((p.x + radius - margin) / span * Parts) + 1, 1, Parts);
                    float best = float.MaxValue;
                    for (int i = from; i < to; i++) best = Mathf.Min(best, PolygonUtils.DistanceToSegment(p, line[i], line[i + 1]));
                    float d = best / radius;
                    float f = d >= 1f ? 0f : d <= hardness ? 1f : Mathf.SmoothStep(0f, 1f, (1f - d) / Mathf.Max(1e-3f, 1f - hardness));
                    px[y * w + x] = new Color(c.r, c.g, c.b, f * opacity * Mathf.Clamp01((1f - d) * radius));
                }
            brushPreview.SetPixels32(px);
            brushPreview.Apply(false);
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
                if (AccessoryDraft.Editing != null)
                {
                    GUILayout.Label(AccessoryDraft.Target != null ? "Solo cambia la pieza que elegiste" : "Cambia el de la bandeja; los ya pegados quedan igual", UiTheme.Hint);
                }
                // Fabricando un accesorio: se le pone nombre y se guarda en la bandeja.
                GUILayout.Label("Nombre del accesorio", UiTheme.Heading);
                bool keepable = AccessoryDraft.Editing != null && AccessoryDraft.Target != null;
                // Empieza vacío; si se deja así, el accesorio se llama "Accesorio".
                accessoryName = UiTheme.NameFieldLayout(accessoryName, WebBridge.Safe("Ponle un nombre…"), 20, "accessoryName");
                if (AccessoryDraft.Editing != null)
                {
                    if (keepable)
                    {
                        if (GUILayout.Button("Guardar en la bandeja", GUILayout.Height(30))) SaveCopyToTray();
                        if (GUILayoutUtility.GetLastRect().Contains(Event.current.mousePosition))
                            UiKit.Hint("Guarda en la bandeja una <b>copia</b> de esta pieza, tal como está ahora");
                    }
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

        static bool openOnAccessories;                       // al terminar de editar, a la pestaña en la que estaba

        /// <summary>Desde la bandeja (target null) o desde una pieza pegada: a editar ese accesorio y solo ese.</summary>
        void BeginEditAccessory(AccessoryData d, PlacedAccessory target)
        {
            accessories.SyncAll();
            SaveToStore();                                       // la pintura de la criatura queda en su puente...
            skipSaveOnLeave = true;                              // ...y al salir no se guarda por encima del accesorio
            openOnAccessories = true;
            AccessoryDraft.BeginEdit(d, target);
            SceneManager.LoadScene(SceneNames.Personalizar);
        }

        /// <summary>Desde "Editar accesorio": al taller a recortarlo; vuelve aquí con la forma nueva.</summary>
        void CutAccessory()
        {
            if (strokeOpen) { canvas.EndStroke(); strokeOpen = false; }
            canvas.Apply();
            SaveToStore();
            skipSaveOnLeave = true;
            AccessoryDraft.BeginCutting();
            SceneManager.LoadScene(SceneNames.Accesorios);
        }

        /// <summary>Desde "Editar accesorio": una copia de la pieza de la criatura, tal como se ve ahora, a la bandeja.</summary>
        void SaveCopyToTray()
        {
            if (strokeOpen) { canvas.EndStroke(); strokeOpen = false; }
            canvas.Apply();
            var face = Instantiate(canvas.Texture);
            face.name = "AccessoryFace";
            var copy = AccessoryStore.SaveCopy(AccessoryDraft.Editing, accessoryName, face, AccessoryDraft.Thickness,
                                               AccessoryDraft.Polygon, AccessoryDraft.Parts, AccessoryDraft.Holes);
            SaveSystem.Save();
            UiKit.Toast("«" + copy.Name + "» guardado en la bandeja");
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
            if (AccessoryDraft.Editing != null)
                AccessoryStore.ApplyEdit(AccessoryDraft.Editing, AccessoryDraft.Target, accessoryName, face, AccessoryDraft.Thickness,
                                         AccessoryDraft.Polygon, AccessoryDraft.Parts, AccessoryDraft.Holes);
            else AccessoryStore.Add(source, accessoryName, face, AccessoryDraft.Thickness, sourceHoles, sourceParts);
            AccessoryDraft.Clear();
            skipSaveOnLeave = true;
            SaveSystem.Save();
            SceneManager.LoadScene(SceneNames.Personalizar);
        }

        void StartPreview()
        {
            if (strokeOpen) { canvas.EndStroke(); strokeOpen = false; }
            holding = false;
            cursorRing.enabled = cursorHalo.enabled = false;
            if (mirrorRing != null) mirrorRing.enabled = false;
            ShowAxis(false);
            accessories?.SyncAll();
            accessories?.Exit();
            previewing = true;
            previewT = 0f;
            // El campo de nombre empieza vacío (al editar, con el nombre que ya tenía, salvo el genérico).
            creatureName = EditSession.Active && EditSession.Editing.Name != CreatureStore.DefaultName ? EditSession.Editing.Name : "";
            focusName = true;                                    // y listo para escribir
            if (!decorationMode) PreparePersonality();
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
            }
            ShowAxis(ShouldShowAxis);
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

            // La criatura va entera en el hueco entre el título y los botones de personalidad.
            float gh = Screen.height / UiKit.GuiScale;
            float top = 66f / gh, bottom = (gh - 262f) / gh;                  // del hueco, en partes del alto de la pantalla
            float viewHeight = creatureSize / Mathf.Max(0.25f, bottom - top);   // cuánto mundo entra a lo alto
            float distance = viewHeight * 0.5f / Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
            Quaternion rot = Quaternion.Euler(12f, 0f, 0f);
            Vector3 target = new Vector3(0f, lift + sourceBounds.height * 0.5f, 0f)
                             - rot * Vector3.up * (viewHeight * (0.5f - (top + bottom) * 0.5f));   // así queda por encima del centro
            cam.transform.SetPositionAndRotation(target - rot * Vector3.forward * distance, rot);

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
                DrawPersonalityPicker(w, h);
                // Nombre de la criatura (aparecerá sobre ella en la mesa)
                GUI.Label(new Rect(w * 0.5f - 160, h - 108, 320, 22), "Nombre de tu criatura (opcional)", UiTheme.Centered);
                creatureName = UiTheme.NameField(new Rect(w * 0.5f - 150, h - 82, 300, 34), creatureName, WebBridge.Safe("Ponle un nombre…"), 20, "creatureName");
                if (focusName && Event.current.type == EventType.Repaint) { GUI.FocusControl("creatureName"); focusName = false; }
            }

            bool back = decorationMode ? !decorationIsNew : EditSession.Active;
            if (GUI.Button(new Rect(20, h - 70, 210, 48), WebBridge.Safe("◀  Volver"))) EndPreview();
            if (GUI.Button(new Rect(w - 250, h - 70, 230, 48), back ? WebBridge.Safe("Devolver a la mesa  ▶") : WebBridge.Safe("Llevar a la mesa  ▶"))) BringToTable();
        }

        // ---- la personalidad: se elige aquí, al crearla y cada vez que se edita

        Personality personality, suggestedPersonality;
        bool personalityPicked;

        /// <summary>Al entrar en la vista previa: la que ya tenía (al editar) o la que propone la silueta, salvo que ya se haya elegido.</summary>
        void PreparePersonality()
        {
            suggestedPersonality = Personalities.Suggest(EditSession.Active
                ? EditSession.Editing.Polygon
                : PolygonUtils.NormalizeToBase(source, CreatureStore.StandardSize).ToArray());
            if (personalityPicked) return;
            personality = EditSession.Active ? Personalities.Resolve(EditSession.Editing.Personality, EditSession.Editing.Polygon)
                                             : suggestedPersonality;
        }

        void DrawPersonalityPicker(float w, float h)
        {
            const float bw = 118f, bh = 30f, gap = 6f;
            float x0 = w * 0.5f - (bw * 4f + gap * 3f) * 0.5f, y0 = h - 228f;
            GUI.Label(new Rect(0, y0 - 26f, w, 22), "Personalidad", UiTheme.Centered);
            for (int i = 0; i < Personalities.All.Length; i++)
            {
                var p = Personalities.All[i];
                var r = new Rect(x0 + (i % 4) * (bw + gap), y0 + (i / 4) * (bh + gap), bw, bh);
                bool on = p == personality;
                if (GUI.Toggle(r, on, WebBridge.Safe(Personalities.NameOf(p)), GUI.skin.button) && !on)
                {
                    personality = p;
                    personalityPicked = true;
                }
            }
            var t = Personalities.Of(personality);
            string origin = personality == suggestedPersonality ? " (la que sugiere su forma)" : "";
            GUI.Label(new Rect(0, y0 + bh * 2f + gap + 4f, w, 22),
                      WebBridge.Safe(char.ToUpper(t.Habits[0]) + t.Habits.Substring(1) + origin + "."), UiTheme.Centered);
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
            EditSession.Apply(creatureName, face, canvas.Layer, canvas.Size, AccessoryStore.Placed, creatureSize, personality);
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
            data.Personality = personality;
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
