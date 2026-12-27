using System.Collections.Generic;
using UnityEngine;

namespace CardboardPets.Core
{
    /// <summary>Un accesorio terminado: forma (centrada, dimensión mayor = 1), grosor, pintura y miniatura.</summary>
    public class AccessoryData
    {
        public const float DefaultThickness = 0.25f / 3f;     // relativo a la dimensión mayor (= 1); igual que el cuerpo (0.25 sobre 3)

        public string Id = System.Guid.NewGuid().ToString("N");     // identifica el accesorio en el guardado
        public string Name;
        public Vector2[] Polygon;            // CCW, centrado en el centro de su caja, dimensión mayor = 1
        public float Thickness = DefaultThickness;
        public Texture2D Face;               // pintura del frente (null = cartón liso)
        public Texture2D Thumb;              // miniatura para la bandeja
        public Material FaceMaterial;        // material con la pintura (se crea al usarlo)
        public Material FlatMaterial;        // el mismo, sin luces (mientras se pinta; ver AccessoryView.Flat)
        public int Revision;                 // cuántas veces se repintó (nombra el archivo del guardado)
    }

    /// <summary>Un accesorio pegado sobre una criatura: qué pieza es y su posición/giro/escala en el espacio de la criatura.</summary>
    public class PlacedAccessory
    {
        public AccessoryData Data;
        public Vector3 Position;
        public Quaternion Rotation = Quaternion.identity;
        public Vector3 Scale = Vector3.one;

        public PlacedAccessory Clone() =>
            new PlacedAccessory { Data = Data, Position = Position, Rotation = Rotation, Scale = Scale };
    }

    /// <summary>
    /// Puente entre escenas: la bandeja de accesorios terminados y los ya pegados a la criatura que se está
    /// personalizando. Cambiar la forma de la criatura descarta los pegados (la bandeja se conserva).
    /// </summary>
    public static class AccessoryStore
    {
        static readonly List<AccessoryData> library = new List<AccessoryData>();
        static readonly List<PlacedAccessory> placed = new List<PlacedAccessory>();

        /// <summary>Nombre cuando el jugador no escribe ninguno (sin número: no hay contador).</summary>
        public const string DefaultName = "Accesorio";

        public static IReadOnlyList<AccessoryData> Library => library;
        public static List<PlacedAccessory> Placed => placed;


        /// <summary>Reemplaza la bandeja (al cargar una partida guardada) y rehace las miniaturas.</summary>
        public static void Restore(IEnumerable<AccessoryData> loaded)
        {
            library.Clear();
            placed.Clear();
            foreach (var d in loaded) { d.Thumb = AccessoryThumb.Build(d); library.Add(d); }
        }

        /// <summary>Normaliza el polígono (centro de su caja en el origen, mayor dimensión 1) y guarda el accesorio.</summary>
        public static AccessoryData Add(IList<Vector2> polygon, string name = null, Texture2D face = null, float thickness = AccessoryData.DefaultThickness)
        {
            Rect b = PolygonUtils.Bounds(polygon);
            float k = 1f / Mathf.Max(b.width, b.height, 1e-4f);
            var list = new List<Vector2>(polygon.Count);
            foreach (var pt in polygon) list.Add((pt - b.center) * k);
            PolygonUtils.EnsureCounterClockwise(list);          // la extrusión espera sentido antihorario

            var data = new AccessoryData
            {
                Name = string.IsNullOrWhiteSpace(name) ? DefaultName : name.Trim(),
                Polygon = list.ToArray(),
                Thickness = thickness,
                Face = face,
            };
            data.Thumb = AccessoryThumb.Build(data);
            library.Add(data);
            return data;
        }

        public static void ClearPlaced() => placed.Clear();

        /// <summary>
        /// Cambia la pintura (y el nombre) de un accesorio ya hecho. Como el dato es compartido, todas las criaturas
        /// que lo llevan se actualizan solas la próxima vez que se muestren.
        /// </summary>
        public static void Update(AccessoryData d, string name, Texture2D newFace, float thickness)
        {
            d.Name = string.IsNullOrWhiteSpace(name) ? DefaultName : name.Trim();
            if (d.Face != null && d.Face != newFace) Scenery.Kill(d.Face);
            if (d.FaceMaterial != null) { Scenery.Kill(d.FaceMaterial); d.FaceMaterial = null; }
            if (d.FlatMaterial != null) { Scenery.Kill(d.FlatMaterial); d.FlatMaterial = null; }
            d.Face = newFace;
            d.Thickness = thickness;
            d.Revision++;
            if (d.Thumb != null) Scenery.Kill(d.Thumb);
            d.Thumb = AccessoryThumb.Build(d);
        }

        public static bool InLibrary(AccessoryData d) => library.Contains(d);

