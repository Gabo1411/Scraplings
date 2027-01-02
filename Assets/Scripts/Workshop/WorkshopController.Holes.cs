using System.Collections.Generic;
using CardboardPets.Core;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace CardboardPets.Workshop
{
    /// <summary>
    /// Recortes sobre un accesorio ya cortado: a mano (un lazo) o redondos, por cualquier parte. Al soltar se quita lo
    /// que queda dentro: puede salir un hueco, una muesca en el borde o la pieza partida en varias. Con el espejo, cada
    /// recorte se repite del otro lado.
    /// </summary>
    public partial class WorkshopController
    {
        enum HoleTool { None, Free, Circle }

        const float MinCutArea = 0.05f;                   // un lazo más chico que esto no cuenta
        const float MinScrap = 0.05f;                     // los restos más chicos que esto se descartan
        const float ClickRadius = 0.4f;                   // un clic sin arrastrar hace un círculo de este tamaño
        const int MaxLoops = 64, MaxLoopPoints = 2000;    // lo que admite un archivo de criatura

        HoleTool holeTool;
        HoleTool? pendingHoleTool;
        bool holeMirror, holeDrawing;
        float aside = 1f;                                 // 1 = la pieza apartada de su hueco, 0 = en su sitio (para recortarla)
        float cutAxis;                                    // la línea del espejo de los recortes
        Vector2 holeStart;
        readonly List<Vector2> holeStroke = new List<Vector2>();
        readonly List<Vector2[]> holes = new List<Vector2[]>();
        readonly List<LineRenderer> holeLines = new List<LineRenderer>(), holeAxis = new List<LineRenderer>();
        LineRenderer draftLine, draftMirrorLine;

        /// <summary>Cómo estaba la pieza antes de un recorte (o de sumar otra pieza), para deshacerlo.</summary>
        struct CutState
        {
            public List<Vector2> outline;
            public List<Vector2[]> parts, holes;
            public bool piece;                            // el paso fue sumar una pieza
        }

        readonly List<CutState> history = new List<CutState>(), future = new List<CutState>();

        bool HolesAllowed => accessoryMode && state == State.Done && cutPolygon != null;
        bool CanRemovePiece => history.Count > 0 && history[history.Count - 1].piece;

        void CenterCutAxis() => cutAxis = PolygonUtils.Bounds(cutPolygon, cutParts).center.x;

        // ------------------------------------------------------------------ Recortar un accesorio ya hecho

        float editScale = 1f;                             // de las coordenadas del accesorio a las de la hoja
        Vector2 editCenter;
        Material paintedFace;
        Rect paintArea;                                   // qué parte de la hoja abarca su pintura

        bool EditingHoles => accessoryMode && AccessoryDraft.Active && AccessoryDraft.Cutting;

        void ShowFinishedAccessory()
        {
            Rect b = PolygonUtils.Bounds(AccessoryDraft.Polygon, AccessoryDraft.Parts);
            editCenter = b.center;
            editScale = Mathf.Min(8f / Mathf.Max(b.width, 1e-3f), 7f / Mathf.Max(b.height, 1e-3f));
            Vector2 ToSheet(Vector2 p) => (p - editCenter) * editScale;

            cutPolygon = new List<Vector2>(AccessoryDraft.Polygon.Count);
            foreach (var p in AccessoryDraft.Polygon) cutPolygon.Add(ToSheet(p));
            RestoreParts(PolygonUtils.MapHoles(AccessoryDraft.Parts, ToSheet));
            RestoreHoles(PolygonUtils.MapHoles(AccessoryDraft.Holes, ToSheet));
            ForgetCuts();
            aside = 0f;
            holeMirror = mirrorMode;

            var face = AccessoryDraft.Final != null ? AccessoryDraft.Final : AccessoryDraft.Editing.Face;
            if (face != null)                                                   // se ve con su pintura
            {
                paintedFace = CardboardTextures.PaintedMaterial(face);
                Rect area = AccessoryDraft.PaintArea;
                paintArea = new Rect(ToSheet(area.min), area.size * editScale);
            }
            SpawnPiece(cutPolygon, false);
            precision = -1f;
            state = State.Done;
            ShowGuides(false);
            SetHoleTool(HoleTool.Free);
        }

        /// <summary>Listo: la forma recortada vuelve a la pantalla de edición, que es donde se guarda.</summary>
        void FinishHoleEdit()
        {
            if (history.Count > 0)
            {
                Vector2 Back(Vector2 p) => p / editScale + editCenter;
                var outline = new List<Vector2>(cutPolygon.Count);
                foreach (var p in cutPolygon) outline.Add(Back(p));
                AccessoryDraft.SetShape(outline, PolygonUtils.MapHoles(holes, Back), PolygonUtils.MapHoles(cutParts, Back));
            }
            LeaveCutting();
        }

        void LeaveHoleEdit()
        {
            if (history.Count == 0) LeaveCutting();
            else UiKit.Confirm("Volver sin recortar", "Los recortes que acabas de hacer se van a perder.", "Descartar", LeaveCutting);
        }

        void LeaveCutting()
        {
            AccessoryDraft.EndCutting();
            SceneManager.LoadScene(SceneNames.Personalizar);
        }

        // ------------------------------------------------------------------ Herramientas

        void UpdateHoles()
        {
            UpdateZoom();
            if (pendingHoleTool.HasValue) { SetHoleTool(pendingHoleTool.Value); pendingHoleTool = null; }
            bool inPlace = holeTool != HoleTool.None || holes.Count > 0 || history.Count > 0 || cutParts.Count > 0 || Separate || EditingHoles;
            aside = Mathf.MoveTowards(aside, inPlace ? 0f : 1f, Time.deltaTime / 0.35f);
            if (!HolesAllowed || holeTool == HoleTool.None || UiKit.ModalOpen) return;

            if (Input.GetKeyDown(KeyCode.M)) SetHoleMirror(!holeMirror);
            Vector2 m = ClampToSheet(MouseWorld());

            if (Input.GetMouseButtonDown(0) && !PointerOverPanel())
            {
                holeDrawing = true;
                holeStart = m;
                holeStroke.Clear();
                holeStroke.Add(m);
            }
            if (!holeDrawing) return;

            if (Input.GetMouseButton(0))
            {
                if (holeTool == HoleTool.Free && Vector2.Distance(holeStroke[holeStroke.Count - 1], m) >= strokeSpacing * Zoom) holeStroke.Add(m);
                ShowDraft(holeTool == HoleTool.Free ? holeStroke : Circle(SnapToAxis(holeStart, Radius(m)), Radius(m)), true);
                return;
            }

            holeDrawing = false;
            ShowDraft(null, false);
            if (holeTool == HoleTool.Circle)
            {
                float r = Radius(m);
                ApplyCut(Circle(SnapToAxis(holeStart, r), r));
            }
            else if (holeStroke.Count < 6 || !PolygonUtils.TryClean(holeStroke, cleanEpsilon * 0.5f * Zoom, MinCutArea * Zoom * Zoom, out var loop, out _))
                message = "Dibuja el recorte como un lazo, un poco más grande.";
            else ApplyCut(loop);
        }

        float Radius(Vector2 m)
        {
            float d = Vector2.Distance(holeStart, m);
            return d < 0.12f * Zoom ? ClickRadius * Zoom : Mathf.Max(0.2f * Zoom, d);
        }

        /// <summary>Con el espejo, un círculo que pisa la línea del medio queda centrado en ella.</summary>
        Vector2 SnapToAxis(Vector2 center, float radius) =>
            holeMirror && Mathf.Abs(center.x - cutAxis) < radius * 0.9f ? new Vector2(cutAxis, center.y) : center;

        static List<Vector2> Circle(Vector2 center, float radius)
        {
            var list = new List<Vector2>(32);
            for (int i = 0; i < 32; i++)
            {
                float a = i / 32f * Mathf.PI * 2f;
                list.Add(center + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * radius);
            }
            return list;
        }

        List<Vector2> Reflected(IList<Vector2> loop)
        {
            var list = new List<Vector2>(loop.Count);
            for (int i = loop.Count - 1; i >= 0; i--) list.Add(new Vector2(2f * cutAxis - loop[i].x, loop[i].y));
            return list;
        }

        /// <summary>¿Los dos lazos son prácticamente el mismo? (un recorte centrado en la línea y su reflejo).</summary>
        static bool SameLoop(List<Vector2> a, List<Vector2> b)
        {
            foreach (var p in b)
            {
                PolygonUtils.ClosestPointOnClosed(a, p, out float d);
                if (d > 0.02f) return false;
            }
            return true;
        }

        /// <summary>Quita de la pieza lo que queda dentro del lazo (y de su reflejo, con el espejo).</summary>
        void ApplyCut(List<Vector2> loop)
        {
            var cuts = new List<List<Vector2>> { loop };
            if (holeMirror)
            {
                var other = Reflected(loop);
                if (!SameLoop(loop, other)) cuts.Add(other);
            }

            var shape = new List<Vector2[]> { cutPolygon.ToArray() };
            shape.AddRange(cutParts);
            shape.AddRange(holes);
            float before = PolygonClip.Area(PolygonClip.Oriented(shape));
            float scrap = MinScrap * Zoom * Zoom;                       // de cerca se pueden hacer detalles más chicos...
            foreach (var l in shape) scrap = Mathf.Min(scrap, Mathf.Abs(PolygonUtils.SignedArea(l)) * 0.5f);   // ...sin perder los que ya hay

            var result = shape;
            foreach (var cut in cuts)
            {
                if (!PolygonClip.Subtract(result, cut, scrap, out var next)) { message = "No se pudo hacer ese recorte: prueba con otra forma."; return; }
                result = next;
            }

            var outlines = result.FindAll(l => PolygonUtils.SignedArea(l) > 0f);
            var inner = result.FindAll(l => PolygonUtils.SignedArea(l) < 0f);
            if (outlines.Count == 0) { message = "Ese recorte se lleva toda la pieza."; return; }
            if (before - PolygonClip.Area(result) < 0.01f * Zoom * Zoom) { message = "Ese recorte no toca la pieza."; return; }
            if (outlines.Count > MaxLoops || inner.Count > MaxLoops || result.Exists(l => l.Length > MaxLoopPoints))
            {
                message = "Son demasiados recortes para una sola pieza.";
                return;
            }

            history.Add(Snapshot(false));
            future.Clear();
            cutPolygon = new List<Vector2>(outlines[0]);
            cutParts.Clear();
            for (int i = 1; i < outlines.Count; i++) cutParts.Add(outlines[i]);
            holes.Clear();
            holes.AddRange(inner);
            message = "";
            HolesChanged();
        }

        CutState Snapshot(bool piece) => new CutState
        {
            outline = new List<Vector2>(cutPolygon), parts = new List<Vector2[]>(cutParts), holes = new List<Vector2[]>(holes), piece = piece,
        };

        void Recall(CutState s)
        {
            cutPolygon = new List<Vector2>(s.outline);
            cutParts.Clear();
            cutParts.AddRange(s.parts);
            holes.Clear();
            holes.AddRange(s.holes);
        }

        void SetHoleTool(HoleTool tool)
        {
            holeTool = HolesAllowed ? tool : HoleTool.None;
            holeDrawing = false;
            ShowDraft(null, false);
            RefreshHoleLines();
        }

        void SetHoleMirror(bool on)
        {
            holeMirror = on;
            RefreshHoleLines();
        }

        void HolesChanged()
        {
            SpawnPiece(cutPolygon, false);
            RefreshHoleLines();
        }

        void UndoHole()
        {
            if (history.Count == 0) return;
            var s = history[history.Count - 1];
            history.RemoveAt(history.Count - 1);
            future.Add(Snapshot(s.piece));
            Recall(s);
            HolesChanged();
        }

        void RedoHole()
        {
            if (future.Count == 0) return;
            var s = future[future.Count - 1];
            future.RemoveAt(future.Count - 1);
            history.Add(Snapshot(s.piece));
            Recall(s);
            HolesChanged();
        }

        void ForgetCuts()
        {
            history.Clear();
            future.Clear();
        }

        /// <summary>Huecos que ya tenía la pieza (al volver desde el paso siguiente).</summary>
        void RestoreHoles(List<Vector2[]> saved)
        {
            holes.Clear();
            if (saved == null) return;
            holes.AddRange(saved);
            aside = 0f;
        }

        void ClearHoles()
        {
            holes.Clear();
            ForgetCuts();
            holeTool = HoleTool.None;
            holeDrawing = false;
            aside = 1f;
            ShowDraft(null, false);
            RefreshHoleLines();
        }

        /// <summary>Bordes marcados: con la herramienta de recorte activa (y la línea del espejo), o cuando las piezas sueltas
        /// quedan sobre el cartón, donde si no apenas se distinguen.</summary>
        void RefreshHoleLines()
        {
            bool show = holeTool != HoleTool.None && HolesAllowed;
            bool loose = accessoryMode && cutPolygon != null && !EditingHoles && (Separate || cutParts.Count > 0);
            int used = 0;
            if (show || loose)
            {
                Outline(cutPolygon.ToArray(), used++);
                foreach (var part in cutParts) Outline(part, used++);
                foreach (var h in holes) Outline(h, used++);
            }
            for (int i = used; i < holeLines.Count; i++) holeLines[i].enabled = false;

            foreach (var l in holeAxis) Destroy(l.gameObject);
            holeAxis.Clear();
            if (!show || !holeMirror) return;
            Rect b = PolygonUtils.Bounds(cutPolygon, cutParts);
            for (float y = b.yMin - 0.3f; y < b.yMax + 0.3f; y += 0.38f * Mathf.Sqrt(Zoom))
            {
                var dash = MakeLine("HoleAxis", GuideColor(0.75f), 0.035f * Zoom, -0.52f);
                dash.positionCount = 2;
                dash.SetPosition(0, new Vector3(cutAxis, y, -0.52f));
                dash.SetPosition(1, new Vector3(cutAxis, Mathf.Min(y + 0.22f * Mathf.Sqrt(Zoom), b.yMax + 0.3f), -0.52f));
                holeAxis.Add(dash);
            }
        }

        /// <summary>Oscura sobre cartón; clara sobre una pieza pintada, que puede ser negra.</summary>
        Color GuideColor(float alpha) => paintedFace != null ? new Color(1f, 0.93f, 0.7f, alpha) : new Color(0.18f, 0.1f, 0.05f, alpha);

        void Outline(Vector2[] loop, int i)
        {
            if (i == holeLines.Count) holeLines.Add(MakeLine("HoleOutline", GuideColor(0.9f), 0.045f, -0.5f));
            var line = holeLines[i];
            line.enabled = true;
            line.startWidth = line.endWidth = 0.045f * Zoom;
            line.loop = true;
            line.positionCount = loop.Length;
            for (int k = 0; k < loop.Length; k++) line.SetPosition(k, new Vector3(loop[k].x, loop[k].y, -0.5f));
        }

        void ShowDraft(List<Vector2> loop, bool closed)
        {
            if (draftLine == null)
            {
                if (loop == null) return;
                draftLine = MakeLine("HoleDraft", new Color(1f, 0.93f, 0.55f), 0.06f, -0.53f);
                draftMirrorLine = MakeLine("HoleDraftMirror", new Color(1f, 0.93f, 0.55f, 0.55f), 0.05f, -0.53f);
            }
            draftLine.startWidth = draftLine.endWidth = 0.06f * Zoom;
            draftMirrorLine.startWidth = draftMirrorLine.endWidth = 0.05f * Zoom;
            draftLine.positionCount = draftMirrorLine.positionCount = 0;
            if (loop == null) return;

            draftLine.loop = draftMirrorLine.loop = closed;
            draftLine.positionCount = loop.Count;
            for (int i = 0; i < loop.Count; i++) draftLine.SetPosition(i, new Vector3(loop[i].x, loop[i].y, -0.53f));
            if (!holeMirror) return;
            draftMirrorLine.positionCount = loop.Count;
            for (int i = 0; i < loop.Count; i++) draftMirrorLine.SetPosition(i, new Vector3(2f * cutAxis - loop[i].x, loop[i].y, -0.53f));
        }

        // ------------------------------------------------------------------ Zoom del recorte

        const float HomeSize = 5f, MinSize = 0.75f;       // la cámara del taller: entera, o hasta unas 6 veces más cerca
        bool panning;
        Vector2 panGrab;

        /// <summary>1 con la hoja entera; menos cuanto más cerca (para que líneas y medidas acompañen).</summary>
        float Zoom => cam.orthographicSize / HomeSize;

        void UpdateZoom()
        {
            if (!HolesAllowed)                              // al volver a dibujar, la hoja entera
            {
                panning = false;
                if (cam.orthographicSize != HomeSize) ZoomAt(Vector2.zero, HomeSize / cam.orthographicSize);
                return;
            }
            if (UiKit.ModalOpen) return;
            if (Input.GetKeyDown(KeyCode.F)) ZoomAt(Vector2.zero, HomeSize / cam.orthographicSize);
            if (!PointerOverPanel() && Mathf.Abs(Input.mouseScrollDelta.y) > 0.01f)
                ZoomAt(MouseWorld(), Mathf.Pow(0.85f, Input.mouseScrollDelta.y));

            // Arrastrar con el botón central (o el derecho) mueve la vista.
            if ((Input.GetMouseButtonDown(1) || Input.GetMouseButtonDown(2)) && !PointerOverPanel())
            {
                panning = true;
                panGrab = MouseWorld();
            }
            if (!Input.GetMouseButton(1) && !Input.GetMouseButton(2)) panning = false;
            if (panning) MoveView(panGrab - MouseWorld());
        }

        /// <summary>Acerca o aleja dejando quieto el punto de la hoja que se indica.</summary>
        void ZoomAt(Vector2 point, float factor)
        {
            float was = cam.orthographicSize;
            float size = Mathf.Clamp(was * factor, MinSize, HomeSize);
            if (Mathf.Abs(size - was) < 1e-4f) return;
            cam.orthographicSize = size;
            MoveView((point - (Vector2)cam.transform.position) * (1f - size / was));
            RefreshHoleLines();
        }

        /// <summary>Mueve la vista sin salirse de la hoja: alejado del todo, queda centrada como siempre.</summary>
        void MoveView(Vector2 by)
        {
            Vector3 p = cam.transform.position;
            float reach = (1f - Zoom) * 0.5f;
            p.x = Mathf.Clamp(p.x + by.x, -sheetSize.x * reach, sheetSize.x * reach);
            p.y = Mathf.Clamp(p.y + by.y, -sheetSize.y * reach, sheetSize.y * reach);
            cam.transform.position = p;
        }

        /// <summary>Herramienta de pruebas: acercar hacia un punto de la hoja.</summary>
        public void DebugZoom(float x, float y, float factor) => ZoomAt(new Vector2(x, y), factor);

        // ------------------------------------------------------------------ Panel

        void DrawHolePanel()
        {
            GUILayout.Space(4);
            GUILayout.Label("Recortes", UiTheme.Heading);
            GUILayout.BeginHorizontal();
            bool free = GUILayout.Toggle(holeTool == HoleTool.Free, "A mano", GUI.skin.button, GUILayout.Height(30));
            var freeRect = GUILayoutUtility.GetLastRect();
            bool circle = GUILayout.Toggle(holeTool == HoleTool.Circle, "Redondo", GUI.skin.button, GUILayout.Height(30));
            var circleRect = GUILayoutUtility.GetLastRect();
            GUILayout.EndHorizontal();
            if (free != (holeTool == HoleTool.Free)) pendingHoleTool = free ? HoleTool.Free : HoleTool.None;
            if (circle != (holeTool == HoleTool.Circle)) pendingHoleTool = circle ? HoleTool.Circle : HoleTool.None;

            bool mirrorOn = GUILayout.Toggle(holeMirror, holeMirror ? "Espejo: activado  (M)" : "Espejo: desactivado  (M)", GUI.skin.button, GUILayout.Height(28));
            if (mirrorOn != holeMirror) SetHoleMirror(mirrorOn);
            bool prev = GUI.enabled;
            GUI.enabled = prev && history.Count > 0 && !CanRemovePiece;
            if (GUILayout.Button("Deshacer el último recorte")) UndoHole();
            GUI.enabled = prev;

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("−", GUILayout.Width(40), GUILayout.Height(28))) ZoomAt(cam.transform.position, 1f / 0.7f);
            GUILayout.Label($"Zoom {100f / Zoom:0}%", UiTheme.Centered, GUILayout.Height(28));
            if (GUILayout.Button("+", GUILayout.Width(40), GUILayout.Height(28))) ZoomAt(cam.transform.position, 0.7f);
            if (GUILayout.Button("Ver todo", GUILayout.Width(80), GUILayout.Height(28))) ZoomAt(Vector2.zero, HomeSize / cam.orthographicSize);
            var zoomRow = GUILayoutUtility.GetLastRect();
            GUILayout.EndHorizontal();

            Vector2 mouse = Event.current.mousePosition;
            if (mouse.y >= zoomRow.yMin && mouse.y <= zoomRow.yMax && mouse.x < zoomRow.xMax)
                UiKit.Hint("<b>Rueda:</b> acerca hacia el cursor · <b>clic derecho o central</b> y arrastrar: mueve la vista · <b>F:</b> ver todo");
            else if (freeRect.Contains(mouse) || holeTool == HoleTool.Free)
                UiKit.Hint("<b>Mantén el clic</b> y dibuja un lazo por donde quieras: al soltar se quita lo que queda dentro");
            else if (circleRect.Contains(mouse) || holeTool == HoleTool.Circle)
                UiKit.Hint("<b>Clic</b> en el centro y arrastra para elegir el tamaño: se quita el círculo, aunque pase el borde");
            else UiKit.Hint(EditingHoles ? "Elige una herramienta para recortar, o pulsa <b>Listo</b>"
                                         : "Puedes <b>recortar</b> la pieza por cualquier parte, o seguir con <b>Siguiente</b>");
        }

        // ------------------------------------------------------------------ Pruebas

        /// <summary>Herramienta de pruebas: un recorte redondo corrido del centro (con espejo, sale el par).</summary>
        public void DebugHole(float fromCenter, float up) => DebugCut(fromCenter, up, 0.55f, 0.55f, true);

        /// <summary>Herramienta de pruebas: un recorte ovalado, como si se hubiera dibujado a mano.</summary>
        public void DebugOval(float fromCenter, float up, float rx, float ry) => DebugCut(fromCenter, up, rx, ry, true);

        public void DebugCut(float fromCenter, float up, float rx, float ry, bool mirrored)
        {
            holeMirror = mirrored;
            SetHoleTool(HoleTool.Free);
            Vector2 c = PolygonUtils.Bounds(cutPolygon, cutParts).center + new Vector2(fromCenter, up);
            var loop = Circle(Vector2.zero, 1f);
            for (int i = 0; i < loop.Count; i++) loop[i] = c + new Vector2(loop[i].x * rx, loop[i].y * ry);
            ApplyCut(loop);
            Debug.Log($"[UiShot] recorte: piezas {1 + cutParts.Count}, huecos {holes.Count} · {message}");
        }
    }
}
