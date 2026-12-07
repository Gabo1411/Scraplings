using System.Collections.Generic;
using UnityEngine;

namespace CardboardPets.Core
{
    /// <summary>Objetos de decoración que se pueden poner sobre la mesa.</summary>
    public enum PropType { Box, PaperBall, Cushion, Ramp, Plant, Block }

    /// <summary>Un objeto colocado en la mesa: qué es, dónde está (X,Z del mundo) y hacia dónde mira.</summary>
    public class PropData
    {
        public PropType Type;
        public Vector2 Position;
        public float Yaw;
    }

    /// <summary>Nombres y tamaños de los objetos de decoración.</summary>
    public static class PropInfo
    {
        public static readonly PropType[] All = (PropType[])System.Enum.GetValues(typeof(PropType));

        public static string Name(PropType t)
        {
            switch (t)
            {
                case PropType.Box: return "Caja de cartón";
                case PropType.PaperBall: return "Pelota de papel";
                case PropType.Cushion: return "Cojín";
                case PropType.Ramp: return "Rampa de cartón";
                case PropType.Plant: return "Maceta";
                default: return "Cubo de juguete";
            }
        }

        /// <summary>Radio aproximado de su huella en la mesa (las criaturas lo esquivan).</summary>
        public static float Radius(PropType t)
        {
            switch (t)
            {
                case PropType.Box: return 0.85f;
                case PropType.PaperBall: return 0.45f;
                case PropType.Cushion: return 0.75f;
                case PropType.Ramp: return 0.95f;
                case PropType.Plant: return 0.55f;
                default: return 0.5f;
            }
        }
    }

    /// <summary>Objetos de decoración de la mesa; vive entre escenas y se guarda en disco.</summary>
    public static class PropStore
    {
        static readonly List<PropData> items = new List<PropData>();

        public static IReadOnlyList<PropData> All => items;
        public static int Count => items.Count;

        public static PropData Add(PropType type, Vector2 position, float yaw = 0f)
        {
            var d = new PropData { Type = type, Position = position, Yaw = yaw };
            items.Add(d);
            return d;
        }

        public static void Remove(PropData d) => items.Remove(d);
        public static void Clear() => items.Clear();
    }
}
