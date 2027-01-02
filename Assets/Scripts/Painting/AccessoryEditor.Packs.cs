using System.Collections.Generic;
using CardboardPets.Core;
using UnityEngine;

namespace CardboardPets.Painting
{
    /// <summary>
    /// Selección de varios accesorios pegados (se mueven, giran y escalan juntos) y packs: conjuntos guardados con
    /// nombre que conservan la posición de unas piezas respecto de otras.
    /// </summary>
    public partial class AccessoryEditor
    {
        readonly List<AccessoryInstance> extras = new List<AccessoryInstance>();    // seleccionados además del principal
        readonly List<GameObject> marks = new List<GameObject>();                   // el borde que los señala
        bool multiPick;                          // "Seleccionar varios": cada clic suma o quita
        AccessoryPack trayPack, dragPack;        // pack elegido en la bandeja / arrastrándose
        bool typing;                             // escribiendo el nombre de un pack: el teclado no es para atajos
        Vector3 lastPos, lastScale;
        Quaternion lastRot;

        int GroupCount => Selected == null ? 0 : 1 + extras.Count;

        List<AccessoryInstance> Group()
        {
            var list = new List<AccessoryInstance>();
            if (Selected != null) { list.Add(Selected); list.AddRange(extras); }
            return list;
        }

        bool InGroup(AccessoryInstance inst) => inst != null && (inst == Selected || extras.Contains(inst));

        /// <summary>El accesorio que manda (el del gizmo); los demás lo siguen.</summary>
        void SetPrimary(AccessoryInstance inst)
        {
            Selected = inst;
            Gizmo.target = inst != null ? inst.transform : null;
            if (inst == null) return;
            lastPos = inst.transform.localPosition;
            lastRot = inst.transform.localRotation;
            lastScale = inst.transform.localScale;
        }

        void ToggleInGroup(AccessoryInstance inst)
        {
            if (inst == Selected)
            {
                if (extras.Count == 0) SetPrimary(null);
                else { var next = extras[0]; extras.RemoveAt(0); SetPrimary(next); }
            }
            else if (!extras.Remove(inst))
            {
                if (Selected == null) SetPrimary(inst);
                else extras.Add(inst);
            }
            RefreshMarks();
        }

        void SelectGroup(List<AccessoryInstance> list)
        {
            Select(list.Count > 0 ? list[0] : null);
            for (int i = 1; i < list.Count; i++) extras.Add(list[i]);
            RefreshMarks();
        }

        /// <summary>Lo que se le hizo al principal en este cuadro (mover, girar, escalar) se aplica a los demás.</summary>
        void FollowPrimary()
        {
            if (Selected == null) return;
            var t = Selected.transform;
            Vector3 pos = t.localPosition, scale = t.localScale;
            Quaternion rot = t.localRotation;
            if (extras.Count > 0 && (pos != lastPos || rot != lastRot || scale != lastScale))
            {
                Quaternion turn = rot * Quaternion.Inverse(lastRot);
                var grow = new Vector3(Ratio(scale.x, lastScale.x), Ratio(scale.y, lastScale.y), Ratio(scale.z, lastScale.z));
                foreach (var e in extras)
                {
                    var o = e.transform;
                    o.localPosition = pos + turn * Vector3.Scale(o.localPosition - lastPos, grow);
                    o.localRotation = turn * o.localRotation;
                    o.localScale = Vector3.Scale(o.localScale, grow);
                    e.Sync();
                }
            }
            lastPos = pos; lastRot = rot; lastScale = scale;

            static float Ratio(float now, float before) => Mathf.Abs(before) < 1e-4f ? 1f : now / before;
        }

        void RefreshMarks()
        {
            foreach (var m in marks) if (m != null) Scenery.Kill(m);
            marks.Clear();
            if (extras.Count == 0) return;
            foreach (var inst in Group())
            {
                var data = inst.Placed.Data;
                float z = -data.Thickness * 0.5f - 0.012f;
                foreach (var outline in data.Outlines())
                {
                    var go = new GameObject("GroupMark");
                    go.transform.SetParent(inst.transform, false);
                    var line = go.AddComponent<LineRenderer>();
                    line.sharedMaterial = MarkMaterial;
                    line.useWorldSpace = false;
                    line.loop = true;
                    line.widthMultiplier = 0.035f;
                    line.positionCount = outline.Length;
                    for (int i = 0; i < outline.Length; i++) line.SetPosition(i, new Vector3(outline[i].x, outline[i].y, z));
                    marks.Add(go);
                }
            }
        }

