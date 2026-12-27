using System.Collections.Generic;
using UnityEngine;

namespace CardboardPets.Core
{
    /// <summary>
    /// Un contorno cerrado parametrizado por longitud de arco. Sirve para que el corte avance "sobre rieles":
    /// la hoja solo mira una ventana alrededor de lo ya cortado y no salta a otro tramo cercano (por ejemplo,
    /// cuando el final del trazo queda pegado al inicio).
    /// </summary>
    public class ContourPath
    {
        readonly IList<Vector2> pts;
        readonly float[] cum;                     // longitud acumulada (n + 1 valores)

        public float Length { get; }
        public int Count => pts.Count;
        readonly int segments;                    // un contorno abierto no tiene el tramo del último punto al primero

        public ContourPath(IList<Vector2> contour, bool open = false)
        {
            pts = contour;
            int n = pts.Count;
            segments = open ? n - 1 : n;
            cum = new float[segments + 1];
            for (int i = 0; i < segments; i++) cum[i + 1] = cum[i] + Vector2.Distance(pts[i], pts[(i + 1) % n]);
            Length = cum[segments];
        }

        /// <summary>Punto del contorno a la distancia s desde su inicio.</summary>
        public Vector2 PointAt(float s)
        {
            int n = pts.Count;
            s = Mathf.Clamp(s, 0f, Length);
            int i = 0;
            while (i < segments - 1 && cum[i + 1] < s) i++;
            float segLen = cum[i + 1] - cum[i];
            float t = segLen > 1e-6f ? (s - cum[i]) / segLen : 0f;
            return Vector2.Lerp(pts[i], pts[(i + 1) % n], t);
        }

        /// <summary>
        /// Punto del contorno más cercano a p, buscando solo en la ventana [s0 - back, s0 + ahead].
        /// Devuelve su posición de arco y el punto en "closest".
        /// </summary>
        public float ProjectInWindow(Vector2 p, float s0, float back, float ahead, out Vector2 closest)
        {
            int n = pts.Count;
            float lo = Mathf.Max(0f, s0 - back), hi = Mathf.Min(Length, s0 + ahead);
            float bestD = float.MaxValue, bestS = Mathf.Clamp(s0, 0f, Length);
            closest = PointAt(s0);
            for (int i = 0; i < segments; i++)
            {
                float a0 = cum[i], a1 = cum[i + 1];
                if (a1 < lo || a0 > hi) continue;
                Vector2 A = pts[i], B = pts[(i + 1) % n];
                float seg = a1 - a0;
                float t0 = seg > 1e-6f ? Mathf.Clamp01((lo - a0) / seg) : 0f;
                float t1 = seg > 1e-6f ? Mathf.Clamp01((hi - a0) / seg) : 1f;
                Vector2 P = Vector2.Lerp(A, B, t0), Q = Vector2.Lerp(A, B, t1);
                Vector2 PQ = Q - P;
                float len2 = PQ.sqrMagnitude;
                float u = len2 > 1e-8f ? Mathf.Clamp01(Vector2.Dot(p - P, PQ) / len2) : 0f;
                Vector2 c = P + PQ * u;
                float d = (p - c).sqrMagnitude;
                if (d < bestD)
                {
                    bestD = d;
                    closest = c;
                    bestS = Mathf.Lerp(a0 + seg * t0, a0 + seg * t1, u);
                }
            }
            return bestS;
        }
    }
}