        /// <summary>
        /// Quita un accesorio de la bandeja. Los que ya están pegados a una criatura (la de la mesa o la que se
        /// personaliza) siguen ahí: solo deja de poder pegarse en criaturas nuevas.
        /// </summary>
        public static bool RemoveFromLibrary(AccessoryData d)
        {
            if (d == null || !library.Remove(d)) return false;
            if (d.Thumb != null) { Scenery.Kill(d.Thumb); d.Thumb = null; }
            if (!IsInUse(d))
            {
                if (d.Face != null) { Scenery.Kill(d.Face); d.Face = null; }
                if (d.FaceMaterial != null) { Scenery.Kill(d.FaceMaterial); d.FaceMaterial = null; }
                if (d.FlatMaterial != null) { Scenery.Kill(d.FlatMaterial); d.FlatMaterial = null; }
            }
            return true;
        }

        /// <summary>¿Hay alguna criatura (en la mesa o en personalización) que lleve este accesorio?</summary>
        public static bool IsInUse(AccessoryData d)
        {
            foreach (var p in placed) if (p.Data == d) return true;
            foreach (var c in CreatureStore.All)
                foreach (var p in c.Accessories) if (p.Data == d) return true;
            return false;
        }
    }

    /// <summary>
    /// El accesorio que se está fabricando (recorte -> extrusión -> pintura). Mientras está activo, las
    /// escenas de extrusión y pintura trabajan con él en lugar de con la criatura.
    /// </summary>
    public static class AccessoryDraft
    {
        public static bool Active { get; private set; }
        public static List<Vector2> Polygon { get; private set; }
        public static bool HasShape => Polygon != null && Polygon.Count >= 3;
        public static float Thickness = AccessoryData.DefaultThickness;     // relativo a la dimensión mayor

        /// <summary>El accesorio de la bandeja que se está repintando (null = se fabrica uno nuevo).</summary>
        public static AccessoryData Editing { get; private set; }

        /// <summary>Empieza a repintar un accesorio que ya existe: misma forma y grosor, con su pintura actual.</summary>
        public static void BeginEdit(AccessoryData d)
        {
            Clear();
            Begin(d.Polygon);
            Thickness = d.Thickness;
            Editing = d;
        }

        public static Color32[] Layer { get; private set; }
        public static int Size { get; private set; }
        public static Texture2D Final { get; private set; }
        public static bool HasPaint => Final != null;

        public static void Begin(IList<Vector2> polygon)
        {
            // Si es otra forma distinta se descarta la pintura anterior.
            bool same = HasShape && Polygon.Count == polygon.Count;
            if (same) for (int i = 0; i < polygon.Count; i++) if ((Polygon[i] - polygon[i]).sqrMagnitude > 1e-8f) { same = false; break; }
            Polygon = new List<Vector2>(polygon);
            Active = true;
            if (!same) { Layer = null; Size = 0; Final = null; }
        }

        public static void SavePaint(Color32[] layer, int size, Texture2D final)
        {
            Layer = (Color32[])layer.Clone();
            Size = size;
            Final = final;
        }

        public static void Clear()
        {
            Active = false;
            Editing = null;
            Polygon = null;
            Layer = null;
            Size = 0;
            Final = null;
            Thickness = AccessoryData.DefaultThickness;
        }
    }

    /// <summary>La forma con la que se trabaja ahora: la criatura o, si hay uno en curso, el accesorio o la decoración.</summary>
    public static class ActiveWork
    {
        public static bool IsAccessory => AccessoryDraft.Active;
        public static bool IsDecoration => !IsAccessory && DecorationDraft.Painting && DecorationDraft.Piece != null;
        public static bool HasShape => IsDecoration || (IsAccessory ? AccessoryDraft.HasShape : ShapeStore.HasShape);
        public static List<Vector2> Shape => IsDecoration ? DecorationDraft.Silhouette : IsAccessory ? AccessoryDraft.Polygon : ShapeStore.Current;
        public static bool HasPaint => IsDecoration ? DecorationDraft.Final != null : IsAccessory ? AccessoryDraft.HasPaint : PaintStore.HasPaint;
        public static Color32[] PaintLayer => IsDecoration ? DecorationDraft.Layer : IsAccessory ? AccessoryDraft.Layer : PaintStore.Layer;
        public static int PaintSize => IsDecoration ? DecorationDraft.Size : IsAccessory ? AccessoryDraft.Size : PaintStore.Size;
        public static Texture2D PaintFinal => IsDecoration ? DecorationDraft.Final : IsAccessory ? AccessoryDraft.Final : PaintStore.Final;

        public static void SavePaint(Color32[] layer, int size, Texture2D final)
        {
            if (IsDecoration) DecorationDraft.SavePaint(layer, size, final);
            else if (IsAccessory) AccessoryDraft.SavePaint(layer, size, final);
            else PaintStore.Save(layer, size, final);
        }
    }

