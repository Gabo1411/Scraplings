using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace CardboardPets.Core
{
    /// <summary>
    /// La geometría de una silueta simétrica. Se dibuja solo media figura: una línea abierta con x = distancia al eje,
    /// que empieza abajo sobre el eje y termina arriba sobre el eje. El resto sale reflejando.
    /// </summary>
    public static class SymmetricShape
    {
        /// <summary>
        /// Convierte un trazo (x = distancia al eje) en la media silueta limpia: el pie plano, sin cruzar el eje,
        /// sin lazos y con las dos puntas sobre el eje (la de abajo primero).
        /// </summary>
        public static bool TryHalf(IList<Vector2> stroke, float minHalf, float foot, float epsilon, float minArea,
                                   out List<Vector2> half, out string error, float minSpan = 1f)
        {
            half = null;
            if (stroke == null || stroke.Count < 4) { error = "El trazo es muy corto."; return false; }

            var pts = new List<Vector2>(stroke);
            if (pts[0].y > pts[pts.Count - 1].y) pts.Reverse();          // siempre de abajo hacia arriba

            float footY = float.MaxValue;
            foreach (var p in pts) footY = Mathf.Min(footY, p.y);
            footY += foot;
            for (int i = 0; i < pts.Count; i++)
                pts[i] = new Vector2(Mathf.Max(pts[i].x, minHalf), Mathf.Max(pts[i].y, footY));

            var closed = new List<Vector2> { new Vector2(0f, pts[0].y) };
            closed.AddRange(pts);
            closed.Add(new Vector2(0f, pts[pts.Count - 1].y));
            if (closed[closed.Count - 1].y - closed[0].y < minSpan)
            {
                error = "Empezá abajo, junto a la línea del medio, y terminá arriba.";
                return false;
            }

            if (!PolygonUtils.TryClean(closed, epsilon, minArea, out var clean, out error)) return false;

            int bottom = -1, top = -1, onAxis = 0;
            for (int i = 0; i < clean.Count; i++)
            {
                if (clean[i].x > 1e-4f) continue;
                onAxis++;
                if (bottom < 0 || clean[i].y < clean[bottom].y) bottom = i;
                if (top < 0 || clean[i].y > clean[top].y) top = i;
            }
            if (onAxis != 2 || bottom == top) { error = "El dibujo se cruza. Probá de nuevo."; return false; }

            // El polígono es antihorario: desde la punta de abajo se avanza por el costado hasta la de arriba.
            half = new List<Vector2>();
            for (int i = bottom; ; i = (i + 1) % clean.Count)
            {
                half.Add(clean[i]);
                if (i == top) break;
            }
            if (half.Count < 3) { half = null; error = "El dibujo se cruza. Probá de nuevo."; return false; }
            return true;
        }

        /// <summary>La silueta entera: la media y su reflejo (antihoraria).</summary>
        public static List<Vector2> Full(IList<Vector2> half)
        {
            var full = new List<Vector2>(half);
            for (int i = half.Count - 2; i >= 1; i--) full.Add(Mirror(half[i]));
            return full;
        }

        /// <summary>
        /// La silueta entera con su ranura para encastrar: de ancho "width", desde la mitad hasta arriba
        /// (fromTop) o desde abajo hasta la mitad.
        /// </summary>
        public static List<Vector2> Slotted(IList<Vector2> half, bool fromTop, float width)
        {
            int n = half.Count;
            float x = width * 0.5f;
            // Dónde el borde de la ranura corta el contorno, arriba y abajo (el primer y el último tramo salen del eje).
            var upper = Vector2.Lerp(half[n - 1], half[n - 2], x / Mathf.Max(half[n - 2].x, x));
            var lower = Vector2.Lerp(half[0], half[1], x / Mathf.Max(half[1].x, x));
            float mid = (upper.y + lower.y) * 0.5f;

            var right = new List<Vector2>(n + 2);
            if (fromTop)
            {
                for (int i = 0; i <= n - 2; i++) right.Add(half[i]);
                if ((upper - half[n - 2]).sqrMagnitude > 1e-6f) right.Add(upper);
                right.Add(new Vector2(x, mid));
                var poly = new List<Vector2>(right);
                for (int i = right.Count - 1; i >= 1; i--) poly.Add(Mirror(right[i]));
                return poly;
            }
            right.Add(new Vector2(x, mid));
            if ((lower - half[1]).sqrMagnitude > 1e-6f) right.Add(lower);
            for (int i = 1; i < n; i++) right.Add(half[i]);
            var full = new List<Vector2>(right);
            for (int i = right.Count - 2; i >= 0; i--) full.Add(Mirror(right[i]));
            return full;
        }

        static Vector2 Mirror(Vector2 p) => new Vector2(-p.x, p.y);
    }

    /// <summary>
    /// La geometría de una figura con base: una sola lámina parada sobre un disco de cartón. Se dibuja la figura
    /// entera y lo de abajo se aplana para que entre en la base.
    /// </summary>
    public static class StandeeShape
    {
        /// <summary>La banda de abajo (parte del alto) que cuenta como pie.</summary>
        const float FootBand = 0.06f;

        /// <summary>De dónde a dónde apoya la figura.</summary>
        public static void Foot(IList<Vector2> poly, out float left, out float right)
        {
            Rect b = PolygonUtils.Bounds(poly);
            float limit = b.yMin + b.height * FootBand;
            left = float.MaxValue;
            right = float.MinValue;
            foreach (var p in poly)
            {
                if (p.y > limit) continue;
                left = Mathf.Min(left, p.x);
                right = Mathf.Max(right, p.x);
            }
        }

        /// <summary>
        /// Radio de la base, en las unidades de la forma: tapa el pie y acompaña el ancho de la figura.
        /// </summary>
        public static float BaseRadius(IList<Vector2> poly)
        {
            Rect b = PolygonUtils.Bounds(poly);
            float unit = Mathf.Max(b.width, b.height, 1e-4f) / DecorationStore.StandardSize;    // así no depende de la escala
            Foot(poly, out float left, out float right);
            return Mathf.Max((right - left) * 0.5f + 0.35f * unit, b.width * 0.36f, 0.9f * unit);
        }

        /// <summary>El disco de la base (antihorario).</summary>
        public static List<Vector2> Circle(float radius, int points = 36)
        {
            var list = new List<Vector2>(points);
            for (int i = 0; i < points; i++)
            {
                float a = i / (float)points * Mathf.PI * 2f;
                list.Add(new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * radius);
            }
            return list;
        }

        /// <summary>Aplana el pie de un trazo cerrado (sin cambiar su punto de partida ni su sentido).</summary>
        public static List<Vector2> FlattenFoot(IList<Vector2> stroke)
        {
            Rect b = PolygonUtils.Bounds(stroke);
            float footY = b.yMin + Mathf.Max(0.25f, b.height * 0.05f);
            var list = new List<Vector2>(stroke.Count);
            foreach (var p in stroke)
            {
                var q = new Vector2(p.x, Mathf.Max(p.y, footY));
                if (list.Count == 0 || (q - list[list.Count - 1]).sqrMagnitude > 1e-6f) list.Add(q);
            }
            return list;
        }
    }

    /// <summary>
    /// Una decoración de la mesa: o dos láminas iguales de cartón encastradas en cruz, como las maquetas (un pino,
    /// un hongo), o una sola lámina sobre una base redonda (un cartel, un farol). Queda firme donde se la ponga.
    /// </summary>
    public class DecorationData
    {
        public string Id = System.Guid.NewGuid().ToString("N");
        public Vector2[] Half;              // en cruz: media silueta, x = distancia al eje, base en y = 0 (ver SymmetricShape)
        public Vector2[] Outline;           // con base: la figura entera, x = 0 en el medio del pie, base en y = 0
        public float Thickness = Viewer.ExtrusionViewer.DefaultThickness;
        public bool HasPosition;            // false = recién llegada del taller (se encastra en la mesa)
        public Vector3 Position;
        public float Yaw;                   // giro sobre la mesa (grados)

        // La pintura: una sola para las dos láminas y para sus dos caras, sobre el contorno entero (sin ranura).
        public Texture2D Face;              // cara ya compuesta sobre el cartón (null = cartón liso)
        public int Revision;                // cuántas veces se pintó (nombra los archivos del guardado)
        public Color32[] PaintLayer;        // en memoria recién pintada; si no, se lee de LayerPath
        public int PaintLayerSize;
        public string LayerPath;            // PNG de la capa en el guardado (null = no hay)

        /// <summary>¿Una sola lámina sobre una base redonda? (si no, dos en cruz).</summary>
        public bool Based => Outline != null && Outline.Length >= 3;

        /// <summary>El contorno de la lámina: lo que se ve y lo que se pinta.</summary>
        public List<Vector2> Silhouette() => Based ? new List<Vector2>(Outline) : SymmetricShape.Full(Half);

        public float BaseRadius => Based ? StandeeShape.BaseRadius(Outline) : 0f;

        /// <summary>La capa de pintura editable, o null si nunca se pintó.</summary>
        public Color32[] LoadLayer(out int size)
        {
            size = 0;
            if (PaintLayer != null) { size = PaintLayerSize; return PaintLayer; }
            if (string.IsNullOrEmpty(LayerPath) || !File.Exists(LayerPath)) return null;
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            try
            {
                if (!tex.LoadImage(File.ReadAllBytes(LayerPath))) return null;
                size = tex.width;
                return tex.GetPixels32();
            }
            finally { Scenery.Kill(tex); }
        }

        /// <summary>Guarda en la decoración lo que salió del taller de pintura. Sin nada pintado queda en cartón liso.</summary>
        public void SetPaint(Color32[] layer, int size, Texture2D face)
        {
            bool painted = false;
            if (layer != null)
                foreach (var c in layer) if (c.a > 0) { painted = true; break; }

            DestroyFace();
            Face = painted ? face : null;
            PaintLayer = painted ? (Color32[])layer.Clone() : null;
            PaintLayerSize = painted ? size : 0;
            LayerPath = null;
            Revision++;
            if (!painted && face != null) Scenery.Kill(face);
        }

        public void DestroyFace()
        {
            if (Face != null) Scenery.Kill(Face);
            Face = null;
        }
    }

    /// <summary>Las decoraciones terminadas (viven entre escenas).</summary>
    public static class DecorationStore
    {
        /// <summary>Medida mayor de la silueta (una criatura mide 3: un árbol le saca casi dos cabezas).</summary>
        public const float StandardSize = 5f;

        static readonly List<DecorationData> items = new List<DecorationData>();

        public static IReadOnlyList<DecorationData> All => items;
        public static int Count => items.Count;

        public static void Add(DecorationData d)
        {
            if (d != null && !items.Contains(d)) items.Add(d);
        }

        public static bool Contains(DecorationData d) => items.Contains(d);

        public static void Remove(DecorationData d)
        {
            if (items.Remove(d)) d.DestroyFace();
        }

        public static void Restore(IEnumerable<DecorationData> loaded)
        {
            Clear();
            items.AddRange(loaded);
        }

        public static void Clear()
        {
            foreach (var d in items) d.DestroyFace();
            items.Clear();
        }

        /// <summary>Una figura con base a partir del contorno recortado en el taller.</summary>
        public static DecorationData FromOutline(IList<Vector2> poly)
        {
            Rect b = PolygonUtils.Bounds(poly);
            float scale = StandardSize / Mathf.Max(b.width, b.height, 1e-4f);
            StandeeShape.Foot(poly, out float left, out float right);
            float center = (left + right) * 0.5f;                       // la base va bajo el pie, no bajo lo que sobresalga

            const float snap = 0.08f;                                   // el corte a pulso no deja el pie perfecto
            var flat = new List<Vector2>(poly.Count);
            var raw = new List<Vector2>(poly.Count);
            foreach (var p in poly)
            {
                var q = new Vector2((p.x - center) * scale, (p.y - b.yMin) * scale);
                raw.Add(q);
                flat.Add(new Vector2(q.x, Mathf.Max(q.y, snap) - snap));
            }
            if (!PolygonUtils.TryClean(flat, 0.002f, 0.1f, out var clean, out _)) clean = raw;
            return new DecorationData { Outline = clean.ToArray(), Yaw = 15f };
        }

        /// <summary>Una decoración nueva a partir de la media silueta del taller, llevada a su tamaño en la mesa.</summary>
        public static DecorationData FromHalf(IList<Vector2> half)
        {
            float minY = float.MaxValue, maxY = float.MinValue, maxX = 0f;
            foreach (var p in half)
            {
                minY = Mathf.Min(minY, p.y);
                maxY = Mathf.Max(maxY, p.y);
                maxX = Mathf.Max(maxX, p.x);
            }
            float scale = StandardSize / Mathf.Max(maxX * 2f, maxY - minY, 1e-4f);
            var d = new DecorationData { Half = new Vector2[half.Count], Yaw = 30f };      // de tres cuartos: se ve la cruz
            float minHalf = d.Thickness * 0.5f + 0.06f;                    // más ancha que la ranura
            for (int i = 0; i < half.Count; i++)
            {
                bool onAxis = i == 0 || i == half.Count - 1;
                d.Half[i] = new Vector2(onAxis ? 0f : Mathf.Max(half[i].x * scale, minHalf), (half[i].y - minY) * scale);
            }
            return d;
        }
    }

    /// <summary>
    /// La decoración en la que se trabaja: la que se está recortando en el taller (y todavía no llegó a la mesa) o la
    /// que se está pintando. La pintura queda aquí hasta que se confirma, así cancelar no toca la de la mesa.
    /// </summary>
    public static class DecorationDraft
    {
        public static bool Active;                                   // el taller está haciendo una decoración (no una criatura)
        public static bool Painting;                                 // la pantalla de pintura trabaja con Piece
        public static bool ChooseBase;                               // qué se elige en el taller: con base o en cruz

        public static DecorationData Piece { get; private set; }
        public static float Side { get; private set; }               // de qué lado de la hoja se cortó (para volver a mostrarla)
        public static Vector2[] CutHalf { get; private set; }        // la media silueta tal como quedó en la hoja
        public static Vector2[] CutOutline { get; private set; }     // con base: el contorno tal como quedó en la hoja

        public static Color32[] Layer { get; private set; }
        public static int Size { get; private set; }
        public static Texture2D Final { get; private set; }

        /// <summary>¿Todavía no está en la mesa?</summary>
        public static bool IsNew => Piece != null && !DecorationStore.Contains(Piece);

        /// <summary>El contorno entero de la pieza (lo que se pinta).</summary>
        public static List<Vector2> Silhouette => Piece.Silhouette();

        /// <summary>Una recién cortada en el taller.</summary>
        public static void SetCut(IList<Vector2> half, float side)
        {
            Clear();
            Active = true;
            Side = side;
            CutHalf = new List<Vector2>(half).ToArray();
            Piece = DecorationStore.FromHalf(half);
        }

        /// <summary>Una figura con base recién cortada.</summary>
        public static void SetCutOutline(IList<Vector2> poly)
        {
            Clear();
            Active = true;
            CutOutline = new List<Vector2>(poly).ToArray();
            Piece = DecorationStore.FromOutline(poly);
        }

        /// <summary>Repintar una que ya está en la mesa (su forma no cambia).</summary>
        public static void BeginRepaint(DecorationData d)
        {
            Clear();
            Piece = d;
            var layer = d.LoadLayer(out int size);
            if (layer != null) { Layer = (Color32[])layer.Clone(); Size = size; Final = d.Face; }
            Painting = true;
        }

        public static void SavePaint(Color32[] layer, int size, Texture2D final)
        {
            Layer = (Color32[])layer.Clone();
            Size = size;
            Final = final;
        }

        /// <summary>Pasa la pintura a la pieza (con su propia copia de la textura).</summary>
        public static void ApplyPaint()
        {
            if (Piece == null || Final == null || Final == Piece.Face) return;
            var face = Object.Instantiate(Final);
            face.name = "DecorationFace";
            Piece.SetPaint(Layer, Size, face);
        }

        /// <summary>La deja en la mesa (si es nueva) con su pintura, y cierra el borrador.</summary>
        public static void Finish()
        {
            ApplyPaint();
            DecorationStore.Add(Piece);
            Clear();
        }

        public static void Clear()
        {
            Active = false;
            Painting = false;
            Piece = null;
            Side = 1f;
            CutHalf = null;
            CutOutline = null;
            Layer = null;
            Size = 0;
            Final = null;
        }
    }

    /// <summary>Arma el objeto 3D de una decoración: las dos láminas ranuradas y cruzadas a 90°.</summary>
    public static class DecorationView
    {
        /// <summary>Se destruye junto con el objeto: libera las mallas que se crearon para él.</summary>
        class Owned : MonoBehaviour
        {
            public readonly List<Object> Assets = new List<Object>();
            void OnDestroy() { foreach (var a in Assets) if (a != null) Scenery.Kill(a); }
        }

        /// <summary>
        /// Devuelve el objeto con dos hijos. En cruz: "Part0" (ranura arriba) y "Part1" (ranura abajo, girada 90°).
        /// Con base: "Part0" es el disco y "Part1" la figura que baja a encastrarse en él.
        /// </summary>
        public static GameObject Build(DecorationData d, Transform parent, Material edge, Material face, int layer)
        {
            var root = new GameObject("Decoration");
            root.transform.SetParent(parent, false);
            root.layer = layer;
            var owned = root.AddComponent<Owned>();

            var plain = face;
            if (d.Face != null)                       // la misma pintura en las dos láminas y en sus dos caras
            {
                face = CardboardTextures.PaintedMaterial(d.Face);
                owned.Assets.Add(face);
            }
            var area = PolygonUtils.Bounds(d.Silhouette());                  // el mismo para las dos: la ranura no corre la pintura

            if (d.Based)
            {
                // El disco acostado, y la figura metida un poco en él (como en una ranura). Se pinta solo el frente.
                var disc = Part(root, owned, 0, StandeeShape.Circle(d.BaseRadius), d.Thickness, default,
                                new[] { plain, edge, plain }, layer);
                disc.localRotation = Quaternion.Euler(90f, 0f, 0f);
                disc.localPosition = new Vector3(0f, d.Thickness * 0.5f, 0f);
                var figure = Part(root, owned, 1, d.Silhouette(), d.Thickness, area, new[] { face, edge, plain }, layer);
                figure.localPosition = new Vector3(0f, d.Thickness * 0.5f, 0f);
                return root;
            }

            for (int i = 0; i < 2; i++)
            {
                var poly = SymmetricShape.Slotted(d.Half, i == 0, d.Thickness * 1.03f);
                var part = Part(root, owned, i, poly, d.Thickness, area, new[] { face, edge, face }, layer);
                part.localRotation = Quaternion.Euler(0f, i * 90f, 0f);
            }
            return root;
        }

        static Transform Part(GameObject root, Owned owned, int index, IList<Vector2> poly, float thickness, Rect area,
                              Material[] materials, int layer)
        {
            var go = new GameObject("Part" + index);
            go.layer = layer;
            go.transform.SetParent(root.transform, false);
            var mesh = CardboardMeshBuilder.Build(poly, thickness, uvArea: area);
            owned.Assets.Add(mesh);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterials = materials;
            go.AddComponent<MeshCollider>().sharedMesh = mesh;
            return go.transform;
        }
    }
}
