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
                                 float smoothAngle = 50f, Rect uvArea = default, IList<Vector2[]> holes = null, IList<Vector2[]> parts = null)
        {
            if (edgeTileLength <= 0f) edgeTileLength = Mathf.Max(thickness, 0.01f) * EdgeTileInThicknesses;
            float h = thickness * 0.5f;
            Rect b = uvArea.width > 0f ? uvArea : PolygonUtils.Bounds(poly, parts);
            float uvScale = 1f / Mathf.Max(b.width, b.height, 1e-4f);

            var verts = new List<Vector3>();
            var norms = new List<Vector3>();
            var uvs = new List<Vector2>();
            var faceTris = new List<int>();
            var backTris = new List<int>();
            var edgeTris = new List<int>();
            float u = 0f;

            var outlines = new List<IList<Vector2>> { poly };
            if (parts != null) foreach (var part in parts) outlines.Add(part);

            foreach (var outline in outlines)
            {
                var inside = HolesOf(outline, holes, outlines);
                var ring = PolygonUtils.Bridge(outline, inside);      // las caras: contorno y huecos como un solo polígono
                int n = ring.Count;
                int[] tris = PolygonUtils.Triangulate(ring);
                int start = verts.Count;

                // Frente (n vértices) y dorso (otros n)
                for (int side = 0; side < 2; side++)
                    for (int i = 0; i < n; i++)
                    {
                        Vector2 p = ring[i];
                        verts.Add(new Vector3(p.x, p.y, side == 0 ? -h : h));
                        norms.Add(side == 0 ? Vector3.back : Vector3.forward);
                        uvs.Add(new Vector2((p.x - b.xMin) * uvScale, (p.y - b.yMin) * uvScale));
                    }
                for (int t = 0; t < tris.Length; t += 3)
                {
                    int a = start + tris[t], bb = start + tris[t + 1], c = start + tris[t + 2];
                    faceTris.Add(a); faceTris.Add(c); faceTris.Add(bb);                 // frente (invertido)
                    backTris.Add(n + a); backTris.Add(n + bb); backTris.Add(n + c);     // dorso
                }

                // Canto: el contorno y, aparte, la pared de cada hueco (recorrida en sentido horario).
                Wall(outline);
                if (inside != null)
                    foreach (var hole in inside)
                    {
                        var cw = new List<Vector2>(hole);
                        if (PolygonUtils.SignedArea(cw) > 0f) cw.Reverse();
                        Wall(cw);
                    }
            }

            void Wall(IList<Vector2> loop)
            {
                int count = loop.Count;
                var edgeNormal = new Vector3[count];
                for (int i = 0; i < count; i++)
                {
                    Vector2 d = loop[(i + 1) % count] - loop[i];
                    Vector2 nn = new Vector2(d.y, -d.x).normalized; // hacia fuera del material
                    edgeNormal[i] = new Vector3(nn.x, nn.y, 0f);
                }

                for (int i = 0; i < count; i++)
                {
                    int j = (i + 1) % count;
                    Vector2 pi = loop[i], pj = loop[j];
                    float du = Vector2.Distance(pi, pj) / edgeTileLength;

                    Vector3 nStart = Blend(edgeNormal[(i + count - 1) % count], edgeNormal[i], smoothAngle);
                    Vector3 nEnd = Blend(edgeNormal[j], edgeNormal[i], smoothAngle);

                    int baseIdx = verts.Count;
                    verts.Add(new Vector3(pi.x, pi.y, -h)); norms.Add(nStart); uvs.Add(new Vector2(u, 0f));
                    verts.Add(new Vector3(pj.x, pj.y, -h)); norms.Add(nEnd);   uvs.Add(new Vector2(u + du, 0f));
                    verts.Add(new Vector3(pj.x, pj.y, h));  norms.Add(nEnd);   uvs.Add(new Vector2(u + du, 1f));
                    verts.Add(new Vector3(pi.x, pi.y, h));  norms.Add(nStart); uvs.Add(new Vector2(u, 1f));

                    edgeTris.Add(baseIdx); edgeTris.Add(baseIdx + 1); edgeTris.Add(baseIdx + 2);
                    edgeTris.Add(baseIdx); edgeTris.Add(baseIdx + 2); edgeTris.Add(baseIdx + 3);
                    u += du;
                }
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

        /// <summary>Los huecos de ese contorno. Si hay una pieza dentro del hueco de otra, cada hueco es de la más chica que lo rodea.</summary>
        static List<Vector2[]> HolesOf(IList<Vector2> outline, IList<Vector2[]> holes, List<IList<Vector2>> outlines)
        {
            if (holes == null) return null;
            var list = new List<Vector2[]>();
            foreach (var hole in holes)
            {
                IList<Vector2> owner = outlines.Count == 1 ? outlines[0] : null;
                float best = float.MaxValue;
                if (owner == null)
                    foreach (var o in outlines)
                    {
                        if (!PolygonUtils.Contains(o, hole[0])) continue;
                        float area = Mathf.Abs(PolygonUtils.SignedArea(o));
                        if (area < best) { best = area; owner = o; }
                    }
                if (owner == outline) list.Add(hole);
            }
            return list.Count > 0 ? list : null;
        }

        /// <summary>Malla plana (solo frente) para sombras o previsualizaciones.</summary>
        public static Mesh BuildFlat(IList<Vector2> shape, IList<Vector2[]> holes = null, IList<Vector2[]> parts = null)
        {
            var verts = new List<Vector3>();
            var flat = new List<int>();
            var outlines = new List<IList<Vector2>> { shape };
            if (parts != null) foreach (var part in parts) outlines.Add(part);
            foreach (var outline in outlines)
            {
                var poly = PolygonUtils.Bridge(outline, HolesOf(outline, holes, outlines));
                int[] tris = PolygonUtils.Triangulate(poly);
                int start = verts.Count;
                foreach (var p in poly) verts.Add(new Vector3(p.x, p.y, 0f));
                for (int t = 0; t < tris.Length; t += 3)
                {
                    flat.Add(start + tris[t]); flat.Add(start + tris[t + 2]); flat.Add(start + tris[t + 1]);
                }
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
