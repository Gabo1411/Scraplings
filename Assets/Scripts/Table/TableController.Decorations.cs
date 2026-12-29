using System.Collections.Generic;
using CardboardPets.Core;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace CardboardPets.Table
{
    /// <summary>
    /// Las decoraciones de la mesa: aparecen, se arrastran, se giran y se tiran; y las criaturas las rodean en
    /// vez de atravesarlas.
    /// </summary>
    public partial class TableController
    {
        /// <summary>Distancia a la lámina, en anchos de la criatura: algo más de medio ancho, para que no la atraviese.</summary>
        const float DecorationRoom = 0.52f;
        readonly List<DecorationActor> decorations = new List<DecorationActor>();
        DecorationActor heldDecoration, selectedDecoration;
        Vector2 decorationGrabOffset;
        float wheelTurn;
        DecorationActor lastClickedDecoration;                // para el doble clic (pintarla)
        float lastDecorationClick;

        void SpawnDecorations()
        {
            bool arrived = false;
            foreach (var d in DecorationStore.All)
            {
                arrived |= !d.HasPosition;
                SpawnDecoration(d);
            }
            if (arrived && !menuMode) SaveSystem.Save();
        }

        DecorationActor SpawnDecoration(DecorationData data)
        {
            bool arrived = !data.HasPosition;
            if (arrived && !menuMode)
            {
                Vector2 spot = FreeSpot();
                data.Position = new Vector3(spot.x, 0f, spot.y);
                data.HasPosition = true;
            }
            var go = new GameObject("DecorationActor");
            go.transform.SetParent(transform, false);
            var actor = go.AddComponent<DecorationActor>();
            actor.Init(data, SurfaceY, creatureScale, edgeMat, plainMat, arrived);
            decorations.Add(actor);
            if (arrived) SmokePuff.Spawn(new Vector3(actor.Ground.x, SurfaceY + 0.6f, actor.Ground.y), 1.4f);
            return actor;
        }

        /// <summary>El lugar para una decoración recién hecha: el centro, o junto a las que ya haya.</summary>
        Vector2 FreeSpot()
        {
            Vector2[] spots = { Vector2.zero, new Vector2(-3.5f, 1.5f), new Vector2(3.5f, 1.5f), new Vector2(-3.5f, -2f), new Vector2(3.5f, -2f), new Vector2(0f, 2.8f) };
            foreach (var s in spots)
            {
                bool free = true;
                foreach (var d in decorations) if (d != null && Vector2.Distance(d.Ground, s) < 2f) { free = false; break; }
                if (free) return s;
            }
            return Random.insideUnitCircle * 3f;
        }

        void TickDecorations(float dt)
        {
            for (int i = decorations.Count - 1; i >= 0; i--)
            {
                var d = decorations[i];
                d.Tick(dt);
                if (!d.IsGone) continue;
                DecorationStore.Remove(d.Data);
                Destroy(d.gameObject);
                decorations.RemoveAt(i);
                SaveNow();
            }
        }

        /// <summary>Las criaturas no atraviesan las decoraciones: se las aparta de cada lámina.</summary>
        void SeparateFromDecorations(float dt)
        {
            foreach (var a in actors)
            {
                if (a == null || !(Movable(a) || a.CurrentMode == CreatureActor.Mode.Charging)) continue;
                foreach (var d in decorations)
                {
                    if (d.Held || d.Trashed) continue;
                    for (int part = 0; part < 2; part++)
                    {
                        float min = d.Radius(part) + a.WorldWidth * DecorationRoom;
                        d.Footprint(part, out Vector2 p0, out Vector2 p1);
                        Vector2 near = DecorationActor.ClosestOnSegment(a.Ground, p0, p1);
                        Vector2 away = a.Ground - near;
                        float dist = away.magnitude;
                        if (dist >= min) continue;
                        // Justo encima de la lámina: se sale hacia un costado.
                        Vector2 dir = dist > 1e-3f ? away / dist : new Vector2(-(p1 - p0).y, (p1 - p0).x).normalized;
                        if (dir.sqrMagnitude < 0.5f) dir = Vector2.right;
                        a.Push(dir * Mathf.Min(min - dist, 4f * dt), dt);
                    }
                }
            }
        }

        /// <summary>¿Cabe algo de ese radio en el punto sin quedar metido en una decoración?</summary>
        bool FitsAt(Vector2 p, float radius)
        {
            foreach (var d in decorations)
            {
                if (d.Held || d.Trashed) continue;
                for (int part = 0; part < 2; part++)
                {
                    d.Footprint(part, out Vector2 p0, out Vector2 p1);
                    if (Vector2.Distance(p, DecorationActor.ClosestOnSegment(p, p0, p1)) < radius + d.Radius(part)) return false;
                }
            }
            return true;
        }

        /// <summary>El lugar libre más cercano al que se quería (para que nadie aparezca dentro de una decoración).</summary>
        Vector2 ClearSpot(Vector2 wanted, float radius)
        {
            if (FitsAt(wanted, radius)) return wanted;
            for (float r = 0.4f; r <= 6f; r += 0.4f)
                for (int i = 0; i < 16; i++)
                {
                    float angle = i * Mathf.PI / 8f;
                    Vector2 p = ClampToMatArea(wanted + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * r);
                    if (FitsAt(p, radius)) return p;
                }
            return wanted;
        }

        /// <summary>¿Se puede ir en línea recta de un punto a otro sin chocar con una decoración?</summary>
        bool PathClear(Vector2 from, Vector2 to, float radius)
        {
            foreach (var d in decorations)
            {
                if (d.Held || d.Trashed) continue;
                for (int part = 0; part < 2; part++)
                {
                    d.Footprint(part, out Vector2 p0, out Vector2 p1);
                    // El destino nunca puede quedar encima; el camino, solo si ya no está pegada a ella.
                    Vector2 near = DecorationActor.ClosestOnSegment(to, p0, p1);
                    float room = radius + d.Radius(part);
                    if (Vector2.Distance(to, near) < room) return false;
                    bool leaving = Vector2.Distance(from, DecorationActor.ClosestOnSegment(from, p0, p1)) < room + 0.1f;
                    if (!leaving && DecorationActor.SegmentDistance(from, to, p0, p1) < room) return false;
                }
            }
            return true;
        }

        // ------------------------------------------------------------------ Entrada

        /// <summary>Sostener una decoración: sigue al cursor sobre la mesa; la rueda o Q / R la giran.</summary>
        void HandleDecorationHeld(Ray ray)
        {
            CursorOverCreature = true;
            var d = heldDecoration;

            wheelTurn += Input.mouseScrollDelta.y;
            while (wheelTurn >= 1f) { d.Turn(DecorationActor.TurnStep); wheelTurn -= 1f; }
            while (wheelTurn <= -1f) { d.Turn(-DecorationActor.TurnStep); wheelTurn += 1f; }
            if (Input.GetKeyDown(KeyCode.Q)) d.Turn(-DecorationActor.TurnStep);
            if (Input.GetKeyDown(KeyCode.R)) d.Turn(DecorationActor.TurnStep);

            bool overTrash = CursorOverBin();
            bool moved = Vector2.Distance(Input.mousePosition, pressMouse) >= 8f;
            if (Input.GetMouseButton(0))
            {
                if (moved) d.Ground = ClampToMatArea(TablePoint(ray, d.Ground + decorationGrabOffset) - decorationGrabOffset);
                return;
            }

            heldDecoration = null;
            if (overTrash && moved)
            {
                float depth = Vector3.Distance(cam.transform.position, d.transform.position);
                d.Trash(() => BinWorldTarget(depth));
                UiKit.Toast("La decoración se fue al cesto");
                return;
            }
            d.Drop(d.Ground);
            if (!moved && Time.unscaledTime - pressTime < 0.3f)
            {
                if (d == lastClickedDecoration && Time.unscaledTime - lastDecorationClick < DoubleClickTime) { EditDecoration(d); return; }
                lastClickedDecoration = d;
                lastDecorationClick = Time.unscaledTime;
                selectedDecoration = d;
            }
            SaveNow();
        }

        /// <summary>Punto del tapete bajo el cursor (si el rayo no toca la mesa, se queda donde estaba).</summary>
        Vector2 TablePoint(Ray ray, Vector2 fallback)
        {
            var plane = new Plane(Vector3.up, new Vector3(0f, SurfaceY, 0f));
            if (!plane.Raycast(ray, out float t)) return fallback;
            Vector3 p = ray.GetPoint(t);
            return new Vector2(p.x, p.z);
        }

        Vector2 ClampToMatArea(Vector2 p) =>
            new Vector2(Mathf.Clamp(p.x, MatRect.xMin + 0.2f, MatRect.xMax - 0.2f), Mathf.Clamp(p.y, MatRect.yMin + 0.2f, MatRect.yMax - 0.2f));

        /// <summary>La decoración bajo el cursor, si está más cerca que "limit".</summary>
        DecorationActor DecorationUnder(Ray ray, float limit)
        {
            if (!Physics.Raycast(ray, out RaycastHit hit, 100f, 1 << DecorationActor.Layer) || hit.distance >= limit) return null;
            return hit.collider.GetComponentInParent<DecorationActor>();
        }

        /// <summary>Clic sobre una decoración: se agarra (un clic corto abre su ficha).</summary>
        void PressDecoration(DecorationActor d, Ray ray)
        {
            pressTime = Time.unscaledTime;
            pressMouse = Input.mousePosition;
            Deselect();
            heldDecoration = d;
            wheelTurn = 0f;
            decorationGrabOffset = TablePoint(ray, d.Ground) - d.Ground;
            d.Grab();
        }

        /// <summary>Lleva la decoración a la pantalla de pintura; su forma no cambia.</summary>
        void EditDecoration(DecorationActor d)
        {
            if (d == null || d.Trashed) return;
            Deselect();
            SaveNow();
            DecorationDraft.BeginRepaint(d.Data);
            SceneManager.LoadScene(SceneNames.Personalizar);
        }

        void NewDecoration()
        {
            SaveNow();
            DecorationDraft.Clear();
            DecorationDraft.Active = true;
            SceneManager.LoadScene(SceneNames.Recorte);
        }

        void TrashDecoration(DecorationActor d)
        {
            if (d == null || !decorations.Contains(d)) return;
            if (selectedDecoration == d) selectedDecoration = null;
            float depth = Vector3.Distance(cam.transform.position, d.transform.position);
            d.Trash(() => BinWorldTarget(depth));
            UiKit.Toast("La decoración se fue al cesto");
        }

        /// <summary>Ficha de la decoración elegida con un clic: girar, pintar y borrar.</summary>
        void DrawDecorationCard(Vector2 gs, float s)
        {
            if (selectedDecoration == null) return;
            var d = selectedDecoration;
            Vector3 sp = cam.WorldToScreenPoint(d.CardAnchor);
            if (sp.z <= 0f) return;
            Vector2 anchor = new Vector2(sp.x / s, (Screen.height - sp.y) / s);

            const float w = 252f, h = 104f;
            var r = new Rect(Mathf.Clamp(anchor.x - w * 0.5f, 10f, Mathf.Max(10f, gs.x - w - 10f)),
                             Mathf.Clamp(anchor.y - h - 16f, 50f, Mathf.Max(50f, gs.y - h - 70f)), w, h);
            GUI.Box(r, GUIContent.none);
            UiKit.AddBlock(r);

            float half = (w - 24f - 6f) * 0.5f;
            var left = new Rect(r.x + 12f, r.y + 12f, half, 34f);
            var right = new Rect(left.xMax + 6f, left.y, half, 34f);
            if (GUI.Button(left, WebBridge.Safe("◀  Girar"))) { d.Turn(-DecorationActor.TurnStep); SaveNow(); }
            if (GUI.Button(right, WebBridge.Safe("Girar  ▶"))) { d.Turn(DecorationActor.TurnStep); SaveNow(); }
            if (left.Contains(Event.current.mousePosition) || right.Contains(Event.current.mousePosition))
                UiKit.Hint("También: mientras la sostienes, <b>rueda del ratón</b> o <b>Q / R</b>");

            var edit = new Rect(left.x, left.yMax + 6f, half, 40f);
            var del = new Rect(right.x, edit.y, half, 40f);
            if (UiKit.IconButton(edit, UiIcon.Pencil, false, "<b>Pintar</b> esta decoración (o doble clic)", "E")) EditDecoration(d);
            if (UiKit.IconButton(del, UiIcon.Trash, false, "<b>Borrar</b>: se va al cesto y no se puede recuperar"))
                UiKit.Confirm("Borrar la decoración", "Se va al cesto y no se puede recuperar.", "Borrar", () => TrashDecoration(d));
        }

        /// <summary>Herramienta de pruebas: elige la primera decoración (para las capturas).</summary>
        public void DebugSelectDecoration()
        {
            if (decorations.Count > 0) selectedDecoration = decorations[0];
        }

        /// <summary>Herramienta de pruebas: lleva la primera decoración a repintarla.</summary>
        public void DebugEditDecoration()
        {
            if (decorations.Count > 0) EditDecoration(decorations[0]);
        }
    }
}
