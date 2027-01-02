using System.Collections.Generic;
using UnityEngine;

namespace CardboardPets.Core
{
    /// <summary>
    /// Recortar una forma de cartón (una o varias piezas, con sus huecos) con un lazo cualquiera. Según por dónde pase
    /// queda un hueco, una muesca en el borde, la pieza partida en varias o una pieza menos.
    /// La forma son lazos sueltos: es cartón lo que queda dentro de una cantidad impar de ellos.
    /// </summary>
    public static class PolygonClip
    {
        const float Touch = 1e-4f;        // más cerca que esto, un punto "toca" un borde y el cálculo se volvería ambiguo
        const float MinStep = 0.004f;     // puntos consecutivos más juntos que esto se funden

        /// <summary>
        /// Quita de la forma lo que cae dentro de cut. En el resultado los contornos de las piezas van en sentido
        /// antihorario (ordenados del más grande al más chico) y los huecos en horario. Los restos de menos de minArea
        /// se descartan. Devuelve false si no se pudo calcular (no cambia nada).
        /// </summary>
        public static bool Subtract(IList<Vector2[]> loops, IList<Vector2> cut, float minArea, out List<Vector2[]> result)
        {
            result = null;
            if (cut == null || cut.Count < 3) return false;

            var subject = Oriented(loops);
            var blade = new List<Vector2>(cut);
            PolygonUtils.EnsureCounterClockwise(blade);

            // Si algún punto cae justo sobre un borde, se mueve el lazo un pelo (imperceptible) y se vuelve a probar.
            var random = new System.Random(12345);
            var tried = blade;
            for (int attempt = 0; attempt < 12; attempt++)
            {
                if (!Touching(subject, tried) && TrySubtract(subject, tried, out var raw))
                {
                    result = Tidy(raw, minArea);
                    return true;
                }
                float amount = Touch * (4f + attempt * 3f);
                tried = new List<Vector2>(blade.Count);
                foreach (var p in blade)
                    tried.Add(p + new Vector2((float)random.NextDouble() - 0.5f, (float)random.NextDouble() - 0.5f) * amount);
            }
            return false;
        }

        /// <summary>El área de cartón de una forma ya orientada (contornos positivos, huecos negativos).</summary>
        public static float Area(IList<Vector2[]> oriented)
        {
            float a = 0f;
            foreach (var loop in oriented) a += PolygonUtils.SignedArea(loop);
            return a;
        }

        /// <summary>Los lazos con el cartón siempre a la izquierda: contornos antihorarios y huecos horarios.</summary>
        public static List<Vector2[]> Oriented(IList<Vector2[]> loops)
        {
            var list = new List<Vector2[]>(loops.Count);
            for (int i = 0; i < loops.Count; i++)
            {
                var loop = (Vector2[])loops[i].Clone();
                int depth = 0;
                for (int k = 0; k < loops.Count; k++)
                    if (k != i && PolygonUtils.Contains(loops[k], loop[0])) depth++;
                bool wantPositive = depth % 2 == 0;
                if (PolygonUtils.SignedArea(loop) > 0f != wantPositive) System.Array.Reverse(loop);
                list.Add(loop);
            }
            return list;
        }

        static bool Touching(List<Vector2[]> subject, List<Vector2> cut)
        {
            foreach (var loop in subject)
                for (int i = 0; i < loop.Length; i++)
                {
                    Vector2 a = loop[i], b = loop[(i + 1) % loop.Length];
                    for (int j = 0; j < cut.Count; j++)
                    {
                        if (PolygonUtils.DistanceToSegment(a, cut[j], cut[(j + 1) % cut.Count]) < Touch) return true;
                        if (PolygonUtils.DistanceToSegment(cut[j], a, b) < Touch) return true;
                    }
                }
            return false;
        }

        static bool InRegion(List<Vector2[]> loops, Vector2 q)
        {
            bool inside = false;
            foreach (var loop in loops)
                if (PolygonUtils.Contains(loop, q)) inside = !inside;
            return inside;
        }

