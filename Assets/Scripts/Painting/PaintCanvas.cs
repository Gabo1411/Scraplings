using System.Collections.Generic;
using UnityEngine;

namespace CardboardPets.Painting
{
    /// <summary>
    /// Lienzo de pintura sobre la cara de cartón. Guarda una capa RGBA editable y compone
    /// el resultado sobre la textura base de cartón (la fibra se transparenta ligeramente).
    /// Cada trazo se acumula con "máximo" para que la opacidad no se sume al solaparse los sellos.
    /// </summary>
    public class PaintCanvas
    {
        public const int MaxHistory = 12;

        public readonly int Size;
        public Texture2D Texture { get; private set; }
        public Color32[] Layer => layer;

        readonly Color32[] basePx, finalPx;
        readonly float[] strokeA;
        Color32[] layer, snapshot;
        readonly List<Color32[]> undo = new List<Color32[]>();
        readonly List<Color32[]> redo = new List<Color32[]>();

        bool dirty, strokeActive;
        int minX, minY, maxX, maxY;

        public bool CanUndo => undo.Count > 0;
        public bool CanRedo => redo.Count > 0;

        public PaintCanvas(int size, Color32[] basePixels, Color32[] existingLayer = null)
        {
            Size = size;
            basePx = basePixels;
            finalPx = new Color32[size * size];
            strokeA = new float[size * size];
            layer = existingLayer != null && existingLayer.Length == size * size
                ? (Color32[])existingLayer.Clone()
                : new Color32[size * size];

            Texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = "PaintedFace", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear
            };
            RecomputeAll();
            Apply(true);
        }

        // ------------------------------------------------------------------ Composición

        /// <summary>Cuánto aclara u oscurece el cartón de debajo a la pintura (así se ve la fibra a través del color).</summary>
        static float ShadeFor(Color32 b)
        {
            float lum = (0.299f * b.r + 0.587f * b.g + 0.114f * b.b) / 255f;
            return Mathf.Lerp(1f, Mathf.Clamp(lum / 0.6f, 0.6f, 1.4f), 0.55f);
        }

        /// <summary>
        /// Reconstruye una capa de pintura editable a partir de una cara ya compuesta: donde la cara difiere del cartón
        /// hay pintura (opaca, con el color deshecho del sombreado). Sirve para retocar criaturas y accesorios guardados
        /// sin su capa.
        /// </summary>
        public static Color32[] ExtractLayer(Color32[] face, Color32[] basePixels)
        {
            var layer = new Color32[face.Length];
            for (int i = 0; i < face.Length; i++)
            {
                Color32 f = face[i], b = basePixels[i];
                int diff = Mathf.Max(Mathf.Abs(f.r - b.r), Mathf.Max(Mathf.Abs(f.g - b.g), Mathf.Abs(f.b - b.b)));
                if (diff <= 3) continue;                                   // cartón sin pintar
                float shade = ShadeFor(b);
                layer[i] = new Color32(
                    (byte)Mathf.Clamp(f.r / shade + 0.5f, 0f, 255f),
                    (byte)Mathf.Clamp(f.g / shade + 0.5f, 0f, 255f),
                    (byte)Mathf.Clamp(f.b / shade + 0.5f, 0f, 255f), 255);
            }
            return layer;
        }

