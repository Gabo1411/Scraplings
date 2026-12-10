using System.Collections.Generic;
using UnityEngine;

namespace CardboardPets.Core
{
    /// <summary>Los últimos colores usados al pintar (el más reciente primero). Se guarda con la partida.</summary>
    public static class ColorHistory
    {
        public const int Max = 8;
        const float SameColor = 0.03f;                 // distancia mínima para considerarlos colores distintos

        static readonly List<Color> recent = new List<Color>();
        public static IReadOnlyList<Color> Recent => recent;

        /// <summary>Agrega un color: si ya estaba (o uno casi igual) pasa al primer lugar.</summary>
        public static void Add(Color c)
        {
            c.a = 1f;
            for (int i = recent.Count - 1; i >= 0; i--)
                if (Distance(recent[i], c) < SameColor) recent.RemoveAt(i);
            recent.Insert(0, c);
            if (recent.Count > Max) recent.RemoveRange(Max, recent.Count - Max);
        }

        public static void Restore(IEnumerable<Color> colors)
        {
            recent.Clear();
            foreach (var c in colors) { if (recent.Count >= Max) break; var k = c; k.a = 1f; recent.Add(k); }
        }

        public static void Clear() => recent.Clear();

        static float Distance(Color a, Color b) => Mathf.Abs(a.r - b.r) + Mathf.Abs(a.g - b.g) + Mathf.Abs(a.b - b.b);
    }
}