    /// <summary>Miniatura de un accesorio (silueta rellena con su pintura y borde oscuro) para la bandeja.</summary>
    public static class AccessoryThumb
    {
        public static Texture2D Build(AccessoryData d, int size = 64)
        {
            var poly = d.Polygon;
            Rect b = PolygonUtils.Bounds(poly);
            float uvScale = 1f / Mathf.Max(b.width, b.height, 1e-4f);
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true)
            {
                wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, name = "AccessoryThumb"
            };
            var px = new Color32[size * size];
            Color kraft = new Color(0.78f, 0.60f, 0.39f);
            float px1 = 1.12f / size;                        // tamaño de un píxel en unidades del accesorio
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    Vector2 p = new Vector2((x + 0.5f) / size - 0.5f, (y + 0.5f) / size - 0.5f) * 1.12f;
                    float outside = PolygonUtils.DistanceToPolygon(poly, p);
                    if (outside > px1 * 1.5f) { px[y * size + x] = new Color(0, 0, 0, 0); continue; }

                    float edge = EdgeDistance(poly, p);
                    Color c;
                    if (d.Face != null)
                        c = d.Face.GetPixelBilinear((p.x - b.xMin) * uvScale, (p.y - b.yMin) * uvScale);
                    else
                        c = kraft * (1f + (Mathf.PerlinNoise(x * 0.4f, y * 0.4f) - 0.5f) * 0.12f);
                    c.a = 1f;
                    float rim = Mathf.Clamp01(edge / (px1 * 2.2f));
                    c = Color.Lerp(new Color(0.20f, 0.12f, 0.07f), c, rim);
                    c.a = outside <= 0f ? 1f : Mathf.Clamp01(1f - outside / (px1 * 1.5f));
                    px[y * size + x] = c;
                }
            tex.SetPixels32(px);
            tex.Apply(true);
            return tex;
        }

        static float EdgeDistance(IList<Vector2> poly, Vector2 q)
        {
            float best = float.MaxValue;
            for (int i = 0, n = poly.Count, j = n - 1; i < n; j = i++)
                best = Mathf.Min(best, PolygonUtils.DistanceToSegment(q, poly[i], poly[j]));
            return best;
        }
    }

    /// <summary>Marca el objeto de un accesorio pegado y limpia su malla al destruirse.</summary>
    public class AccessoryInstance : MonoBehaviour
    {
        public PlacedAccessory Placed;
        Mesh mesh;

        public void Bind(PlacedAccessory p, Mesh m) { Placed = p; mesh = m; }

        /// <summary>Copia el transform actual al dato (lo que se guarda y viaja a la mesa).</summary>
        public void Sync()
        {
            if (Placed == null) return;
            Placed.Position = transform.localPosition;
            Placed.Rotation = transform.localRotation;
            Placed.Scale = transform.localScale;
        }

        void OnDestroy() { if (mesh != null) Scenery.Kill(mesh); }
    }

    /// <summary>Construye el objeto 3D (lámina de cartón extruida y pintada) de un accesorio.</summary>
    public static class AccessoryView
    {
        static Material plainFace, edge;

        static void EnsureMaterials()
        {
            if (plainFace == null) plainFace = CardboardTextures.LitMaterial(CardboardTextures.CreateFace(256, 21));
            if (edge == null) edge = CardboardTextures.LitMaterial(CardboardTextures.CreateEdge());
        }

        /// <summary>true en la escena de pintura: los accesorios se ven sin luces, igual que la pintura de la pieza (colores tal cual).</summary>
        public static bool Flat;

        public static Material FaceFor(AccessoryData d)
        {
            EnsureMaterials();
            if (d.Face == null) return plainFace;
            if (Flat)
            {
                if (d.FlatMaterial == null) d.FlatMaterial = CardboardTextures.FlatPaintedMaterial(d.Face);
                return d.FlatMaterial;
            }
            if (d.FaceMaterial == null) d.FaceMaterial = CardboardTextures.PaintedMaterial(d.Face);
            return d.FaceMaterial;
        }

        public static GameObject Create(PlacedAccessory p, Transform parent, bool withCollider)
        {
            EnsureMaterials();
            var go = new GameObject(p.Data.Name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = p.Position;
            go.transform.localRotation = p.Rotation;
            go.transform.localScale = p.Scale;

            var mesh = CardboardMeshBuilder.Build(new List<Vector2>(p.Data.Polygon), p.Data.Thickness);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterials = new[] { FaceFor(p.Data), edge, plainFace };
            if (withCollider) go.AddComponent<MeshCollider>().sharedMesh = mesh;
            go.AddComponent<AccessoryInstance>().Bind(p, mesh);
            return go;
        }
    }
}