        static Material markMaterial;
        static Material MarkMaterial => markMaterial != null ? markMaterial : markMaterial = CardboardTextures.UnlitMaterial(new Color(1f, 0.93f, 0.35f));

        // ------------------------------------------------------------------ Packs

        /// <summary>Anota en el pack las piezas seleccionadas, medidas desde el centro del conjunto.</summary>
        void Fill(AccessoryPack pack)
        {
            SyncAll();
            var group = Group();
            Vector2 min = new Vector2(float.MaxValue, float.MaxValue), max = -min;
            foreach (var it in group)
            {
                Vector2 p = it.Placed.Position;
                min = Vector2.Min(min, p); max = Vector2.Max(max, p);
            }
            Vector2 center = (min + max) * 0.5f;
            pack.Anchor = new Vector2(center.x / creatureSize, center.y / Mathf.Max(bodyHeight, 1e-3f));
            pack.Items.Clear();
            foreach (var it in group)
            {
                var p = it.Placed;
                pack.Items.Add(new PackItem
                {
                    Data = p.Data,
                    Offset = (Vector2)p.Position - center,
                    Lift = Mathf.Abs(p.Position.z) - bodyThickness * 0.5f,
                    Back = p.Position.z > 0f,
                    Rotation = p.Rotation,
                    Scale = p.Scale,
                });
                p.Pack = pack;
            }
            pack.ThumbKey = -1;
        }

        public void SaveAsPack()
        {
            if (GroupCount < 2) return;
            int n = 1;
            while (AccessoryStore.Packs.Exists(p => p.Name == AccessoryPack.DefaultName + " " + n)) n++;
            var pack = new AccessoryPack { Name = AccessoryPack.DefaultName + " " + n };
            Fill(pack);
            AccessoryStore.Packs.Add(pack);
            trayPack = pack;
            trayChoice = null;
            trayFirst = int.MaxValue;                         // la bandeja salta al final, donde quedó
            SaveSystem.Save();
            UiKit.Toast("«" + pack.Name + "» guardado en la bandeja · abajo puedes cambiarle el nombre");
        }

        void UpdatePack(AccessoryPack pack)
        {
            if (GroupCount < 2) return;
            Fill(pack);
            SaveSystem.Save();
            UiKit.Toast("«" + pack.Name + "» actualizado");
        }

        /// <summary>Pega todas las piezas de un pack. Sin punto, van donde estaban al guardarlo.</summary>
        public void PlacePack(AccessoryPack pack, Vector3? facePoint, bool onBack)
        {
            PushUndo(Capture());
            float k = creatureSize / 3f;
            Vector2 center = facePoint.HasValue ? (Vector2)facePoint.Value
                                                : new Vector2(pack.Anchor.x * creatureSize, pack.Anchor.y * bodyHeight);
            float stack = 0.012f * k * items.Count;
            var spawned = new List<AccessoryInstance>();
            foreach (var item in pack.Items)
            {
                bool back = item.Back ^ onBack;                  // soltado mirando el dorso: todo pasa al otro lado
                Vector2 offset = onBack ? new Vector2(-item.Offset.x, item.Offset.y) : item.Offset;
                var p = new PlacedAccessory
                {
                    Data = item.Data,
                    Pack = pack,
                    Scale = item.Scale,
                    Rotation = onBack ? Quaternion.Euler(0f, 180f, 0f) * item.Rotation : item.Rotation,
                    Position = new Vector3(center.x + offset.x, center.y + offset.y,
                                           (back ? 1f : -1f) * (bodyThickness * 0.5f + item.Lift + stack)),
                };
                AccessoryStore.Placed.Add(p);
                spawned.Add(Spawn(p));
            }
            SelectGroup(spawned);
        }

        /// <summary>El pack del que salieron todas las piezas seleccionadas (null si no comparten uno).</summary>
        AccessoryPack SharedPack()
        {
            var pack = Selected != null ? Selected.Placed.Pack : null;
            foreach (var e in extras) if (e.Placed.Pack != pack) return null;
            return pack != null && AccessoryStore.Packs.Contains(pack) ? pack : null;
        }

