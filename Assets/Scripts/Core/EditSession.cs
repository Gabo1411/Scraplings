using System.Collections.Generic;
using UnityEngine;

namespace CardboardPets.Core
{
    /// <summary>
    /// Editar una criatura que ya está en la mesa: la lleva de vuelta a "Personalizar" (con su pintura y sus accesorios)
    /// y, al terminar, actualiza la misma criatura (conserva su lugar en la mesa) en vez de crear otra.
    /// La silueta no se puede cambiar: para eso hay que hacer una criatura nueva.
    /// </summary>
    public static class EditSession
    {
        public static CreatureData Editing { get; private set; }
        public static bool Active => Editing != null;

        static bool needsInit;

        /// <summary>Prepara los puentes entre escenas con los datos de la criatura. Después hay que cargar "Personalizar".</summary>
        public static void Begin(CreatureData data)
        {
            Editing = data;
            needsInit = true;
            ShapeStore.Set(data.Polygon);                    // también limpia la pintura y los accesorios pegados
            var layer = data.LoadLayer(out int size);
            // Sin capa guardada (criaturas de partidas viejas), el editor la reconstruye a partir de la cara (ver PaintController).
            if (layer != null) PaintStore.Save(layer, size, data.Face);
        }

        /// <summary>true una sola vez por edición: el editor de accesorios debe cargar los de la criatura (las siguientes veces ya están en memoria).</summary>
        public static bool ConsumeInit()
        {
            bool r = needsInit;
            needsInit = false;
            return r;
        }

        /// <summary>Accesorios de la criatura, en el espacio de edición (la criatura mide editSize en vez de StandardSize).</summary>
        public static void LoadPlaced(float editSize)
        {
            AccessoryStore.ClearPlaced();
            if (Editing == null) return;
            float k = editSize / CreatureStore.StandardSize;
            foreach (var pa in Editing.Accessories)
            {
                var c = pa.Clone();
                c.Position *= k;
                c.Scale *= k;
                AccessoryStore.Placed.Add(c);
            }
        }

        /// <summary>Guarda los cambios en la criatura editada. Devuelve false si no hay edición en curso.</summary>
        public static bool Apply(string name, Texture2D newFace, Color32[] layer, int layerSize,
                                 IEnumerable<PlacedAccessory> placed, float editSize, Personality personality = Personality.None)
        {
            var d = Editing;
            if (d == null) return false;

            d.Name = string.IsNullOrWhiteSpace(name) ? CreatureStore.DefaultName : name.Trim();
            if (personality != Personality.None) d.Personality = personality;

            if (d.Face != null && d.Face != newFace)
            {
                if (Application.isPlaying) Object.Destroy(d.Face); else Object.DestroyImmediate(d.Face);
            }
            d.Face = newFace;
            d.Revision++;                                    // un archivo nuevo en el guardado (el viejo se limpia solo)
            d.LayerPath = null;
            d.PaintLayer = layer != null ? (Color32[])layer.Clone() : null;
            d.PaintLayerSize = d.PaintLayer != null ? layerSize : 0;

            d.Accessories.Clear();
            float k = CreatureStore.StandardSize / editSize;
            foreach (var pa in placed)
            {
                var c = pa.Clone();
                c.Position *= k;
                c.Scale *= k;
                d.Accessories.Add(c);
            }
            return true;
        }

        /// <summary>Termina la edición (se guardó o se canceló) y deja los puentes limpios para una criatura nueva.</summary>
        public static void End()
        {
            Editing = null;
            needsInit = false;
            ShapeStore.Clear();
        }
    }
}