        static bool TrySubtract(List<Vector2[]> subject, List<Vector2> cut, out List<List<Vector2>> result)
        {
            result = new List<List<Vector2>>();
            var cutSplits = new List<(float t, Vector2 p)>[cut.Count];
            for (int j = 0; j < cut.Count; j++) cutSplits[j] = new List<(float, Vector2)>();
            var next = new Dictionary<Vector2, Vector2>();

            bool Edge(Vector2 from, Vector2 to)
            {
                if (next.ContainsKey(from)) return false;
                next.Add(from, to);
                return true;
            }

            var splits = new List<(float t, Vector2 p)>();
            foreach (var loop in subject)
                for (int i = 0; i < loop.Length; i++)
                {
                    Vector2 a = loop[i], b = loop[(i + 1) % loop.Length], r = b - a;
                    splits.Clear();
                    for (int j = 0; j < cut.Count; j++)
                    {
                        Vector2 c = cut[j], s = cut[(j + 1) % cut.Count] - c;
                        float rxs = PolygonUtils.Cross(r, s);
                        if (Mathf.Abs(rxs) < 1e-12f) continue;
                        float t = PolygonUtils.Cross(c - a, s) / rxs, u = PolygonUtils.Cross(c - a, r) / rxs;
                        if (t <= 0f || t >= 1f || u <= 0f || u >= 1f) continue;
                        Vector2 x = a + r * t;                  // el mismo punto para los dos bordes
                        splits.Add((t, x));
                        cutSplits[j].Add((u, x));
                    }
                    splits.Sort((p, q) => p.t.CompareTo(q.t));
                    // Del cartón se conservan los tramos de borde que quedan fuera del lazo.
                    Vector2 from = a;
                    for (int k = 0; k <= splits.Count; k++)
                    {
                        Vector2 to = k < splits.Count ? splits[k].p : b;
                        if (!PolygonUtils.Contains(cut, (from + to) * 0.5f) && !Edge(from, to)) return false;
                        from = to;
                    }
                }

            // Y del lazo, los tramos que pasan por el cartón: son el borde nuevo (recorrido al revés).
            for (int j = 0; j < cut.Count; j++)
            {
                var list = cutSplits[j];
                list.Sort((p, q) => p.t.CompareTo(q.t));
                Vector2 from = cut[j];
                for (int k = 0; k <= list.Count; k++)
                {
                    Vector2 to = k < list.Count ? list[k].p : cut[(j + 1) % cut.Count];
                    if (InRegion(subject, (from + to) * 0.5f) && !Edge(to, from)) return false;
                    from = to;
                }
            }

            while (next.Count > 0)
            {
                Vector2 start = default;
                foreach (var key in next.Keys) { start = key; break; }
                var loop = new List<Vector2>();
                Vector2 at = start;
                do
                {
                    if (!next.TryGetValue(at, out var to)) return false;
                    next.Remove(at);
                    loop.Add(at);
                    at = to;
                } while (!at.Equals(start));
                result.Add(loop);
            }
            return true;
        }

        /// <summary>Quita puntos amontonados y en línea recta, y descarta las migas.</summary>
        static List<Vector2[]> Tidy(List<List<Vector2>> raw, float minArea)
        {
            var outlines = new List<Vector2[]>();
            var holes = new List<Vector2[]>();
            foreach (var loop in raw)
            {
                var p = new List<Vector2>(loop.Count);
                foreach (var v in loop)
                    if (p.Count == 0 || (v - p[p.Count - 1]).sqrMagnitude > MinStep * MinStep) p.Add(v);
                while (p.Count > 2 && (p[0] - p[p.Count - 1]).sqrMagnitude <= MinStep * MinStep) p.RemoveAt(p.Count - 1);
                for (int i = p.Count - 1; i >= 0 && p.Count > 3; i--)
                {
                    Vector2 a = p[(i + p.Count - 1) % p.Count], b = p[(i + 1) % p.Count];
                    if (PolygonUtils.DistanceToSegment(p[i % p.Count], a, b) < 2e-4f) p.RemoveAt(i % p.Count);
                }
                if (p.Count < 3) continue;
                if (!PolygonUtils.IsSimple(p)) PolygonUtils.RemoveSelfIntersections(p);
                float area = PolygonUtils.SignedArea(p);
                if (p.Count < 3 || Mathf.Abs(area) < minArea) continue;
                (area > 0f ? outlines : holes).Add(p.ToArray());
            }
            outlines.Sort((a, b) => PolygonUtils.SignedArea(b).CompareTo(PolygonUtils.SignedArea(a)));
            // Un hueco de una pieza descartada se va con ella.
            holes.RemoveAll(h => !outlines.Exists(o => PolygonUtils.Contains(o, h[0])));
            outlines.AddRange(holes);
            return outlines;
        }
    }
}