        /// <summary>
        /// Pasa una capa de pintura de un encuadre a otro: al recortar una pieza la textura abarca menos, y así cada
        /// punto del cartón conserva su color. Cada rectángulo es la zona de la forma que cubre la textura.
        /// </summary>
        public static Color32[] Reframe(Color32[] layer, int size, Rect from, Rect to)
        {
            float fromSide = Mathf.Max(from.width, from.height, 1e-4f), toSide = Mathf.Max(to.width, to.height, 1e-4f);
            var result = new Color32[layer.Length];
            for (int y = 0; y < size; y++)
            {
                float v = (to.yMin + (y + 0.5f) / size * toSide - from.yMin) / fromSide * size - 0.5f;
                int y0 = Mathf.Clamp(Mathf.FloorToInt(v), 0, size - 1), y1 = Mathf.Min(y0 + 1, size - 1);
                float ty = Mathf.Clamp01(v - y0);
                for (int x = 0; x < size; x++)
                {
                    float u = (to.xMin + (x + 0.5f) / size * toSide - from.xMin) / fromSide * size - 0.5f;
                    int x0 = Mathf.Clamp(Mathf.FloorToInt(u), 0, size - 1), x1 = Mathf.Min(x0 + 1, size - 1);
                    float tx = Mathf.Clamp01(u - x0);
                    Color32 a = layer[y0 * size + x0], b = layer[y0 * size + x1], c = layer[y1 * size + x0], d = layer[y1 * size + x1];
                    float wa = (1f - tx) * (1f - ty) * a.a, wb = tx * (1f - ty) * b.a, wc = (1f - tx) * ty * c.a, wd = tx * ty * d.a;
                    float alpha = wa + wb + wc + wd;
                    if (alpha < 0.5f) continue;
                    result[y * size + x] = new Color32(                      // el color pesa según cuánto hay pintado
                        (byte)((a.r * wa + b.r * wb + c.r * wc + d.r * wd) / alpha + 0.5f),
                        (byte)((a.g * wa + b.g * wb + c.g * wc + d.g * wd) / alpha + 0.5f),
                        (byte)((a.b * wa + b.b * wb + c.b * wc + d.b * wd) / alpha + 0.5f),
                        (byte)Mathf.Min(255f, alpha + 0.5f));
                }
            }
            return result;
        }

        public static Color32 Compose(Color32 b, Color32 p)
        {
            if (p.a == 0) return b;
            float la = p.a / 255f;
            float shade = ShadeFor(b);
            float r = Mathf.Lerp(b.r, Mathf.Min(255f, p.r * shade), la);
            float g = Mathf.Lerp(b.g, Mathf.Min(255f, p.g * shade), la);
            float bl = Mathf.Lerp(b.b, Mathf.Min(255f, p.b * shade), la);
            return new Color32((byte)(r + 0.5f), (byte)(g + 0.5f), (byte)(bl + 0.5f), 255);
        }

        static Color32 Over(Color32 under, float cr, float cg, float cb, float a)
        {
            float sa = under.a / 255f;
            float oa = a + sa * (1f - a);
            if (oa <= 1e-5f) return under;
            float k = sa * (1f - a);
            return new Color32(
                (byte)Mathf.Clamp((cr * a + under.r * k) / oa + 0.5f, 0f, 255f),
                (byte)Mathf.Clamp((cg * a + under.g * k) / oa + 0.5f, 0f, 255f),
                (byte)Mathf.Clamp((cb * a + under.b * k) / oa + 0.5f, 0f, 255f),
                (byte)Mathf.Clamp(oa * 255f + 0.5f, 0f, 255f));
        }

        static Color32 EraseOp(Color32 under, float a)
        {
            under.a = (byte)Mathf.Clamp(under.a * (1f - a) + 0.5f, 0f, 255f);
            return under;
        }

        void RecomputeAll()
        {
            for (int i = 0; i < finalPx.Length; i++) finalPx[i] = Compose(basePx[i], layer[i]);
            dirty = true;
        }

        public void Apply(bool force = false)
        {
            if (!dirty && !force) return;
            Texture.SetPixels32(finalPx);
            Texture.Apply(false);
            dirty = false;
        }

        // ------------------------------------------------------------------ Trazos

        public void BeginStroke()
        {
            if (strokeActive) EndStroke();
            PushUndo();
            snapshot = undo[undo.Count - 1];
            strokeActive = true;
            minX = minY = int.MaxValue;
            maxX = maxY = int.MinValue;
        }

        void PushUndo()
        {
            undo.Add((Color32[])layer.Clone());
            if (undo.Count > MaxHistory) undo.RemoveAt(0);
            redo.Clear();
        }

        public void EndStroke()
        {
            if (!strokeActive) return;
            strokeActive = false;
            if (maxX < minX) return;
            for (int y = minY; y <= maxY; y++)
                System.Array.Clear(strokeA, y * Size + minX, maxX - minX + 1);
        }

