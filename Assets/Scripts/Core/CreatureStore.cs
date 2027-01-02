using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace CardboardPets.Core
{
    /// <summary>Una criatura finalizada: forma, pintura y última posición en la mesa.</summary>
    public class CreatureData
    {
        public string Id = System.Guid.NewGuid().ToString("N");     // identifica la criatura en el guardado
        public string Name;
        public Personality Personality;  // None = todavía no tiene: la mesa le pone la que propone su silueta
        public Vector2[] Polygon;        // CCW, base en y=0, centrada en x, dimensión mayor = CreatureStore.StandardSize
        public Texture2D Face;           // textura del frente (null = cartón liso)
        public float Thickness = 0.25f;
        public bool HasPosition;         // false = recién llegada del taller (aparece en el centro con humo)
        public Vector3 Position;
        public List<PlacedAccessory> Accessories = new List<PlacedAccessory>();   // en el espacio de la criatura (tamaño StandardSize)

        // Para poder editarla: la capa de pintura (sin el cartón) y cuántas veces se editó (nombra los archivos del guardado).
        public int Revision;
        public Color32[] PaintLayer;     // en memoria mientras se acaba de crear o editar; si no, se lee de LayerPath
        public int PaintLayerSize;
        public string LayerPath;         // PNG de la capa en el guardado ("" / null = no hay)

        /// <summary>La capa de pintura editable, o null si no se guardó (criaturas de partidas viejas o de prueba).</summary>
        public Color32[] LoadLayer(out int size)
        {
            size = 0;
            if (PaintLayer != null) { size = PaintLayerSize; return PaintLayer; }
            if (string.IsNullOrEmpty(LayerPath) || !File.Exists(LayerPath)) return null;
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            try
            {
                if (!tex.LoadImage(File.ReadAllBytes(LayerPath))) return null;
                size = tex.width;
                return tex.GetPixels32();
            }
            finally { if (Application.isPlaying) Object.Destroy(tex); else Object.DestroyImmediate(tex); }
        }
    }

    /// <summary>Colección de criaturas finalizadas que vive entre escenas.</summary>
    public static class CreatureStore
    {
        public const float StandardSize = 3f;

        static readonly List<CreatureData> items = new List<CreatureData>();

        /// <summary>Nombre cuando el jugador no escribe ninguno (sin número: no hay contador).</summary>
        public const string DefaultName = "Scrapling";

        public static IReadOnlyList<CreatureData> All => items;
        public static int Count => items.Count;

        public static CreatureData Add(IList<Vector2> normalizedPolygon, Texture2D face, float thickness, string name = null)
        {
            var data = new CreatureData
            {
                Name = string.IsNullOrWhiteSpace(name) ? DefaultName : name.Trim(),
                Polygon = new List<Vector2>(normalizedPolygon).ToArray(),
                Face = face,
                Thickness = thickness
            };
            items.Add(data);
            return data;
        }

        /// <summary>Agrega una criatura ya armada (por ejemplo, la que llega en un archivo .scrapling).</summary>
        public static void AddExisting(CreatureData data)
        {
            if (data != null && !items.Contains(data)) items.Add(data);
        }

        /// <summary>Quita una criatura (por ejemplo, al tirarla a la basura) y libera su textura.</summary>
        public static void Remove(CreatureData data)
        {
            if (data == null || !items.Remove(data)) return;
            if (data.Face != null)
            {
                if (Application.isPlaying) Object.Destroy(data.Face); else Object.DestroyImmediate(data.Face);
            }
        }

        /// <summary>Reemplaza el contenido (al cargar una partida guardada).</summary>
        public static void Restore(IEnumerable<CreatureData> loaded)
        {
            Clear();
            items.AddRange(loaded);
        }

        public static void Clear()
        {
            foreach (var d in items)
            {
                if (d.Face == null) continue;
                if (Application.isPlaying) Object.Destroy(d.Face); else Object.DestroyImmediate(d.Face);
            }
            items.Clear();
        }
    }
}
