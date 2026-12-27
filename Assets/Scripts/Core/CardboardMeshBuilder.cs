using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace CardboardPets.Core
{
    /// <summary>
    /// Extruye un polígono 2D (CCW, simple) a una lámina con grosor.
    /// Submesh 0 = frente (pintable), submesh 1 = canto (borde corrugado), submesh 2 = dorso (liso).
    /// Convención: frente en -Z (hacia una cámara que mira +Z), dorso en +Z.
    /// </summary>
    public static class CardboardMeshBuilder
    {
        /// <summary>Largo de una baldosa del canto (dos ondas), en grosores: así la onda guarda la proporción del cartón.</summary>
        public const float EdgeTileInThicknesses = 2.4f;

        /// <param name="edgeTileLength">0 = según el grosor.</param>
        /// <param name="uvArea">El rectángulo que abarca la textura de las caras; vacío = los límites de la forma.</param>
        public static Mesh Build(IList<Vector2> poly, float thickness, float edgeTileLength = 0f,
                                 float smoothAngle = 50f, Rect uvArea = default)
        {
            if (edgeTileLength <= 0f) edgeTileLength = Mathf.Max(thickness, 0.01f) * EdgeTileInThicknesses;
            int n = poly.Count;
            int[] tris = PolygonUtils.Triangulate(poly);
            float h = thickness * 0.5f;

            Rect b = uvArea.width > 0f ? uvArea : PolygonUtils.Bounds(poly);
            float uvScale = 1f / Mathf.Max(b.width, b.height, 1e-4f);

            var verts = new List<Vector3>(n * 6);
            var norms = new List<Vector3>(n * 6);
            var uvs = new List<Vector2>(n * 6);
            var faceTris = new List<int>(tris.Length);
            var backTris = new List<int>(tris.Length);
            var edgeTris = new List<int>(n * 6);

            // Frente (0..n-1) y dorso (n..2n-1)
            for (int i = 0; i < n; i++)
            {
                Vector2 p = poly[i];
                Vector2 uv = new Vector2((p.x - b.xMin) * uvScale, (p.y - b.yMin) * uvScale);
                verts.Add(new Vector3(p.x, p.y, -h)); norms.Add(Vector3.back); uvs.Add(uv);
            }
            for (int i = 0; i < n; i++)
            {
                Vector2 p = poly[i];
                Vector2 uv = new Vector2((p.x - b.xMin) * uvScale, (p.y - b.yMin) * uvScale);
                verts.Add(new Vector3(p.x, p.y, h)); norms.Add(Vector3.forward); uvs.Add(uv);
            }
            for (int t = 0; t < tris.Length; t += 3)
            {
                int a = tris[t], bb = tris[t + 1], c = tris[t + 2];
                faceTris.Add(a); faceTris.Add(c); faceTris.Add(bb);                 // frente (invertido)
                backTris.Add(n + a); backTris.Add(n + bb); backTris.Add(n + c);     // dorso
            }

            // Canto
            var edgeNormal = new Vector3[n];
            for (int i = 0; i < n; i++)
            {
                Vector2 d = poly[(i + 1) % n] - poly[i];
                Vector2 nn = new Vector2(d.y, -d.x).normalized; // exterior para CCW
                edgeNormal[i] = new Vector3(nn.x, nn.y, 0f);
            }

            float u = 0f;
            for (int i = 0; i < n; i++)
            {
                int j = (i + 1) % n;
                Vector2 pi = poly[i], pj = poly[j];
                float du = Vector2.Distance(pi, pj) / edgeTileLength;

                Vector3 nStart = Blend(edgeNormal[(i + n - 1) % n], edgeNormal[i], smoothAngle);
                Vector3 nEnd = Blend(edgeNormal[(j) % n], edgeNormal[i], smoothAngle);

                int baseIdx = verts.Count;
                verts.Add(new Vector3(pi.x, pi.y, -h)); norms.Add(nStart); uvs.Add(new Vector2(u, 0f));
                verts.Add(new Vector3(pj.x, pj.y, -h)); norms.Add(nEnd);   uvs.Add(new Vector2(u + du, 0f));
                verts.Add(new Vector3(pj.x, pj.y, h));  norms.Add(nEnd);   uvs.Add(new Vector2(u + du, 1f));
                verts.Add(new Vector3(pi.x, pi.y, h));  norms.Add(nStart); uvs.Add(new Vector2(u, 1f));

                edgeTris.Add(baseIdx); edgeTris.Add(baseIdx + 1); edgeTris.Add(baseIdx + 2);
                edgeTris.Add(baseIdx); edgeTris.Add(baseIdx + 2); edgeTris.Add(baseIdx + 3);
                u += du;
            }

            var mesh = new Mesh { name = "CardboardSheet", indexFormat = IndexFormat.UInt32 };
            mesh.SetVertices(verts);
            mesh.SetNormals(norms);
            mesh.SetUVs(0, uvs);
            mesh.subMeshCount = 3;
            mesh.SetTriangles(faceTris, 0);
            mesh.SetTriangles(edgeTris, 1);
            mesh.SetTriangles(backTris, 2);
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>Malla plana (solo frente) para sombras o previsualizaciones.</summary>
        public static Mesh BuildFlat(IList<Vector2> poly)
        {
            int n = poly.Count;
            int[] tris = PolygonUtils.Triangulate(poly);
            var verts = new List<Vector3>(n);
            var flat = new List<int>(tris.Length);
            foreach (var p in poly) verts.Add(new Vector3(p.x, p.y, 0f));
            for (int t = 0; t < tris.Length; t += 3)
            {
                flat.Add(tris[t]); flat.Add(tris[t + 2]); flat.Add(tris[t + 1]);
            }
            var mesh = new Mesh { name = "CardboardFlat" };
            mesh.SetVertices(verts);
            mesh.SetTriangles(flat, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        static Vector3 Blend(Vector3 other, Vector3 current, float maxAngle)
        {
            if (Vector3.Angle(other, current) <= maxAngle)
                return (other + current).normalized;
            return current;
        }
    }
}