        /// <summary>Sello circular en coordenadas de píxel. Debe llamarse entre BeginStroke y EndStroke.</summary>
        public void Stamp(float cx, float cy, float radius, Color color, float opacity, float hardness, bool erase)
        {
            if (!strokeActive || radius <= 0.25f) return;

            float cr = color.r * 255f, cg = color.g * 255f, cb = color.b * 255f;
            hardness = Mathf.Clamp(hardness, 0f, 0.999f);
            int x0 = Mathf.Max(0, Mathf.FloorToInt(cx - radius)), x1 = Mathf.Min(Size - 1, Mathf.CeilToInt(cx + radius));
            int y0 = Mathf.Max(0, Mathf.FloorToInt(cy - radius)), y1 = Mathf.Min(Size - 1, Mathf.CeilToInt(cy + radius));
            if (x1 < x0 || y1 < y0) return;

            for (int y = y0; y <= y1; y++)
            {
                float dy = y + 0.5f - cy;
                int row = y * Size;
                for (int x = x0; x <= x1; x++)
                {
                    float dx = x + 0.5f - cx;
                    float d = Mathf.Sqrt(dx * dx + dy * dy) / radius;
                    if (d >= 1f) continue;

                    float f = 1f;
                    if (d > hardness)
                    {
                        float t = (1f - d) / (1f - hardness);
                        f = t * t * (3f - 2f * t);
                    }
                    float a = opacity * f * Mathf.Clamp01((1f - d) * radius); // borde anti-alias
                    int i = row + x;
                    if (a <= strokeA[i]) continue;
                    strokeA[i] = a;

                    layer[i] = erase ? EraseOp(snapshot[i], a) : Over(snapshot[i], cr, cg, cb, a);
                    finalPx[i] = Compose(basePx[i], layer[i]);
                }
            }

            minX = Mathf.Min(minX, x0); maxX = Mathf.Max(maxX, x1);
            minY = Mathf.Min(minY, y0); maxY = Mathf.Max(maxY, y1);
            dirty = true;
        }

        /// <summary>Sellos a lo largo de un segmento (incluye ambos extremos).</summary>
        public void StampSegment(Vector2 from, Vector2 to, float radius, Color color, float opacity, float hardness, bool erase)
        {
            float dist = Vector2.Distance(from, to);
            float step = Mathf.Max(0.75f, radius * 0.2f);
            int n = Mathf.Max(1, Mathf.CeilToInt(dist / step));
            for (int i = 0; i <= n; i++)
            {
                Vector2 p = Vector2.Lerp(from, to, i / (float)n);
                Stamp(p.x, p.y, radius, color, opacity, hardness, erase);
            }
        }

        /// <summary>Rellena (o borra) toda la capa como un único paso de historial.</summary>
        public void FillAll(Color color, float opacity, bool erase)
        {
            if (strokeActive) EndStroke();
            PushUndo();
            snapshot = undo[undo.Count - 1];
            float cr = color.r * 255f, cg = color.g * 255f, cb = color.b * 255f;
            for (int i = 0; i < layer.Length; i++)
                layer[i] = erase ? EraseOp(snapshot[i], opacity) : Over(snapshot[i], cr, cg, cb, opacity);
            RecomputeAll();
        }

        // ------------------------------------------------------------------ Historial

        public bool Undo()
        {
            if (strokeActive) EndStroke();
            if (undo.Count == 0) return false;
            redo.Add((Color32[])layer.Clone());
            layer = undo[undo.Count - 1];
            undo.RemoveAt(undo.Count - 1);
            RecomputeAll();
            return true;
        }

        public bool Redo()
        {
            if (strokeActive) EndStroke();
            if (redo.Count == 0) return false;
            undo.Add((Color32[])layer.Clone());
            layer = redo[redo.Count - 1];
            redo.RemoveAt(redo.Count - 1);
            RecomputeAll();
            return true;
        }

        public Color32 PixelAt(int x, int y) => layer[y * Size + x];
        public Color32 FinalAt(int x, int y) => finalPx[y * Size + x];
    }
}
