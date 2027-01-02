using System.Collections.Generic;
using UnityEngine;

namespace CardboardPets.Core
{
    /// <summary>Siluetas de prueba compartidas por los visores. El índice 0 está reservado al recorte del taller.</summary>
    public static class SampleShapes
    {
        public static readonly string[] Names =
            { "Del taller", "Estrella", "Gota", "Gato", "Fantasma", "Círculo", "Conejo",
              "Robot", "Corazón", "Búho" };

        public static List<Vector2> Get(int index)
        {
            var p = new List<Vector2>();
            switch (index)
            {
                case 1: // Estrella
                    for (int i = 0; i < 10; i++)
                    {
                        float a = Mathf.PI * 0.5f + i * Mathf.PI / 5f;
                        float r = (i % 2 == 0) ? 1f : 0.45f;
                        p.Add(new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * r);
                    }
                    break;
                case 2: // Gota, con un rizo en la punta
                    return Outline(
                        -20,2,1, 20,2,1, 36,14,0, 43,34,0, 37,55,0, 22,74,0, 10,89,0, 9,101,0, 13,106,0, 3,106,0, -4,96,0,
                        -16,76,0, -34,55,0, -43,34,0, -36,14,0);
                case 3: // Gato sentado, con cola
                    return Outline(
                        -28,0,1, 28,0,1, 43,0,0, 56,4,0, 64,14,0, 66,32,0, 62,40,0, 55,38,0, 52,30,0, 52,19,0, 46,13,0, 35,13,1,
                        32,27,0, 25,40,0, 33,52,0, 35,68,0, 33,82,0, 32,100,1, 17,87,0, 0,90,0, -17,87,0, -32,100,1, -33,82,0,
                        -36,68,0, -32,52,0, -25,40,0, -31,28,0, -33,12,0);
                case 4: // Fantasma
                    return Mirrored(
                        0,9,0, 11,1,0, 22,10,0, 33,1,0, 41,8,0, 39,30,0, 37,58,0, 32,80,0, 19,94,0, 0,99,0);
                case 5: // Círculo
                default:
                    for (int i = 0; i < 48; i++)
                    {
                        float a = i / 48f * Mathf.PI * 2f;
                        p.Add(new Vector2(Mathf.Cos(a), Mathf.Sin(a)));
                    }
                    break;
                case 6: // Conejo
                    return Mirrored(
                        0,0,0, 26,0,1, 37,7,0, 39,19,0, 31,29,0, 38,42,0, 39,57,0, 31,69,0, 21,74,0, 27,91,0, 28,106,0,
                        21,113,0, 13,108,0, 8,92,0, 6,77,0, 0,76,0);
                case 7: // Robot
                    return Mirrored(
                        0,13,0, 13,13,1, 13,0,1, 32,0,1, 32,13,1, 36,14,0, 39,20,1, 39,37,1, 50,37,0, 50,56,0, 39,56,1,
                        39,72,0, 33,78,0, 7,78,1, 5,89,1, 11,93,0, 10,101,0, 0,104,0);
                case 8: // Corazón
                    for (int i = 0; i < 100; i++)
                    {
                        float t = i / 100f * Mathf.PI * 2f;
                        float x = 16f * Mathf.Pow(Mathf.Sin(t), 3f);
                        float y = 13f * Mathf.Cos(t) - 5f * Mathf.Cos(2f * t) - 2f * Mathf.Cos(3f * t) - Mathf.Cos(4f * t);
                        p.Add(new Vector2(x, y) / 16f);
                    }
                    break;
                case 9: // Búho
                    return Mirrored(
                        0,5,0, 9,0,1, 23,0,1, 25,6,1, 39,13,0, 47,30,0, 47,47,0, 41,60,0, 42,73,0, 46,86,0, 47,101,1,
                        31,93,0, 15,89,0, 0,88,0);
            }
            return p;
        }

        // ------------------------------------------------------------------ Siluetas dibujadas por puntos de paso

        /// <summary>Figura simétrica: se da la mitad derecha, de abajo (x = 0) hacia arriba (x = 0).</summary>
        static List<Vector2> Mirrored(params int[] half)
        {
            var all = new List<int>(half);
            for (int i = half.Length - 3; i >= 0; i -= 3)
                if (half[i] != 0) { all.Add(-half[i]); all.Add(half[i + 1]); all.Add(half[i + 2]); }
            return Outline(all.ToArray());
        }

        /// <summary>
        /// Contorno suave que pasa por los puntos, en sentido antihorario. Van de a tres: x, y, y un 1 si ahí hay una
        /// esquina viva (0 si la curva sigue de largo). Las medidas son de dibujo; salen divididas por 50.
        /// </summary>
        static List<Vector2> Outline(params int[] data)
        {
            const int Steps = 6;                       // tramos entre cada par de puntos
            int n = data.Length / 3;
            Vector2 At(int i) { i = (i + n) % n; return new Vector2(data[i * 3], data[i * 3 + 1]) / 50f; }
            bool Corner(int i) => data[(i + n) % n * 3 + 2] == 1;

            var p = new List<Vector2>(n * Steps);
            for (int i = 0; i < n; i++)
            {
                Vector2 a = At(i), b = At(i + 1);
                float chord = (b - a).magnitude;
                Vector2 ta = Corner(i) ? b - a : (b - At(i - 1)).normalized * chord;
                Vector2 tb = Corner(i + 1) ? b - a : (At(i + 2) - a).normalized * chord;
                for (int k = 0; k < Steps; k++)
                {
                    float t = k / (float)Steps, t2 = t * t, t3 = t2 * t;
                    p.Add((2 * t3 - 3 * t2 + 1) * a + (t3 - 2 * t2 + t) * ta + (-2 * t3 + 3 * t2) * b + (t3 - t2) * tb);
                }
            }
            return p;
        }
    }
}
