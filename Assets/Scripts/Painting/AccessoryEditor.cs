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
    public class AccessoryEditor
    {
        public TransformGizmo Gizmo { get; private set; }
        public AccessoryInstance Selected { get; private set; }
        public int Count => items.Count;

        /// <summary>Rectángulo del panel y escala de la interfaz (para saber dónde cae el cursor).</summary>
        public Rect PanelRect;
        public float GuiScale = 1f;

        /// <summary>Se llama justo antes de salir a otra escena (para guardar la pintura, etc.).</summary>
        public Action BeforeLeave;

        readonly Camera cam;
        readonly Transform body;
        readonly float creatureSize, bodyHeight, bodyThickness;
        readonly List<AccessoryInstance> items = new List<AccessoryInstance>();

        // cámara orbital
        float yaw, pitch, dist;
        Vector3 focus;
        bool focusInit;

        // bandeja
        bool trayOpen = true;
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
            Selected = null;
            foreach (var p in AccessoryStore.Placed) Spawn(p);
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
            float k = creatureSize / 3f;
            float sign = onBack ? 1f : -1f;
            float stack = 0.012f * k * items.Count;                    // evita caras en el mismo plano
            Vector3 hit = facePoint ?? new Vector3(0.18f * k * items.Count, bodyHeight * 0.55f, 0f);
            var p = new PlacedAccessory
            {
                Data = d,
                Scale = Vector3.one * k,
                Rotation = onBack ? Quaternion.Euler(0f, 180f, 0f) : Quaternion.identity,
                Position = new Vector3(hit.x, hit.y, sign * (bodyThickness * 0.5f + d.Thickness * k * 0.5f + 0.01f + stack)),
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
            AccessoryStore.Placed.Remove(Selected.Placed);
            items.Remove(Selected);
            Scenery.Kill(Selected.gameObject);
            Select(null);
        }

        public void DuplicateSelected()
        {
            if (Selected == null) return;
            Selected.Sync();
            var c = Selected.Placed.Clone();
            c.Position += new Vector3(0.25f, -0.25f, 0f) * (creatureSize / 3f);
            AccessoryStore.Placed.Add(c);
            Select(Spawn(c));
        }

        public void Select(AccessoryInstance inst)
        {
            Selected = inst;
            Gizmo.target = inst != null ? inst.transform : null;
        }

        /// <summary>Guarda el transform de todos los accesorios en sus datos.</summary>
        public void SyncAll() { foreach (var it in items) if (it != null) it.Sync(); }

        // ------------------------------------------------------------------ Cámara y entrada

        public void Enter(float fromYaw, float fromPitch, float fromDist)
        {
            yaw = fromYaw; pitch = fromPitch; dist = Mathf.Clamp(fromDist, 2f, 20f);
            focusInit = false;
        }

        public void Exit()
        {
            Gizmo.Hide();
            dragData = null;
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

            bool used = Gizmo.Tick(cam, Input.mousePosition, down && dragData == null, held, up, Selected != null && dragData == null);
            if (Selected != null && Gizmo.Dragging) Selected.Sync();

            if (down && !used && dragData == null) PickAccessory();
            TickBodyDrag(held, up, dt);

            UpdateCamera(overUi, dt);
        }

        void HandleShortcuts()
        {
            if (Input.GetKeyDown(KeyCode.W)) Gizmo.tool = TransformGizmo.Tool.Move;
            if (Input.GetKeyDown(KeyCode.E)) Gizmo.tool = TransformGizmo.Tool.Rotate;
            if (Input.GetKeyDown(KeyCode.R)) Gizmo.tool = TransformGizmo.Tool.Scale;
            if (Input.GetKeyDown(KeyCode.Delete) || Input.GetKeyDown(KeyCode.Backspace)) DeleteSelected();
            if (Input.GetKeyDown(KeyCode.Escape)) Select(null);
            bool ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
            if (ctrl && Input.GetKeyDown(KeyCode.D)) DuplicateSelected();
        }

        // ---- arrastrar desde la bandeja hasta la criatura

        void TickTrayDrag(bool overUi, bool up)
        {
            if (dragData == null) return;
            if (!dragMoved && Vector2.Distance(Input.mousePosition, dragStartMouse) > 6f) dragMoved = true;
            if (!up) return;

            if (!dragMoved) AddFromLibrary(dragData);                           // un clic: se pega en el centro
            else if (!overUi) DropFromTray(dragData, Input.mousePosition);      // soltado sobre el 3D
            dragData = null;
        }

        void DropFromTray(AccessoryData d, Vector2 screenPos)
        {
            bool onBack = cam.transform.position.z > 0f;                        // se ve el dorso: se pega por detrás
            float zFace = onBack ? bodyThickness * 0.5f : -bodyThickness * 0.5f;
            var ray = cam.ScreenPointToRay(screenPos);
            var plane = new Plane(Vector3.forward, new Vector3(0f, 0f, zFace));
            Vector3? point = null;
            if (plane.Raycast(ray, out float enter)) point = ray.GetPoint(enter);
            Place(d, point, onBack);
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
            Select(hit);

            bodyDrag = hit != null;
            if (bodyDrag)
            {
                bodyDragOffset = hit.transform.position - hitPoint;
                bodyDragOffset.z = 0f;
                bodyDragTarget = hit.transform.position;
                bodyDragStartMouse = Input.mousePosition;
                bodyDragMoved = false;
            }
        }

        void TickBodyDrag(bool held, bool up, float dt)
        {
            if (!bodyDrag || Selected == null || Gizmo.Dragging) { if (up) bodyDrag = false; return; }
            if (up || !held) { bodyDrag = false; Selected?.Sync(); return; }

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
            if (Input.GetMouseButton(1) && !overUi)
            {
                yaw += Input.GetAxis("Mouse X") * 3f;
                pitch = Mathf.Clamp(pitch - Input.GetAxis("Mouse Y") * 3f, -80f, 80f);
            }
            if (!overUi) dist = Mathf.Clamp(dist - Input.mouseScrollDelta.y * 0.6f, 2f, 20f);

            // El foco sigue al accesorio seleccionado (o al cuerpo) con suavidad.
            Vector3 want = Selected != null ? Selected.transform.position : new Vector3(0f, bodyHeight * 0.5f, 0f);
            if (!focusInit) { focus = want; focusInit = true; }
            focus = Vector3.Lerp(focus, want, dt <= 0f ? 1f : 1f - Mathf.Exp(-9f * dt));

            Quaternion rot = Quaternion.Euler(pitch, yaw, 0f);
            Vector3 pos = focus - rot * Vector3.forward * dist;
            pos -= rot * Vector3.right * (1.7f * dist / 9.5f * UiTheme.PanelOpenAmount);   // a la derecha del panel; centrado si está plegado
            cam.transform.SetPositionAndRotation(pos, rot);
        }

        // ------------------------------------------------------------------ Panel (IMGUI, dentro de un área)

        public void DrawPanel()
        {
            DrawTray();

            GUILayout.Space(6);
            GUILayout.Label("Herramienta", UiTheme.Heading);
            GUILayout.BeginHorizontal();
            var tool = Gizmo.tool;
            if (GUILayout.Toggle(tool == TransformGizmo.Tool.Move, "Mover (W)", GUI.skin.button)) tool = TransformGizmo.Tool.Move;
            if (GUILayout.Toggle(tool == TransformGizmo.Tool.Rotate, "Rotar (E)", GUI.skin.button)) tool = TransformGizmo.Tool.Rotate;
            if (GUILayout.Toggle(tool == TransformGizmo.Tool.Scale, "Escalar (R)", GUI.skin.button)) tool = TransformGizmo.Tool.Scale;
            Gizmo.tool = tool;
            GUILayout.EndHorizontal();

            GUILayout.Space(4);
            if (Selected != null)
            {
                GUILayout.Label("Seleccionado: " + Selected.Placed.Data.Name);
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("Duplicar (Ctrl+D)")) DuplicateSelected();
                if (GUILayout.Button("Eliminar (Supr)")) DeleteSelected();
                GUILayout.EndHorizontal();
            }
            else GUILayout.Label("Haz clic sobre un accesorio para seleccionarlo; arrástralo para moverlo.", UiTheme.Hint);

            GUILayout.Space(6);
            if (GUILayout.Button("✂  Crear un accesorio nuevo  ▶", GUILayout.Height(30)))
            {
                SyncAll();
                BeforeLeave?.Invoke();
                SceneManager.LoadScene(SceneNames.Accesorios);
            }

            GUILayout.Space(4);
            GUILayout.Label("Clic derecho + arrastrar: orbitar · Rueda: zoom. La cámara se centra en el accesorio seleccionado.", UiTheme.Hint);
        }

        void DrawTray()
        {
            int n = AccessoryStore.Library.Count;
            if (GUILayout.Button((trayOpen ? "▼  " : "▶  ") + $"Bandeja de accesorios ({n})")) trayOpen = !trayOpen;
            if (!trayOpen) return;

            if (n == 0)
            {
                GUILayout.Label("Aún no hay accesorios. Crea el primero con el botón de abajo: se recorta, se extruye y se pinta como la criatura.", UiTheme.Hint);
                return;
            }

            const int cols = 4;
            const float cell = 62f;
            var e = Event.current;
            for (int i = 0; i < n; i += cols)
            {
                GUILayout.BeginHorizontal();
                for (int j = i; j < Mathf.Min(n, i + cols); j++)
                {
                    var d = AccessoryStore.Library[j];
                    Rect r = GUILayoutUtility.GetRect(cell, cell, GUILayout.Width(cell), GUILayout.Height(cell));
                    bool hot = r.Contains(e.mousePosition) || dragData == d;
                    GUI.Box(r, new GUIContent(d.Thumb, d.Name), hot ? UiTheme.SlotHot : UiTheme.Slot);
                    if (e.type == EventType.MouseDown && e.button == 0 && r.Contains(e.mousePosition))
                    {
                        dragData = d;
                        dragMoved = false;
                        dragStartMouse = Input.mousePosition;
                        e.Use();
                    }
                }
                GUILayout.EndHorizontal();
            }
            GUILayout.Label("Arrastra un accesorio sobre la criatura (o haz clic para pegarlo al centro).", UiTheme.Hint);
        }

        /// <summary>Dibujar al final de OnGUI, fuera del panel: la miniatura "fantasma" que sigue al cursor al arrastrar.</summary>
        public void DrawOverlay()
        {
            if (dragData == null || !dragMoved || Event.current.type != EventType.Repaint) return;
            var m = GUI.matrix;
            var c = GUI.color;
            GUI.matrix = Matrix4x4.identity;
            float s = 72f * Mathf.Max(1f, Screen.height / 720f);
            Vector2 p = new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y);
            GUI.color = new Color(1f, 1f, 1f, 0.9f);
            GUI.DrawTexture(new Rect(p.x - s * 0.5f, p.y - s * 0.5f, s, s), dragData.Thumb);
            GUI.matrix = m;
            GUI.color = c;
        }
    }
}
