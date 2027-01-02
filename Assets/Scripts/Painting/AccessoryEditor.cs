using System;
using System.Collections.Generic;
using CardboardPets.Core;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace CardboardPets.Painting
{
    /// <summary>
    /// Pestaña "Accesorios" de Personalizar a tu criatura. Los accesorios terminados viven en una bandeja
    /// desplegable: se arrastran desde ella hasta la criatura y, ya pegados, se agarran y se desplazan
    /// directamente o se afinan con gizmos de Mover / Rotar / Escalar. La cámara es libre (orbita con clic
    /// derecho, zoom con la rueda) y siempre se centra en el accesorio seleccionado.
    /// </summary>
    public partial class AccessoryEditor
    {
        public TransformGizmo Gizmo { get; private set; }
        public AccessoryInstance Selected { get; private set; }
        public int Count => items.Count;

        /// <summary>Rectángulo del panel y escala de la interfaz (para saber dónde cae el cursor).</summary>
        public Rect PanelRect;
        public float GuiScale = 1f;

        /// <summary>Se llama justo antes de salir a otra escena (para guardar la pintura, etc.).</summary>
        public Action BeforeLeave;

        /// <summary>Se llama al pedir editar un accesorio: el de la bandeja (sin pieza) o una pieza pegada.</summary>
        public Action<AccessoryData, PlacedAccessory> EditRequested;

        readonly Camera cam;
        readonly Transform body;
        readonly float creatureSize, bodyHeight, bodyThickness;
        readonly List<AccessoryInstance> items = new List<AccessoryInstance>();

        // cámara orbital
        float yaw, pitch, dist;
        Vector3 focus;
        bool focusInit;

        Vector2 pan;                             // desplazamiento libre de la vista (derecha / arriba de la cámara)

        // deshacer / rehacer: fotos de la lista de accesorios pegados antes de cada cambio
        struct PlacedState { public AccessoryData Data; public AccessoryPack Pack; public Vector3 Pos; public Quaternion Rot; public Vector3 Scale; }
        readonly List<PlacedState[]> undo = new List<PlacedState[]>();
        readonly List<PlacedState[]> redo = new List<PlacedState[]>();
        const int MaxUndo = 40;
        PlacedState[] gestureStart;              // foto al empezar un arrastre (mover / gizmo)
        bool wasGizmoDrag;
        public bool CanUndo => undo.Count > 0;
        public bool CanRedo => redo.Count > 0;

        // bandeja
        bool trayOpen = true;
        AccessoryData trayChoice;                // accesorio elegido en la bandeja (clic): queda seleccionado hasta añadirlo o borrarlo
        AccessoryData dragData;                  // accesorio que se arrastra desde la bandeja
        Vector2 dragStartMouse;
        bool dragMoved;

        // arrastre directo de un accesorio ya pegado
        bool bodyDrag;
        Vector3 bodyDragOffset, bodyDragTarget;
        Vector2 bodyDragStartMouse;
        bool bodyDragMoved;

        public AccessoryEditor(Camera camera, Transform creatureRoot, float creatureSize, float bodyHeight, float bodyThickness)
        {
            cam = camera;
            body = creatureRoot;
            this.creatureSize = creatureSize;
            this.bodyHeight = bodyHeight;
            this.bodyThickness = bodyThickness;
            Gizmo = new TransformGizmo(null);
            AccessoryStore.GiveExamples();
            Rebuild();
        }

        public void Dispose()
        {
            foreach (var it in items) if (it != null) Scenery.Kill(it.gameObject);
            items.Clear();
            Gizmo.Dispose();
        }

        // ------------------------------------------------------------------ Instancias

        /// <summary>(Re)crea los objetos 3D a partir de AccessoryStore.Placed.</summary>
        public void Rebuild()
        {
            foreach (var it in items) if (it != null) Scenery.Kill(it.gameObject);
            items.Clear();
            Select(null);
            foreach (var p in AccessoryStore.Placed) Spawn(p);
        }

        // ------------------------------------------------------------------ Deshacer / rehacer

        PlacedState[] Capture()
        {
            SyncAll();
            var s = new PlacedState[AccessoryStore.Placed.Count];
            for (int i = 0; i < s.Length; i++)
            {
                var p = AccessoryStore.Placed[i];
                s[i] = new PlacedState { Data = p.Data, Pack = p.Pack, Pos = p.Position, Rot = p.Rotation, Scale = p.Scale };
            }
            return s;
        }

        static bool SameState(PlacedState[] a, PlacedState[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
                if (a[i].Data != b[i].Data || (a[i].Pos - b[i].Pos).sqrMagnitude > 1e-8f ||
                    (a[i].Scale - b[i].Scale).sqrMagnitude > 1e-8f || Quaternion.Angle(a[i].Rot, b[i].Rot) > 0.01f) return false;
            return true;
        }

        /// <summary>Guarda la foto previa para poder deshacer (y descarta lo que había por rehacer).</summary>
        void PushUndo(PlacedState[] before)
        {
            undo.Add(before);
            if (undo.Count > MaxUndo) undo.RemoveAt(0);
            redo.Clear();
        }

        void Restore(PlacedState[] state)
        {
            AccessoryStore.Placed.Clear();
            foreach (var s in state)
                AccessoryStore.Placed.Add(new PlacedAccessory { Data = s.Data, Pack = s.Pack, Position = s.Pos, Rotation = s.Rot, Scale = s.Scale });
            Rebuild();
        }

        public void Undo()
        {
            if (undo.Count == 0) return;
            redo.Add(Capture());
            var s = undo[undo.Count - 1];
            undo.RemoveAt(undo.Count - 1);
            Restore(s);
        }

        public void Redo()
        {
            if (redo.Count == 0) return;
            undo.Add(Capture());
            var s = redo[redo.Count - 1];
            redo.RemoveAt(redo.Count - 1);
            Restore(s);
        }

        AccessoryInstance Spawn(PlacedAccessory p)
        {
            var go = AccessoryView.Create(p, body, true);
            var inst = go.GetComponent<AccessoryInstance>();
            items.Add(inst);
            return inst;
        }

        /// <summary>Pega un accesorio de la bandeja en un punto de la criatura (null = centro, delante).</summary>
        public AccessoryInstance Place(AccessoryData d, Vector3? facePoint, bool onBack)
        {
            PushUndo(Capture());
            float k = creatureSize / 3f;
            float sign = onBack ? 1f : -1f;
            float stack = 0.012f * k * items.Count;                    // evita caras en el mismo plano
            Vector3 hit = facePoint ?? new Vector3(0.18f * k * items.Count, bodyHeight * 0.55f, 0f);
            var p = new PlacedAccessory
            {
                Data = d,
                Scale = Vector3.one * (k * d.PlaceScale),
                Rotation = onBack ? Quaternion.Euler(0f, 180f, 0f) : Quaternion.identity,
                Position = new Vector3(hit.x, hit.y, sign * (bodyThickness * 0.5f + d.Thickness * k * d.PlaceScale * 0.5f + 0.01f + stack)),
            };
            AccessoryStore.Placed.Add(p);
            var inst = Spawn(p);
            Select(inst);
            return inst;
        }

        public void AddFromLibrary(AccessoryData d) => Place(d, null, false);

        public void DeleteSelected()
        {
            if (Selected == null) return;
            PushUndo(Capture());
            var group = Group();
            Select(null);
            foreach (var it in group)
            {
                AccessoryStore.Placed.Remove(it.Placed);
                items.Remove(it);
                Scenery.Kill(it.gameObject);
            }
        }

        public void DuplicateSelected()
        {
            if (Selected == null) return;
            PushUndo(Capture());
            SyncAll();
            var copies = new List<AccessoryInstance>();
            foreach (var it in Group())
            {
                var c = it.Placed.Clone();
                c.Position += new Vector3(0.25f, -0.25f, 0f) * (creatureSize / 3f);
                AccessoryStore.Placed.Add(c);
                copies.Add(Spawn(c));
            }
            SelectGroup(copies);
        }

        public void Select(AccessoryInstance inst)
        {
            extras.Clear();
            SetPrimary(inst);
            RefreshMarks();
        }

        /// <summary>Guarda el transform de todos los accesorios en sus datos.</summary>
        public void SyncAll() { foreach (var it in items) if (it != null) it.Sync(); }

        // ------------------------------------------------------------------ Cámara y entrada

        public void Enter(float fromYaw, float fromPitch, float fromDist)
        {
            yaw = fromYaw; pitch = fromPitch; dist = Mathf.Clamp(fromDist, 2f, 20f);
            pan = Vector2.zero;
            focusInit = false;
        }

        public void Exit()
        {
            Gizmo.Hide();
            dragData = null;
            dragPack = null;
            typing = false;
            bodyDrag = false;
        }

        public (float yaw, float pitch, float dist) CameraState => (yaw, pitch, dist);

        public void Tick(bool overUi, float dt)
        {
            bool down = Input.GetMouseButtonDown(0) && !overUi;
            bool held = Input.GetMouseButton(0);
            bool up = Input.GetMouseButtonUp(0);

            HandleShortcuts();
            TickTrayDrag(overUi, up);

            // Al empezar a arrastrar con un gizmo se toma una foto; si al terminar algo cambió, queda para deshacer.
            bool used = Gizmo.Tick(cam, Input.mousePosition, down && dragData == null && dragPack == null, held, up, Selected != null && dragData == null && dragPack == null);
            if (!wasGizmoDrag && Gizmo.Dragging) gestureStart = Capture();     // el objeto aún no se movió en este cuadro
            if (Selected != null && Gizmo.Dragging) Selected.Sync();
            if (wasGizmoDrag && !Gizmo.Dragging) CommitGesture();
            wasGizmoDrag = Gizmo.Dragging;

            if (down && !used && dragData == null && dragPack == null) PickAccessory();
            TickBodyDrag(held, up, dt);
            FollowPrimary();

            UpdateCamera(overUi, dt);
        }

        /// <summary>Termina un arrastre: si algo cambió respecto de la foto inicial, se puede deshacer.</summary>
        void CommitGesture()
        {
            if (gestureStart == null) return;
            var before = gestureStart;
            gestureStart = null;
            if (!SameState(before, Capture())) PushUndo(before);
        }

        void HandleShortcuts()
        {
            if (typing) return;
            if (Input.GetKeyDown(KeyCode.W)) Gizmo.tool = TransformGizmo.Tool.Move;
            if (Input.GetKeyDown(KeyCode.E)) Gizmo.tool = TransformGizmo.Tool.Rotate;
            if (Input.GetKeyDown(KeyCode.R)) Gizmo.tool = TransformGizmo.Tool.Scale;
            if (Input.GetKeyDown(KeyCode.Delete) || Input.GetKeyDown(KeyCode.Backspace)) DeleteSelected();
            if (Input.GetKeyDown(KeyCode.Escape)) Select(null);
            bool ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
            if (ctrl && Input.GetKeyDown(KeyCode.D)) DuplicateSelected();
            if (ctrl && Input.GetKeyDown(KeyCode.Z)) Undo();
            if (ctrl && Input.GetKeyDown(KeyCode.Y)) Redo();
        }

        // ---- arrastrar desde la bandeja hasta la criatura

        void TickTrayDrag(bool overUi, bool up)
        {
            if (dragData == null && dragPack == null) return;
            if (!dragMoved && Vector2.Distance(Input.mousePosition, dragStartMouse) > 6f) dragMoved = true;
            if (!up) return;

            if (!dragMoved) { trayChoice = dragData; trayPack = dragPack; }     // un clic solo la elige: las opciones salen al lado
            else if (!overUi) DropFromTray(Input.mousePosition);                // soltado sobre el 3D
            dragData = null;
            dragPack = null;
        }

        void DropFromTray(Vector2 screenPos)
        {
            bool onBack = cam.transform.position.z > 0f;                        // se ve el dorso: se pega por detrás
            float zFace = onBack ? bodyThickness * 0.5f : -bodyThickness * 0.5f;
            var ray = cam.ScreenPointToRay(screenPos);
            var plane = new Plane(Vector3.forward, new Vector3(0f, 0f, zFace));
            Vector3? point = null;
            if (plane.Raycast(ray, out float enter)) point = ray.GetPoint(enter);
            if (dragData != null) Place(dragData, point, onBack);
            else PlacePack(dragPack, point, onBack);
        }

        // ---- seleccionar y arrastrar un accesorio pegado

        void PickAccessory()
        {
            Physics.SyncTransforms();
            var ray = cam.ScreenPointToRay(Input.mousePosition);
            AccessoryInstance hit = null;
            Vector3 hitPoint = default;
            if (Physics.Raycast(ray, out RaycastHit h, 200f))
            {
                hit = h.collider.GetComponentInParent<AccessoryInstance>();
                hitPoint = h.point;
            }
            bool add = multiPick || Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl) ||
                       Input.GetKey(KeyCode.LeftCommand) || Input.GetKey(KeyCode.RightCommand);
            if (add)
            {
                if (hit != null) ToggleInGroup(hit);             // sumar o quitar de la selección
                bodyDrag = false;
                return;
            }
            // Arrastrar una de las seleccionadas mueve a todas; un clic sin arrastrar la deja sola.
            if (extras.Count > 0 && InGroup(hit))
            {
                var group = Group();
                group.Remove(hit);
                group.Insert(0, hit);
                SelectGroup(group);
            }
            else Select(hit);

            bodyDrag = hit != null;
            if (bodyDrag)
            {
                bodyDragOffset = hit.transform.position - hitPoint;
                bodyDragOffset.z = 0f;
                bodyDragTarget = hit.transform.position;
                bodyDragStartMouse = Input.mousePosition;
                bodyDragMoved = false;
                gestureStart = Capture();
            }
        }

        void TickBodyDrag(bool held, bool up, float dt)
        {
            if (!bodyDrag || Selected == null || Gizmo.Dragging) { if (up) { bodyDrag = false; gestureStart = null; } return; }
            if (up || !held)
            {
                bodyDrag = false;
                if (!bodyDragMoved && extras.Count > 0) Select(Selected);
                Selected?.Sync();
                CommitGesture();
                return;
            }

            if (!bodyDragMoved)
            {
                if (Vector2.Distance(Input.mousePosition, bodyDragStartMouse) < 5f) return;     // todavía es un clic
                bodyDragMoved = true;
            }

            // Se desliza por el plano de su cara (paralelo al cuerpo de la criatura).
            var ray = cam.ScreenPointToRay(Input.mousePosition);
            var t = Selected.transform;
            var plane = new Plane(Vector3.forward, t.position);
            if (plane.Raycast(ray, out float enter))
            {
                Vector3 want = ray.GetPoint(enter) + bodyDragOffset;
                want.z = t.position.z;
                bodyDragTarget = want;
            }
            float k = dt <= 0f ? 1f : 1f - Mathf.Exp(-28f * dt);
            t.position = Vector3.Lerp(t.position, bodyDragTarget, k);
            Selected.Sync();
        }

        void UpdateCamera(bool overUi, float dt)
        {
            bool shiftDown = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            if (Input.GetMouseButton(1) && !overUi && !shiftDown)
            {
                yaw += Input.GetAxis("Mouse X") * 3f;
                pitch = Mathf.Clamp(pitch - Input.GetAxis("Mouse Y") * 3f, -80f, 80f);
            }
            if (!overUi) dist = Mathf.Clamp(dist - Input.mouseScrollDelta.y * 0.6f, 2f, 20f);

            // Mover la vista libremente: botón central + arrastrar (o Mayús + clic derecho + arrastrar).
            bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            if (!overUi && (Input.GetMouseButton(2) || (shift && Input.GetMouseButton(1))))
            {
                float k = dist * 0.0021f * 4f;
                pan.x = Mathf.Clamp(pan.x - Input.GetAxis("Mouse X") * k, -9f, 9f);
                pan.y = Mathf.Clamp(pan.y - Input.GetAxis("Mouse Y") * k, -9f, 9f);
            }

            // El foco sigue al accesorio seleccionado (o al cuerpo) con suavidad.
            Vector3 want = Selected != null ? Selected.transform.position : new Vector3(0f, bodyHeight * 0.5f, 0f);
            if (!focusInit) { focus = want; focusInit = true; }
            focus = Vector3.Lerp(focus, want, dt <= 0f ? 1f : 1f - Mathf.Exp(-9f * dt));

            Quaternion rot = Quaternion.Euler(pitch, yaw, 0f);
            Vector3 pos = focus + rot * new Vector3(pan.x, pan.y, 0f) - rot * Vector3.forward * dist;
            pos -= rot * Vector3.right * (1.7f * dist / 9.5f * UiTheme.PanelOpenAmount);   // a la derecha del panel; centrado si está plegado
            cam.transform.SetPositionAndRotation(pos, rot);
        }

        // ------------------------------------------------------------------ Interfaz (IMGUI)

        /// <summary>Lo poco que va en el panel de la izquierda: el resto está en la bandeja de abajo y en la barra flotante.</summary>
        public void DrawPanel()
        {
            GUILayout.Label($"Accesorios en la criatura: {Count}");
            if (GroupCount >= 2)
            {
                GUILayout.Label($"Seleccionados: {GroupCount} accesorios", UiTheme.Heading);
                if (GUILayout.Button("Guardar como pack", GUILayout.Height(30))) SaveAsPack();
                var from = SharedPack();
                if (from != null && GUILayout.Button($"Actualizar «{from.Name}»", GUILayout.Height(30))) UpdatePack(from);
            }
            else if (Selected != null) GUILayout.Label("Seleccionado: " + Selected.Placed.Data.Name, UiTheme.Heading);
            else GUILayout.Label("Elige uno de la bandeja, o toca uno pegado en la criatura.", UiTheme.Hint);

            if (GroupCount == 1 && GUILayout.Button("Editar accesorio", GUILayout.Height(30))) EditPlaced();
            if (GroupCount == 1 && GUILayoutUtility.GetLastRect().Contains(Event.current.mousePosition))
                UiKit.Hint("<b>Editar:</b> pintarlo o recortarlo. Solo cambia <b>esta pieza</b>");
            var missing = Group().FindAll(it => !AccessoryStore.InLibrary(it.Placed.Data));
            if (missing.Count > 0 && GUILayout.Button("Guardar en la bandeja", GUILayout.Height(30))) KeepInTray(missing);
            if (missing.Count > 0 && GUILayoutUtility.GetLastRect().Contains(Event.current.mousePosition))
                UiKit.Hint("Esta pieza <b>no está en la bandeja</b>: guárdala para pegarla en otras criaturas");
            if (GroupCount == 1 && missing.Count == 0)
            {
                bool was = GUI.enabled;
                GUI.enabled = false;
                GUILayout.Button("Ya está en la bandeja", GUILayout.Height(30));
                GUI.enabled = was;
                if (GUILayoutUtility.GetLastRect().Contains(Event.current.mousePosition))
                    UiKit.Hint("Si la <b>editas</b>, podrás guardar esa versión en la bandeja");
            }

            multiPick = GUILayout.Toggle(multiPick, multiPick ? "Seleccionar varios: sí" : "Seleccionar varios: no", GUI.skin.button, GUILayout.Height(28));
            if (GUILayoutUtility.GetLastRect().Contains(Event.current.mousePosition))
                UiKit.Hint("Para armar un <b>pack</b>: selecciona dos o más piezas pegadas (también con <b>Ctrl+clic</b>)");
        }

        /// <summary>Las piezas pegadas que faltaban en la bandeja vuelven a ella.</summary>
        void KeepInTray(List<AccessoryInstance> pieces)
        {
            int added = 0;
            string name = "";
            foreach (var it in pieces)
                if (AccessoryStore.AddToLibrary(it.Placed.Data)) { added++; name = it.Placed.Data.Name; }
            if (added == 0) return;
            trayFirst = int.MaxValue;                              // la bandeja salta al final, donde quedó
            SaveSystem.Save();
            UiKit.Toast(added == 1 ? "«" + name + "» ya está en la bandeja" : added + " accesorios guardados en la bandeja");
        }

        public void DebugKeepInTray() => KeepInTray(Group());

        void EditPlaced()
        {
            if (Selected == null) return;
            SyncAll();
            EditRequested?.Invoke(Selected.Placed.Data, Selected.Placed);
        }

        void DuplicateInTray(AccessoryData d)
        {
            var copy = AccessoryStore.Duplicate(d);
            if (copy == null) return;
            trayChoice = copy;                                     // queda elegida, lista para editarla
            SaveSystem.Save();
            UiKit.Toast("«" + copy.Name + "» creado en la bandeja");
        }

        /// <summary>Pista de la barra de abajo para esta pestaña (los iconos y la bandeja la reemplazan al pasar el mouse).</summary>
        public void SetHint()
        {
            UiKit.Hint(Selected != null
                ? "<b>Arrastra</b> para moverlo · <b>W E R</b> mover, rotar, escalar · <b>Ctrl+clic</b> sumar · <b>Supr</b> quitar · <b>Ctrl+Z</b> deshacer · <b>Clic der</b> orbitar · <b>Clic central</b> mover la vista"
                : "Elige un accesorio de la bandeja y pégalo en la criatura · <b>Clic</b> sobre uno pegado para seleccionarlo · <b>Clic der</b> orbitar");
        }

        const float SlotSize = 72f, TrayHeight = 120f;
        int trayFirst;
        GUIStyle tinyLabel, tagLabel;

        /// <summary>Bandeja horizontal abajo: miniaturas grandes, "+" para crear uno nuevo y las acciones del accesorio elegido.</summary>
        public void DrawBottomTray(float W, float H)
        {
            if (tinyLabel == null)
            {
                tinyLabel = new GUIStyle(UiTheme.Hint) { alignment = TextAnchor.UpperCenter, fontSize = 11, fontStyle = FontStyle.Normal, wordWrap = false, clipping = TextClipping.Clip };
                tagLabel = new GUIStyle(tinyLabel) { alignment = TextAnchor.MiddleCenter, fontSize = 9, fontStyle = FontStyle.Bold };
                tagLabel.normal.textColor = new Color(0.16f, 0.09f, 0.04f);
            }
            Rect tray = new Rect(10f, H - TrayHeight - 52f, W - 20f, TrayHeight);
            GUI.Box(tray, GUIContent.none);
            UiKit.AddBlock(tray);

            if (trayChoice != null && !AccessoryStore.InLibrary(trayChoice)) trayChoice = null;
            if (trayPack != null && !AccessoryStore.Packs.Contains(trayPack)) trayPack = null;
            if (trayPack == null) typing = false;
            int n = AccessoryStore.Library.Count;
            float actionsW = trayChoice != null || trayPack != null ? 250f : 0f;
            const float arrowW = 26f, pad = 12f, step = SlotSize + 8f;
            float inner = tray.width - pad * 2f - actionsW;
            int total = n + 1 + AccessoryStore.Packs.Count;                 // "+ Nuevo", los accesorios y los packs
            int capacity = Mathf.Max(1, Mathf.FloorToInt((inner - arrowW * 2f) / step));
            bool paged = total > capacity;
            if (!paged) trayFirst = 0;
            trayFirst = Mathf.Clamp(trayFirst, 0, Mathf.Max(0, total - capacity));

            float x = tray.x + pad;
            float y = tray.y + 10f;
            Event e = Event.current;

            if (paged)
            {
                var left = new Rect(x, y + SlotSize * 0.5f - 18f, arrowW - 2f, 36f);
                bool prevEn = GUI.enabled;
                GUI.enabled = prevEn && trayFirst > 0;
                if (GUI.Button(left, GUIContent.none)) trayFirst--;
                GUI.enabled = prevEn;
                UiTheme.DrawArrow(left, true);
                x += arrowW;
            }

            for (int k = 0; k < capacity && trayFirst + k < total; k++)
            {
                int idx = trayFirst + k;
                Rect r = new Rect(x + k * step, y, SlotSize, SlotSize);
                if (idx == 0)
                {
                    // "+ Nuevo": fabrica un accesorio (recortar, extruir y pintar).
                    bool hotNew = r.Contains(e.mousePosition);
                    GUI.Box(r, GUIContent.none, hotNew ? UiTheme.SlotHot : UiTheme.Slot);
                    if (e.type == EventType.Repaint)
                    {
                        var prev = GUI.color;
                        GUI.color = UiTheme.Orange;
                        GUI.DrawTexture(new Rect(r.center.x - 18f, r.center.y - 18f, 36f, 36f), UiKit.Icon(UiIcon.Plus));
                        GUI.color = prev;
                    }
                    GUI.Label(new Rect(r.x - 4f, r.yMax + 1f, r.width + 8f, 16f), "Nuevo", tinyLabel);
                    if (hotNew) UiKit.Hint("<b>Crear un accesorio nuevo</b>: se recorta, se extruye y se pinta como la criatura");
                    if (e.type == EventType.MouseDown && e.button == 0 && hotNew && !ModalOpenGuard())
                    {
                        e.Use();
                        SyncAll();
                        BeforeLeave?.Invoke();
                        SceneManager.LoadScene(SceneNames.Accesorios);
                    }
                    continue;
                }

                var d = idx <= n ? AccessoryStore.Library[idx - 1] : null;
                var pack = idx > n ? AccessoryStore.Packs[idx - n - 1] : null;
                string label = d != null ? d.Name : pack.Name;
                bool hot = r.Contains(e.mousePosition) || (d != null ? dragData == d || trayChoice == d : dragPack == pack || trayPack == pack);
                GUI.Box(r, new GUIContent("", label), hot ? UiTheme.SlotHot : UiTheme.Slot);
                if (e.type == EventType.Repaint)
                {
                    var tint = GUI.color;
                    GUI.color = new Color(0.87f, 0.76f, 0.58f, tint.a);      // fondo claro: las piezas oscuras se ven igual
                    GUI.DrawTexture(new Rect(r.x + 5f, r.y + 5f, r.width - 10f, r.height - 10f), Texture2D.whiteTexture);
                    GUI.color = tint;
                    GUI.DrawTexture(new Rect(r.x + 7f, r.y + 7f, r.width - 14f, r.height - 14f), d != null ? d.Thumb : PackThumb(pack), ScaleMode.ScaleToFit, true);
                    if (pack != null)
                    {
                        var tag = new Rect(r.x + 5f, r.y + 5f, 34f, 14f);
                        GUI.color = UiTheme.Orange;
                        GUI.DrawTexture(tag, Texture2D.whiteTexture);
                        GUI.color = tint;
                        GUI.Label(tag, "PACK", tagLabel);
                    }
                }
                GUI.Label(new Rect(r.x - 4f, r.yMax + 1f, r.width + 8f, 16f), label, tinyLabel);
                if (r.Contains(e.mousePosition)) UiKit.Hint($"<b>{label}</b> · clic para elegirlo · arrástralo sobre la criatura para pegarlo");
                if (e.type == EventType.MouseDown && e.button == 0 && r.Contains(e.mousePosition) && !ModalOpenGuard())
                {
                    dragData = d;
                    dragPack = pack;
                    dragMoved = false;
                    dragStartMouse = Input.mousePosition;
                    e.Use();
                }
            }

            if (paged)
            {
                var right = new Rect(x + capacity * step - 6f, y + SlotSize * 0.5f - 18f, arrowW - 2f, 36f);
                bool prevEn = GUI.enabled;
                GUI.enabled = prevEn && trayFirst + capacity < total;
                if (GUI.Button(right, GUIContent.none)) trayFirst++;
                GUI.enabled = prevEn;
                UiTheme.DrawArrow(right, false);
            }

            if (n == 0)
            {
                GUI.Label(new Rect(tray.x + pad + step + 8f, y + 8f, tray.width - step - pad * 3f, 60f),
                          "Aún no hay accesorios. Crea el primero con el botón \"Nuevo\".", UiTheme.Hint);
            }

            if (trayPack != null) DrawPackActions(new Rect(tray.xMax - pad - actionsW + 10f, y, actionsW - 10f, TrayHeight), y);

            // Acciones del accesorio elegido (a la derecha).
            if (trayChoice != null)
            {
                var d = trayChoice;
                float ax = tray.xMax - pad - actionsW + 10f, aw = actionsW - 10f;
                GUI.Label(new Rect(ax, y - 4f, aw, 22f), d.Name, UiTheme.Heading);
                if (GUI.Button(new Rect(ax, y + 22f, aw, 34f), "Añadir a la criatura")) { AddFromLibrary(d); UiKit.Toast("«" + d.Name + "» agregado"); }
                float third = (aw - 8f) / 3f;
                if (GUI.Button(new Rect(ax, y + 60f, third, 30f), "Editar")) EditRequested?.Invoke(d, null);
                if (GUI.Button(new Rect(ax + third + 4f, y + 60f, third, 30f), "Duplicar")) DuplicateInTray(d);
                if (GUI.Button(new Rect(ax + (third + 4f) * 2f, y + 60f, third, 30f), "Eliminar"))
                {
                    UiKit.Confirm("Eliminar de la bandeja", "«" + d.Name + "» deja de estar en la bandeja. Las criaturas y los packs que ya lo llevan lo conservan.", "Eliminar",
                        () => { AccessoryStore.RemoveFromLibrary(d); if (trayChoice == d) trayChoice = null; UiKit.Toast("«" + d.Name + "» eliminado de la bandeja"); });
                }
            }
        }

        static bool ModalOpenGuard() => UiKit.ModalOpen;

        /// <summary>Barra flotante sobre el accesorio seleccionado: mover, rotar, escalar, duplicar, repintar y quitar.</summary>
        public void DrawFloatingBar(float W, float H)
        {
            if (Selected == null) return;
            const float b = 40f, gap = 4f, padX = 8f;
            int buttons = 6;
            float w = padX * 2f + buttons * b + (buttons - 1) * gap + 12f, h = b + 14f;

            Vector3 sp = cam.WorldToScreenPoint(Selected.transform.position);
            float s = UiKit.GuiScale;
            Vector2 anchor = new Vector2(sp.x / s, (Screen.height - sp.y) / s);
            float minX = Mathf.Lerp(10f, 348f, UiTheme.PanelOpenAmount);
            float maxY = H - TrayHeight - 52f - h - 8f;
            var r = new Rect(Mathf.Clamp(anchor.x - w * 0.5f, minX, Mathf.Max(minX, W - w - 10f)), Mathf.Clamp(anchor.y - 150f, 96f, Mathf.Max(96f, maxY)), w, h);

            GUI.Box(r, GUIContent.none);
            UiKit.AddBlock(r);
            float x = r.x + padX, y = r.y + 7f;
            if (UiKit.IconButton(new Rect(x, y, b, b), UiIcon.Move, Gizmo.tool == TransformGizmo.Tool.Move, "Mover", "W")) Gizmo.tool = TransformGizmo.Tool.Move;
            x += b + gap;
            if (UiKit.IconButton(new Rect(x, y, b, b), UiIcon.Rotate, Gizmo.tool == TransformGizmo.Tool.Rotate, "Rotar", "E")) Gizmo.tool = TransformGizmo.Tool.Rotate;
            x += b + gap;
            if (UiKit.IconButton(new Rect(x, y, b, b), UiIcon.Scale, Gizmo.tool == TransformGizmo.Tool.Scale, "Escalar", "R")) Gizmo.tool = TransformGizmo.Tool.Scale;
            x += b + gap + 12f;
            if (UiKit.IconButton(new Rect(x, y, b, b), UiIcon.Copy, false, "Duplicar", "Ctrl+D")) DuplicateSelected();
            x += b + gap;
            if (UiKit.IconButton(new Rect(x, y, b, b), UiIcon.Pencil, false, "Editar este accesorio (solo cambia esta pieza)")) EditPlaced();
            x += b + gap;
            if (UiKit.IconButton(new Rect(x, y, b, b), UiIcon.Trash, false, "Quitar de la criatura", "Supr")) DeleteSelected();
        }

        /// <summary>Dibujar al final de OnGUI, fuera del panel: la miniatura "fantasma" que sigue al cursor al arrastrar.</summary>
        public void DrawOverlay()
        {
            if ((dragData == null && dragPack == null) || !dragMoved || Event.current.type != EventType.Repaint) return;
            var m = GUI.matrix;
            var c = GUI.color;
            GUI.matrix = Matrix4x4.identity;
            float s = 72f * Mathf.Max(1f, Screen.height / 720f);
            Vector2 p = new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y);
            GUI.color = new Color(1f, 1f, 1f, 0.9f);
            GUI.DrawTexture(new Rect(p.x - s * 0.5f, p.y - s * 0.5f, s, s), dragData != null ? dragData.Thumb : PackThumb(dragPack));
            GUI.matrix = m;
            GUI.color = c;
        }
    }
}