        static Texture2D PackThumb(AccessoryPack pack)
        {
            int key = pack.Items.Count;
            foreach (var i in pack.Items) key = key * 31 + i.Data.Revision;
            if (pack.Thumb == null || pack.ThumbKey != key)
            {
                if (pack.Thumb != null) Scenery.Kill(pack.Thumb);
                pack.Thumb = AccessoryThumb.BuildPack(pack);
                pack.ThumbKey = key;
            }
            return pack.Thumb;
        }

        /// <summary>Acciones del pack elegido en la bandeja: nombre, pegar, actualizar con la selección y eliminar.</summary>
        void DrawPackActions(Rect area, float y)
        {
            var pack = trayPack;
            var field = new Rect(area.x, y - 4f, area.width, 24f);
            Event e = Event.current;
            if (e.type == EventType.MouseDown && !field.Contains(e.mousePosition)) GUIUtility.keyboardControl = 0;
            GUI.SetNextControlName("PackName");
            string name = GUI.TextField(field, pack.Name, 20);
            if (name != pack.Name) pack.Name = name;
            typing = GUI.GetNameOfFocusedControl() == "PackName" && GUIUtility.keyboardControl != 0;
            if (typing && e.type == EventType.KeyUp && (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter)) GUIUtility.keyboardControl = 0;
            if (field.Contains(e.mousePosition)) UiKit.Hint("Escribe aquí para cambiarle el nombre al pack");

            if (GUI.Button(new Rect(area.x, y + 24f, area.width, 32f), "Añadir a la criatura")) { PlacePack(pack, null, false); UiKit.Toast("«" + pack.Name + "» agregado"); }

            var update = new Rect(area.x, y + 60f, area.width * 0.5f - 3f, 30f);
            bool prev = GUI.enabled;
            GUI.enabled = prev && GroupCount >= 2;
            if (GUI.Button(update, "Actualizar")) UpdatePack(pack);
            GUI.enabled = prev;
            if (update.Contains(e.mousePosition)) UiKit.Hint("<b>Actualizar:</b> el pack pasa a ser lo que tienes seleccionado (2 o más piezas)");

            if (GUI.Button(new Rect(area.x + area.width * 0.5f + 3f, y + 60f, area.width * 0.5f - 3f, 30f), "Eliminar"))
                UiKit.Confirm("Eliminar el pack", "«" + pack.Name + "» deja de estar en la bandeja. Las criaturas que llevan sus piezas las conservan.", "Eliminar",
                    () => { AccessoryStore.RemovePack(pack); if (trayPack == pack) trayPack = null; SaveSystem.Save(); UiKit.Toast("Pack eliminado"); });
        }

        // ------------------------------------------------------------------ Pruebas

        /// <summary>Herramienta de pruebas: selecciona las últimas piezas pegadas.</summary>
        public void DebugSelectLast(int count)
        {
            var list = new List<AccessoryInstance>();
            for (int i = Mathf.Max(0, items.Count - count); i < items.Count; i++) list.Add(items[i]);
            SelectGroup(list);
        }

        /// <summary>Herramienta de pruebas: selecciona la pieza pegada número index.</summary>
        public void DebugSelectAt(int index) { if (index < items.Count) SelectGroup(new List<AccessoryInstance> { items[index] }); }

        /// <summary>Herramienta de pruebas: guarda la selección como pack y lo deja elegido en la bandeja.</summary>
        public void DebugSavePack() => SaveAsPack();

        /// <summary>Herramienta de pruebas: mueve y agranda la pieza principal, como con el gizmo.</summary>
        public void DebugNudge(float dx, float dy, float grow)
        {
            var t = Selected.transform;
            t.localPosition += new Vector3(dx, dy, 0f);
            t.localScale *= grow;
            Selected.Sync();
        }

        /// <summary>Herramienta de pruebas: quita la selección y vuelve a pegar el pack elegido.</summary>
        public void DebugRepastePack()
        {
            var pack = trayPack;
            DeleteSelected();
            PlacePack(pack, null, false);
        }
    }
}
