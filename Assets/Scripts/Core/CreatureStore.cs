using System.Collections.Generic;
using UnityEngine;

namespace CardboardPets.Core
{
    /// <summary>Una criatura finalizada: forma, pintura y última posición en la mesa.</summary>
    public class CreatureData
    {
        public string Id = System.Guid.NewGuid().ToString("N");     // identifica la criatura en el guardado
        public string Name;
        public Vector2[] Polygon;        // CCW, base en y=0, centrada en x, dimensión mayor = CreatureStore.StandardSize
        public Texture2D Face;           // textura del frente (null = cartón liso)
        public float Thickness = 0.25f;
        public bool HasPosition;         // false = recién llegada del taller (aparece en el centro con humo)
        public Vector3 Position;
        public List<PlacedAccessory> Accessories = new List<PlacedAccessory>();   // en el espacio de la criatura (tamaño StandardSize)
    }

    /// <summary>Colección de criaturas finalizadas que vive entre escenas.</summary>
    public static class CreatureStore
    {
        public const float StandardSize = 3f;

        static readonly List<CreatureData> items = new List<CreatureData>();
        static int counter;

        public static IReadOnlyList<CreatureData> All => items;
        public static int Count => items.Count;
        public static int Counter => counter;

        /// <summary>Nombre que se propone a la próxima criatura.</summary>
        public static string NextDefaultName() => "Criatura " + (counter + 1);

        public static CreatureData Add(IList<Vector2> normalizedPolygon, Texture2D face, float thickness, string name = null)
        {
            counter++;
            var data = new CreatureData
            {
                Name = string.IsNullOrWhiteSpace(name) ? "Criatura " + counter : name.Trim(),
                Polygon = new List<Vector2>(normalizedPolygon).ToArray(),
                Face = face,
                Thickness = thickness
            };
            items.Add(data);
            return data;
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
        public static void Restore(IEnumerable<CreatureData> loaded, int savedCounter)
        {
            Clear();
            items.AddRange(loaded);
            counter = Mathf.Max(savedCounter, items.Count);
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
