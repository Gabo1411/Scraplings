using System.Collections.Generic;
using UnityEngine;

namespace CardboardPets.Core
{
    /// <summary>
    /// Utilidades geométricas 2D para convertir un trazo a mano alzada en un polígono
    /// simple, antihorario y triangulable.
    /// </summary>
    public static class PolygonUtils
    {
        public static float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;

        public static float SignedArea(IList<Vector2> p)
        {
            float a = 0f;
            for (int i = 0, n = p.Count; i < n; i++)
                a += Cross(p[i], p[(i + 1) % n]);
            return a * 0.5f;
        }

        public static void EnsureCounterClockwise(List<Vector2> p)
        {
            if (SignedArea(p) < 0f) p.Reverse();
        }

        public static float Perimeter(IList<Vector2> p)
        {
            float len = 0f;
            for (int i = 0, n = p.Count; i < n; i++)
                len += Vector2.Distance(p[i], p[(i + 1) % n]);
            return len;
        }

        public static Rect Bounds(IList<Vector2> p)
        {
            Vector2 min = p[0], max = p[0];
            for (int i = 1; i < p.Count; i++)
            {
                min = Vector2.Min(min, p[i]);
                max = Vector2.Max(max, p[i]);
            }
            return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }

        /// <summary>Subdivide cada arista para que no haya puntos más separados que spacing (conserva las esquinas).</summary>
        public static List<Vector2> Resample(IList<Vector2> closed, float spacing)
        {
            var r = new List<Vector2>();
            for (int i = 0, n = closed.Count; i < n; i++)
            {
                Vector2 a = closed[i], b = closed[(i + 1) % n];
                int k = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(a, b) / spacing));
                for (int j = 0; j < k; j++) r.Add(Vector2.Lerp(a, b, j / (float)k));
            }
            return r;
        }

        /// <summary>Distancia de q al polígono: 0 si está dentro, o la distancia al borde si está fuera.</summary>
        public static float DistanceToPolygon(IList<Vector2> poly, Vector2 q)
        {
            bool inside = false;
            float best = float.MaxValue;
            for (int i = 0, n = poly.Count, j = n - 1; i < n; j = i++)
            {
                Vector2 a = poly[i], b = poly[j];
                if ((a.y > q.y) != (b.y > q.y) && q.x < (b.x - a.x) * (q.y - a.y) / (b.y - a.y) + a.x)
                    inside = !inside;
                best = Mathf.Min(best, DistanceToSegment(q, a, b));
            }
            return inside ? 0f : best;
        }

        // ---------------------------------------------------------------- Envolvente convexa

        /// <summary>
        /// Envolvente convexa (antihoraria) de un conjunto de puntos, con a lo sumo maxPoints vértices
        /// (se reparten de forma pareja si hay más). Sirve para colliders convexos baratos.
        /// </summary>
        public static List<Vector2> ConvexHull(IList<Vector2> points, int maxPoints = 24)
        {
            var pts = new List<Vector2>(points);
            pts.Sort((a, b) => a.x != b.x ? a.x.CompareTo(b.x) : a.y.CompareTo(b.y));
            if (pts.Count < 3) return pts;

            var hull = new List<Vector2>();
            for (int pass = 0; pass < 2; pass++)
            {
                int start = hull.Count;
                for (int i = 0; i < pts.Count; i++)
                {
                    var p = pass == 0 ? pts[i] : pts[pts.Count - 1 - i];
                    while (hull.Count >= start + 2 && Cross(hull[hull.Count - 2], hull[hull.Count - 1], p) <= 0f)
                        hull.RemoveAt(hull.Count - 1);
                    hull.Add(p);
                }
                hull.RemoveAt(hull.Count - 1);
            }

            if (hull.Count > maxPoints)
            {
                var reduced = new List<Vector2>(maxPoints);
                for (int i = 0; i < maxPoints; i++) reduced.Add(hull[Mathf.Min(hull.Count - 1, Mathf.RoundToInt(i * (hull.Count / (float)maxPoints)))]);
                return reduced;
            }
            return hull;
        }

        static float Cross(Vector2 o, Vector2 a, Vector2 b) => (a.x - o.x) * (b.y - o.y) - (a.y - o.y) * (b.x - o.x);

        // ---------------------------------------------------------------- Simplificación

        /// <summary>Ramer-Douglas-Peucker sobre un polígono cerrado.</summary>
        public static List<Vector2> Simplify(IList<Vector2> closed, float epsilon)
        {
            int n = closed.Count;
            if (n <= 3) return new List<Vector2>(closed);

            var pts = new List<Vector2>(closed) { closed[0] };
            var keep = new bool[pts.Count];
            keep[0] = keep[pts.Count - 1] = true;
            Rdp(pts, 0, pts.Count - 1, epsilon, keep);

            var result = new List<Vector2>();
            for (int i = 0; i < pts.Count - 1; i++)
                if (keep[i]) result.Add(pts[i]);
            return result;
        }

        static void Rdp(List<Vector2> pts, int first, int last, float eps, bool[] keep)
        {
            var stack = new Stack<(int, int)>();
            stack.Push((first, last));
            while (stack.Count > 0)
            {
                var (a, b) = stack.Pop();
                float maxD = 0f;
                int idx = -1;
                for (int i = a + 1; i < b; i++)
                {
                    float d = DistanceToSegment(pts[i], pts[a], pts[b]);
                    if (d > maxD) { maxD = d; idx = i; }
                }
                if (idx >= 0 && maxD > eps)
                {
                    keep[idx] = true;
                    stack.Push((a, idx));
                    stack.Push((idx, b));
                }
            }
        }

        public static float DistanceToSegment(Vector2 p, Vector2 a, Vector2 b)
        {
            return Vector2.Distance(p, ClosestPointOnSegment(p, a, b));
        }

        public static Vector2 ClosestPointOnSegment(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 ab = b - a;
            float len2 = ab.sqrMagnitude;
            if (len2 < 1e-12f) return a;
            float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / len2);
            return a + ab * t;
        }

        /// <summary>Punto más cercano a q sobre una polilínea cerrada.</summary>
        public static Vector2 ClosestPointOnClosed(IList<Vector2> poly, Vector2 q, out float distance)
        {
            Vector2 best = poly[0];
            float bestD = float.MaxValue;
            for (int i = 0, n = poly.Count; i < n; i++)
            {
                Vector2 c = ClosestPointOnSegment(q, poly[i], poly[(i + 1) % n]);
                float d = (c - q).sqrMagnitude;
                if (d < bestD) { bestD = d; best = c; }
            }
            distance = Mathf.Sqrt(bestD);
            return best;
        }

        // ---------------------------------------------------------------- Auto-intersecciones

        static bool SegmentIntersect(Vector2 a, Vector2 b, Vector2 c, Vector2 d, out Vector2 x)
        {
            x = default;
            Vector2 r = b - a, s = d - c;
            float rxs = Cross(r, s);
            if (Mathf.Abs(rxs) < 1e-9f) return false;
            Vector2 qp = c - a;
            float t = Cross(qp, s) / rxs;
            float u = Cross(qp, r) / rxs;
            if (t > 0f && t < 1f && u > 0f && u < 1f)
            {
                x = a + t * r;
                return true;
            }
            return false;
        }

        /// <summary>
        /// Elimina lazos: cuando dos segmentos se cruzan se queda con el lazo de mayor área
        /// (así un "sobrecorte" al cerrar no se come todo el cuerpo).
        /// </summary>
        public static bool RemoveSelfIntersections(List<Vector2> p, int maxIterations = 256)
        {
            bool changed = false;
            for (int iter = 0; iter < maxIterations; iter++)
            {
                bool found = false;
                int n = p.Count;
                for (int i = 0; i < n && !found; i++)
                {
                    Vector2 a = p[i], b = p[(i + 1) % n];
                    for (int j = i + 2; j < n; j++)
                    {
                        if (i == 0 && j == n - 1) continue;
                        Vector2 c = p[j], d = p[(j + 1) % n];
                        if (!SegmentIntersect(a, b, c, d, out Vector2 x)) continue;

                        var loop = new List<Vector2> { x };
                        for (int k = i + 1; k <= j; k++) loop.Add(p[k]);

                        var rest = new List<Vector2>();
                        for (int k = 0; k <= i; k++) rest.Add(p[k]);
                        rest.Add(x);
                        for (int k = j + 1; k < n; k++) rest.Add(p[k]);

                        var keepList = Mathf.Abs(SignedArea(loop)) >= Mathf.Abs(SignedArea(rest)) ? loop : rest;
                        p.Clear();
                        p.AddRange(keepList);
                        found = changed = true;
                        break;
                    }
                }
                if (!found) break;
            }
            return changed;
        }

        public static bool IsSimple(IList<Vector2> p)
        {
            int n = p.Count;
            for (int i = 0; i < n; i++)
                for (int j = i + 2; j < n; j++)
                {
                    if (i == 0 && j == n - 1) continue;
                    if (SegmentIntersect(p[i], p[(i + 1) % n], p[j], p[(j + 1) % n], out _)) return false;
                }
            return true;
        }

        /// <summary>
        /// Pipeline completo: quita duplicados, simplifica, elimina lazos, orienta antihorario
        /// y valida. El resultado es seguro para triangular.
        /// </summary>
        public static bool TryClean(IList<Vector2> raw, float epsilon, float minArea,
                                    out List<Vector2> result, out string error)
        {
            result = null;
            error = null;
            if (raw == null || raw.Count < 3) { error = "Muy pocos puntos."; return false; }

            var p = new List<Vector2>(raw.Count);
            foreach (var v in raw)
                if (p.Count == 0 || (v - p[p.Count - 1]).sqrMagnitude > 1e-6f) p.Add(v);
            if (p.Count > 1 && (p[0] - p[p.Count - 1]).sqrMagnitude < 1e-6f) p.RemoveAt(p.Count - 1);

            p = Simplify(p, epsilon);
            RemoveSelfIntersections(p);
            p = Simplify(p, epsilon * 0.5f);
            RemoveSelfIntersections(p);

            if (p.Count < 3) { error = "El recorte quedó degenerado."; return false; }
            if (Mathf.Abs(SignedArea(p)) < minArea) { error = "El recorte es demasiado pequeño."; return false; }
            if (!IsSimple(p)) { error = "No se pudo limpiar el recorte (se cruza)."; return false; }

            EnsureCounterClockwise(p);
            result = p;
            return true;
        }

        // ---------------------------------------------------------------- Normalización

        /// <summary>Escala para que la dimensión mayor mida targetSize, centra en X y apoya la base en Y=0.</summary>
        public static List<Vector2> NormalizeToBase(IList<Vector2> p, float targetSize)
        {
            Rect b = Bounds(p);
            float scale = targetSize / Mathf.Max(b.width, b.height, 1e-4f);
            var r = new List<Vector2>(p.Count);
            foreach (var v in p)
                r.Add(new Vector2((v.x - b.center.x) * scale, (v.y - b.yMin) * scale));
            return r;
        }

        // ---------------------------------------------------------------- Triangulación

        static bool PointInTriangle(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
        {
            const float eps = -1e-7f;
            return Cross(b - a, p - a) >= eps && Cross(c - b, p - b) >= eps && Cross(a - c, p - c) >= eps;
        }

        /// <summary>Ear clipping. Requiere polígono simple y antihorario. Devuelve índices (triángulos CCW).</summary>
        public static int[] Triangulate(IList<Vector2> poly)
        {
            int n = poly.Count;
            if (n < 3) return new int[0];

            var idx = new List<int>(n);
            for (int i = 0; i < n; i++) idx.Add(i);
            var tris = new List<int>((n - 2) * 3);

            int guard = 0;
            while (idx.Count > 3 && guard++ < n * n + 16)
            {
                int m = idx.Count;
                bool clipped = false;
                for (int k = 0; k < m; k++)
                {
                    int i0 = idx[(k + m - 1) % m], i1 = idx[k], i2 = idx[(k + 1) % m];
                    Vector2 a = poly[i0], b = poly[i1], c = poly[i2];
                    if (Cross(b - a, c - b) <= 1e-9f) continue; // reflejo o colineal

                    bool blocked = false;
                    for (int q = 0; q < m; q++)
                    {
                        int iq = idx[q];
                        if (iq == i0 || iq == i1 || iq == i2) continue;
                        if (PointInTriangle(poly[iq], a, b, c)) { blocked = true; break; }
                    }
                    if (blocked) continue;

                    tris.Add(i0); tris.Add(i1); tris.Add(i2);
                    idx.RemoveAt(k);
                    clipped = true;
                    break;
                }

                if (!clipped)
                {
                    // Caso degenerado: descarta el vértice más colineal para poder avanzar.
                    int best = 0;
                    float bestV = float.MaxValue;
                    for (int k = 0; k < m; k++)
                    {
                        Vector2 a = poly[idx[(k + m - 1) % m]], b = poly[idx[k]], c = poly[idx[(k + 1) % m]];
                        float v = Mathf.Abs(Cross(b - a, c - b));
                        if (v < bestV) { bestV = v; best = k; }
                    }
                    idx.RemoveAt(best);
                }
            }

            if (idx.Count == 3) { tris.Add(idx[0]); tris.Add(idx[1]); tris.Add(idx[2]); }
            return tris.ToArray();
        }
    }
}
