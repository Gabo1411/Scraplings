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
        public List<Vector2[]> Holes;        // huecos recortados dentro, en las mismas coordenadas (null = ninguno)
        public List<Vector2[]> Parts;        // las otras piezas sueltas además de Polygon (null = es una sola)

        /// <summary>El contorno de cada pieza.</summary>
        public IEnumerable<Vector2[]> Outlines()
        {
            yield return Polygon;
            if (Parts != null) foreach (var part in Parts) yield return part;
        }
        public float Thickness = DefaultThickness;
        public float PlaceScale = 1f;        // tamaño con que se pega (un ojo entra más chico que un sombrero)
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
        public AccessoryPack Pack;           // con qué pack se pegó (solo mientras dura la sesión)

        public PlacedAccessory Clone() =>
            new PlacedAccessory { Data = Data, Position = Position, Rotation = Rotation, Scale = Scale, Pack = Pack };
    }

    /// <summary>Una pieza dentro de un pack: dónde va respecto del centro del conjunto.</summary>
    public class PackItem
    {
        public AccessoryData Data;
        public Vector2 Offset;               // desde el centro del pack, sobre la cara
        public float Lift;                   // separación desde la mitad del cartón (hacia delante o hacia atrás)
        public bool Back;                    // pegada por detrás
        public Quaternion Rotation = Quaternion.identity;
        public Vector3 Scale = Vector3.one;
    }

    /// <summary>Varios accesorios que se pegan juntos, con la posición que tenían unos respecto de otros.</summary>
    public class AccessoryPack
    {
        public const string DefaultName = "Pack";

        public string Id = System.Guid.NewGuid().ToString("N");
        public string Name = DefaultName;
        public Vector2 Anchor;               // dónde estaba el conjunto: x / tamaño de la criatura, y / su alto
        public List<PackItem> Items = new List<PackItem>();
        public Texture2D Thumb;
        public int ThumbKey;                 // para rehacer la miniatura si se repinta una pieza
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
        public static List<AccessoryPack> Packs { get; } = new List<AccessoryPack>();
        public static List<PlacedAccessory> Placed => placed;


        /// <summary>Ya se pusieron en la bandeja los accesorios de ejemplo (si se borran, no vuelven).</summary>
        public static bool ExamplesGiven;

        /// <summary>La primera vez, la bandeja trae una corona, dos pares de lentes y un bigote. Son accesorios comunes: se pueden repintar y borrar.</summary>
        public static void GiveExamples()
        {
            if (ExamplesGiven) return;
            ExamplesGiven = true;
            AccessoryExamples.AddCrown();
            AccessoryExamples.AddSunglasses();
            AccessoryExamples.AddRoundGlasses();
            AccessoryExamples.AddMustache();
        }

        /// <summary>Reemplaza la bandeja (al cargar una partida guardada) y rehace las miniaturas.</summary>
        public static void Restore(IEnumerable<AccessoryData> loaded)
        {
            library.Clear();
            placed.Clear();
            Packs.Clear();
            ExamplesGiven = false;                          // quien carga una partida lo vuelve a poner si corresponde
            foreach (var d in loaded) { d.Thumb = AccessoryThumb.Build(d); library.Add(d); }
        }

        /// <summary>Normaliza las piezas (centro de su caja en el origen, mayor dimensión 1) y guarda el accesorio.</summary>
        public static AccessoryData Add(IList<Vector2> polygon, string name = null, Texture2D face = null, float thickness = AccessoryData.DefaultThickness,
                                        IList<Vector2[]> holes = null, IList<Vector2[]> parts = null)
        {
            Rect b = PolygonUtils.Bounds(polygon, parts);
            float k = 1f / Mathf.Max(b.width, b.height, 1e-4f);
            var list = new List<Vector2>(polygon.Count);
            foreach (var pt in polygon) list.Add((pt - b.center) * k);
            PolygonUtils.EnsureCounterClockwise(list);          // la extrusión espera sentido antihorario

            var others = PolygonUtils.MapHoles(parts, pt => (pt - b.center) * k);
            if (others != null)
                for (int i = 0; i < others.Count; i++)
                {
                    var part = new List<Vector2>(others[i]);
                    PolygonUtils.EnsureCounterClockwise(part);
                    others[i] = part.ToArray();
                }

            var data = new AccessoryData
            {
                Name = string.IsNullOrWhiteSpace(name) ? DefaultName : name.Trim(),
                Polygon = list.ToArray(),
                Holes = PolygonUtils.MapHoles(holes, pt => (pt - b.center) * k),
                Parts = others,
                Thickness = thickness,
                Face = face,
            };
            data.Thumb = AccessoryThumb.Build(data);
            library.Add(data);
            return data;
        }

        public static void ClearPlaced() => placed.Clear();

        public static bool InLibrary(AccessoryData d) => library.Contains(d);

        /// <summary>Devuelve a la bandeja un accesorio que alguna criatura lleva puesto pero que ya no estaba en ella.</summary>
        public static bool AddToLibrary(AccessoryData d)
        {
            if (d == null || library.Contains(d)) return false;
            if (library.Exists(a => a.Name == d.Name)) d.Name = CopyName(d.Name);      // para distinguirlos en la bandeja
            if (d.Thumb != null) Scenery.Kill(d.Thumb);
            d.Thumb = AccessoryThumb.Build(d);
            library.Add(d);
            return true;
        }

        /// <summary>
        /// Guarda los cambios hechos a un accesorio sin que afecten a nadie más: si se editó una pieza pegada, solo
        /// cambia esa (target); si se editó desde la bandeja, solo cambia la bandeja. Las criaturas, los packs y las
        /// copias que llevaban el anterior lo conservan. La forma llega en las coordenadas del original.
        /// </summary>
        public static AccessoryData ApplyEdit(AccessoryData original, PlacedAccessory target, string name, Texture2D face, float thickness,
                                              IList<Vector2> polygon, IList<Vector2[]> parts, IList<Vector2[]> holes)
        {
            var data = Version(original, name, face, thickness, polygon, parts, holes, out Vector2 center);

            if (target != null)
            {
                // Lo que queda de la pieza no se mueve de donde estaba.
                target.Position += target.Rotation * Vector3.Scale(target.Scale, new Vector3(center.x, center.y, 0f));
                target.Data = data;
            }
            else
            {
                data.Thumb = AccessoryThumb.Build(data);
                int at = library.IndexOf(original);
                if (at < 0) library.Add(data);
                else
                {
                    library[at] = data;
                    if (original.Thumb != null) { Scenery.Kill(original.Thumb); original.Thumb = null; }
                }
            }
            if (!InLibrary(original) && !IsInUse(original)) Release(original);
            return data;
        }

        /// <summary>El accesorio con sus cambios, centrado pero a la misma escala que el original.</summary>
        static AccessoryData Version(AccessoryData original, string name, Texture2D face, float thickness,
                                     IList<Vector2> polygon, IList<Vector2[]> parts, IList<Vector2[]> holes, out Vector2 center)
        {
            Vector2 c = PolygonUtils.Bounds(polygon, parts).center;            // el recorte puede haber corrido el centro
            center = c;
            var outline = new Vector2[polygon.Count];
            for (int i = 0; i < outline.Length; i++) outline[i] = polygon[i] - c;
            return new AccessoryData
            {
                Name = string.IsNullOrWhiteSpace(name) ? DefaultName : name.Trim(),
                Polygon = outline,
                Parts = PolygonUtils.MapHoles(parts, p => p - c),
                Holes = PolygonUtils.MapHoles(holes, p => p - c),
                Thickness = thickness,
                PlaceScale = original.PlaceScale,
                Face = face,
            };
        }

        /// <summary>Deja en la bandeja una copia de cómo está quedando un accesorio, sin tocar nada más.</summary>
        public static AccessoryData SaveCopy(AccessoryData original, string name, Texture2D face, float thickness,
                                             IList<Vector2> polygon, IList<Vector2[]> parts, IList<Vector2[]> holes)
        {
            var copy = Version(original, name, face, thickness, polygon, parts, holes, out _);
            if (library.Exists(a => a.Name == copy.Name)) copy.Name = CopyName(copy.Name);
            copy.Thumb = AccessoryThumb.Build(copy);
            library.Add(copy);
            return copy;
        }

        /// <summary>Una copia independiente en la bandeja, al lado del original, para hacerle una variante.</summary>
        public static AccessoryData Duplicate(AccessoryData d)
        {
            if (d == null) return null;
            var copy = new AccessoryData
            {
                Name = CopyName(d.Name),
                Polygon = (Vector2[])d.Polygon.Clone(),
                Parts = PolygonUtils.MapHoles(d.Parts, p => p),
                Holes = PolygonUtils.MapHoles(d.Holes, p => p),
                Thickness = d.Thickness,
                PlaceScale = d.PlaceScale,
            };
            if (d.Face != null)
            {
                copy.Face = Object.Instantiate(d.Face);
                copy.Face.name = "AccessoryFace";
            }
            copy.Thumb = AccessoryThumb.Build(copy);
            int at = library.IndexOf(d);
            library.Insert(at < 0 ? library.Count : at + 1, copy);
            return copy;
        }

        /// <summary>"Corona 2", "Corona 3"... el primero que no esté en la bandeja (hasta 20 letras, como al escribirlo).</summary>
        static string CopyName(string name)
        {
            string stem = name.TrimEnd();
            int cut = stem.Length;
            while (cut > 0 && char.IsDigit(stem[cut - 1])) cut--;
            if (cut > 1 && cut < stem.Length && stem[cut - 1] == ' ') stem = stem.Substring(0, cut - 1);
            for (int n = 2; ; n++)
            {
                string suffix = " " + n;
                string candidate = stem.Substring(0, Mathf.Min(stem.Length, 20 - suffix.Length)) + suffix;
                if (!library.Exists(a => a.Name == candidate)) return candidate;
            }
        }

        /// <summary>Libera la pintura de un accesorio que ya no usa nadie.</summary>
        static void Release(AccessoryData d)
        {
            if (d.Face != null) { Scenery.Kill(d.Face); d.Face = null; }
            if (d.FaceMaterial != null) { Scenery.Kill(d.FaceMaterial); d.FaceMaterial = null; }
            if (d.FlatMaterial != null) { Scenery.Kill(d.FlatMaterial); d.FlatMaterial = null; }
        }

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

        /// <summary>Quita un pack de la bandeja. Las piezas ya pegadas siguen donde estaban.</summary>
        public static void RemovePack(AccessoryPack pack)
        {
            if (pack == null || !Packs.Remove(pack)) return;
            if (pack.Thumb != null) { Scenery.Kill(pack.Thumb); pack.Thumb = null; }
            // Las piezas que solo seguían vivas por el pack liberan su pintura.
            foreach (var item in pack.Items)
            {
                var d = item.Data;
                if (InLibrary(d) || IsInUse(d)) continue;
                if (d.Face != null) { Scenery.Kill(d.Face); d.Face = null; }
                if (d.FaceMaterial != null) { Scenery.Kill(d.FaceMaterial); d.FaceMaterial = null; }
                if (d.FlatMaterial != null) { Scenery.Kill(d.FlatMaterial); d.FlatMaterial = null; }
            }
        }

        /// <summary>¿Hay alguna criatura (en la mesa o en personalización) que lleve este accesorio?</summary>
        public static bool IsInUse(AccessoryData d)
        {
            foreach (var p in placed) if (p.Data == d) return true;
            foreach (var pack in Packs)
                foreach (var item in pack.Items) if (item.Data == d) return true;
            foreach (var c in CreatureStore.All)
                foreach (var p in c.Accessories) if (p.Data == d) return true;
            return false;
        }
    }

    /// <summary>Los accesorios predeterminados: siluetas y pintura hechas por código.</summary>
    static class AccessoryExamples
    {
        const int Size = 256;
        static readonly Color Dark = new Color(0.10f, 0.08f, 0.07f);

        static Vector2 V(float x, float y) => new Vector2(x, y);

        /// <summary>Suma a la silueta una curva de Bézier (sin repetir su punto de partida).</summary>
        static void Curve(List<Vector2> to, Vector2 b, Vector2 c, Vector2 d, int steps = 10)
        {
            Vector2 a = to[to.Count - 1];
            for (int i = 1; i <= steps; i++)
            {
                float t = i / (float)steps, u = 1f - t;
                to.Add(a * (u * u * u) + b * (3f * u * u * t) + c * (3f * u * t * t) + d * (t * t * t));
            }
        }

        static void Arc(List<Vector2> to, Vector2 center, float radius, float fromDeg, float toDeg, int steps)
        {
            for (int i = 0; i <= steps; i++)
            {
                float a = Mathf.Lerp(fromDeg, toDeg, i / (float)steps) * Mathf.Deg2Rad;
                to.Add(center + V(Mathf.Cos(a), Mathf.Sin(a)) * radius);
            }
        }

        /// <summary>Completa una figura simétrica: a la mitad derecha (de abajo hacia arriba) le agrega su reflejo.</summary>
        static List<Vector2> Mirrored(List<Vector2> right)
        {
            var full = new List<Vector2>(right);
            for (int i = right.Count - 1; i >= 0; i--)
                if (right[i].x > 1e-4f) full.Add(V(-right[i].x, right[i].y));
            return full;
        }

        public static void AddCrown()
        {
            // Mitad derecha: base curva, punta de afuera, puntita de atrás y punta del medio, cada una con su bolita.
            var right = new List<Vector2> { V(0f, -0.30f) };
            Curve(right, V(0.15f, -0.30f), V(0.27f, -0.28f), V(0.36f, -0.25f));
            Arc(right, V(0.44f, 0.17f), 0.062f, -105f, 215f, 16);
            Curve(right, V(0.36f, 0.08f), V(0.31f, -0.01f), V(0.27f, -0.04f), 6);
            Arc(right, V(0.21f, 0.135f), 0.048f, -55f, 235f, 12);
            Curve(right, V(0.17f, 0.03f), V(0.13f, -0.03f), V(0.11f, -0.04f), 6);
            Arc(right, V(0f, 0.27f), 0.072f, -60f, 90f, 9);
            right[right.Count - 1] = V(0f, 0.342f);
            var outline = Mirrored(right);

            var yellow = new Color(1f, 0.87f, 0.05f);
            var gold = new Color(0.95f, 0.72f, 0.04f);
            Add(outline, "Corona", 1f, p =>
            {
                PolygonUtils.ClosestPointOnClosed(outline, p, out float edge);
                if (edge < 0.013f) return Dark;
                float x = Mathf.Abs(p.x);
                bool back = x > 0.12f && x < 0.30f && p.y > -0.02f;               // las puntas de atrás
                Color c = back || p.y < -0.22f ? gold : yellow;
                if (back && Mathf.Repeat((p.x + p.y) * 24f, 1f) < 0.22f) c = c * 0.82f;
                c.a = 1f;
                return c;
            });
        }

        public static void AddSunglasses()
        {
            var right = new List<Vector2> { V(0f, 0.045f) };
            Curve(right, V(0.035f, 0.045f), V(0.055f, 0.01f), V(0.07f, -0.04f), 6);       // el puente
            Curve(right, V(0.10f, -0.15f), V(0.15f, -0.19f), V(0.26f, -0.18f));
            Curve(right, V(0.39f, -0.17f), V(0.43f, -0.09f), V(0.455f, 0.07f));
            right.Add(V(0.50f, 0.09f));
            right.Add(V(0.50f, 0.16f));
            Curve(right, V(0.40f, 0.20f), V(0.22f, 0.19f), V(0.10f, 0.15f));
            Curve(right, V(0.06f, 0.135f), V(0.03f, 0.13f), V(0f, 0.13f), 4);

            Add(Mirrored(right), "Lentes de sol", 1f, p =>
            {
                // Dos brillos por cristal: una curva a la izquierda y un puntito arriba.
                float lens = p.x < 0f ? p.x + 0.27f : p.x - 0.27f;
                Vector2 q = V(lens, p.y);
                bool shine = PolygonUtils.DistanceToSegment(q, V(-0.11f, -0.07f), V(-0.125f, 0.04f)) < 0.016f
                             || PolygonUtils.DistanceToSegment(q, V(-0.125f, 0.04f), V(-0.09f, 0.085f)) < 0.016f
                             || PolygonUtils.DistanceToSegment(q, V(-0.035f, 0.095f), V(0.005f, 0.095f)) < 0.015f;
                return shine ? Color.white : Dark;
            });
        }

        public static void AddRoundGlasses()
        {
            const float Cx = 0.27f, Outer = 0.195f, Inner = 0.148f;
            var right = new List<Vector2> { V(0f, 0.075f) };
            Curve(right, V(0.035f, 0.075f), V(0.06f, 0.055f), V(0.076f, 0.02f), 6);      // puente, por abajo
            Arc(right, V(Cx, 0f), Outer, 186f, 355f, 22);
            right.Add(V(0.50f, -0.015f));                                                // la patilla
            right.Add(V(0.50f, 0.035f));
            Arc(right, V(Cx, 0f), Outer, 11f, 150f, 16);
            Curve(right, V(0.07f, 0.13f), V(0.035f, 0.14f), V(0f, 0.14f), 6);

            var lenses = new List<Vector2[]>();
            foreach (float side in new[] { -1f, 1f })
            {
                var lens = new Vector2[36];
                for (int i = 0; i < lens.Length; i++)
                {
                    float a = i / (float)lens.Length * Mathf.PI * 2f;
                    lens[i] = V(side * Cx + Mathf.Cos(a) * Inner, Mathf.Sin(a) * Inner);
                }
                lenses.Add(lens);
            }

            Add(Mirrored(right), "Lentes redondos", 1f, p => Dark, lenses);
        }

        public static void AddMustache()
        {
            var right = new List<Vector2> { V(0f, -0.075f) };
            Curve(right, V(0.08f, -0.19f), V(0.25f, -0.21f), V(0.36f, -0.13f), 14);
            Curve(right, V(0.45f, -0.06f), V(0.52f, 0.06f), V(0.47f, 0.15f), 14);        // la punta enrulada
            Curve(right, V(0.47f, 0.07f), V(0.42f, 0.03f), V(0.36f, 0.05f), 8);
            Curve(right, V(0.27f, 0.08f), V(0.23f, 0.16f), V(0.12f, 0.155f), 12);
            Curve(right, V(0.06f, 0.15f), V(0.015f, 0.11f), V(0f, 0.075f), 8);

            var hair = new Color(0.15f, 0.14f, 0.14f);
            Add(Mirrored(right), "Bigote", 0.8f, p => hair);
        }

        static void Add(List<Vector2> outline, string name, float placeScale, System.Func<Vector2, Color> paint, List<Vector2[]> holes = null)
        {
            Rect b = PolygonUtils.Bounds(outline);
            float span = Mathf.Max(b.width, b.height);
            var face = new Texture2D(Size, Size, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, name = "AccessoryFace" };
            var px = new Color32[Size * Size];
            for (int y = 0; y < Size; y++)
                for (int x = 0; x < Size; x++)
                    px[y * Size + x] = paint(b.min + new Vector2((x + 0.5f) / Size, (y + 0.5f) / Size) * span);
            face.SetPixels32(px);
            face.Apply(true);
            if (PolygonUtils.SignedArea(outline) < 0f) outline.Reverse();                // antihorario, como los recortados
            // La forma va centrada y con su lado mayor de 1, como los que salen del taller.
            var shape = new List<Vector2>(outline.Count);
            foreach (var p in outline) shape.Add((p - b.center) / span);
            // Al pegarse más chico, el grosor se compensa: queda tan grueso como los demás y se apila igual.
            AccessoryStore.Add(shape, name, face, AccessoryData.DefaultThickness / placeScale,
                               PolygonUtils.MapHoles(holes, p => (p - b.center) / span)).PlaceScale = placeScale;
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
        public static List<Vector2[]> Holes { get; private set; }
        public static List<Vector2[]> Parts { get; private set; }
        public static float Thickness = AccessoryData.DefaultThickness;     // relativo a la dimensión mayor

        /// <summary>El accesorio de la bandeja que se está repintando (null = se fabrica uno nuevo).</summary>
        public static AccessoryData Editing { get; private set; }
        public static PlacedAccessory Target { get; private set; }   // la pieza pegada que se edita (null = la de la bandeja)
        public static bool Cutting { get; private set; }    // editando, ahora en el taller para recortarlo
        public static string Name;                          // el nombre escrito (se conserva al ir a recortar y volver)
        public static Rect PaintArea { get; private set; }  // qué parte de la forma abarca la pintura guardada

        /// <summary>Empieza a editar un accesorio que ya existe: misma forma y grosor, con su pintura actual.</summary>
        public static void BeginEdit(AccessoryData d, PlacedAccessory target = null)
        {
            Clear();
            Begin(d.Polygon, d.Holes, d.Parts);
            Thickness = d.Thickness;
            Editing = d;
            Target = target;
            Name = d.Name == AccessoryStore.DefaultName ? "" : d.Name;
            PaintArea = PolygonUtils.Bounds(d.Polygon, d.Parts);
        }

        public static void BeginCutting() => Cutting = Editing != null;
        public static void EndCutting() => Cutting = false;

        /// <summary>La forma después de recortar (en las mismas coordenadas). La pintura sigue donde estaba.</summary>
        public static void SetShape(IList<Vector2> polygon, IList<Vector2[]> holes, IList<Vector2[]> parts)
        {
            Polygon = new List<Vector2>(polygon);
            Parts = parts == null || parts.Count == 0 ? null : new List<Vector2[]>(parts);
            Holes = holes == null || holes.Count == 0 ? null : new List<Vector2[]>(holes);
        }

        public static Color32[] Layer { get; private set; }
        public static int Size { get; private set; }
        public static Texture2D Final { get; private set; }
        public static bool HasPaint => Final != null;

        public static void Begin(IList<Vector2> polygon, IList<Vector2[]> holes = null, IList<Vector2[]> parts = null)
        {
            // Mientras sea el mismo accesorio en curso se conserva la pintura, aunque se le siga recortando.
            if (!Active) { Layer = null; Size = 0; Final = null; }
            SetShape(polygon, holes, parts);
            Active = true;
        }

        public static void SavePaint(Color32[] layer, int size, Texture2D final)
        {
            Layer = (Color32[])layer.Clone();
            Size = size;
            Final = final;
            if (HasShape) PaintArea = PolygonUtils.Bounds(Polygon, Parts);
        }

        public static void Clear()
        {
            Active = false;
            Editing = null;
            Target = null;
            Cutting = false;
            Name = null;
            PaintArea = default;
            Polygon = null;
            Holes = null;
            Parts = null;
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
        public static List<Vector2[]> Holes => IsAccessory ? AccessoryDraft.Holes : null;
        public static List<Vector2[]> Parts => IsAccessory ? AccessoryDraft.Parts : null;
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
            Rect b = PolygonUtils.Bounds(poly, d.Parts);
            float span = Mathf.Max(b.width, b.height, 1e-4f);
            float uvScale = 1f / span;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true)
            {
                wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, name = "AccessoryThumb"
            };
            var px = new Color32[size * size];
            Color kraft = new Color(0.78f, 0.60f, 0.39f);
            float px1 = 1.12f * span / size;                 // tamaño de un píxel en unidades del accesorio
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    Vector2 p = b.center + new Vector2((x + 0.5f) / size - 0.5f, (y + 0.5f) / size - 0.5f) * (1.12f * span);
                    float edge = EdgeDistance(poly, p);
                    if (d.Parts != null)
                        foreach (var part in d.Parts) edge = Mathf.Min(edge, EdgeDistance(part, p));
                    if (d.Holes != null)
                        foreach (var hole in d.Holes) edge = Mathf.Min(edge, EdgeDistance(hole, p));
                    float outside = PolygonUtils.InMaterial(poly, d.Parts, d.Holes, p) ? 0f : edge;    // dentro de un hueco también es "fuera"
                    if (outside > px1 * 1.5f) { px[y * size + x] = new Color(0, 0, 0, 0); continue; }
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

        /// <summary>Miniatura de un pack: sus piezas juntas, como se pegan.</summary>
        public static Texture2D BuildPack(AccessoryPack pack, int size = 64)
        {
            var items = new List<PackItem>(pack.Items);
            items.Sort((a, b) => (b.Back ? b.Lift : -b.Lift).CompareTo(a.Back ? a.Lift : -a.Lift));    // primero lo de atrás

            Vector2 min = new Vector2(float.MaxValue, float.MaxValue), max = -min;
            foreach (var it in items)
                foreach (var outline in it.Data.Outlines())
                    foreach (var v in outline)
                    {
                        Vector3 w = it.Rotation * Vector3.Scale(v, it.Scale);
                        var q = it.Offset + new Vector2(w.x, w.y);
                        min = Vector2.Min(min, q); max = Vector2.Max(max, q);
                    }
            float span = Mathf.Max(max.x - min.x, max.y - min.y, 1e-3f) * 1.1f;
            Vector2 center = (min + max) * 0.5f;
            float pixel = span / size;

            var px = new Color32[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    Vector2 q = center + new Vector2((x + 0.5f) / size - 0.5f, (y + 0.5f) / size - 0.5f) * span;
                    var col = new Color(0f, 0f, 0f, 0f);
                    foreach (var it in items)
                    {
                        Vector3 l = Quaternion.Inverse(it.Rotation) * new Vector3(q.x - it.Offset.x, q.y - it.Offset.y, 0f);
                        var local = new Vector2(l.x / Mathf.Max(Mathf.Abs(it.Scale.x), 1e-4f), l.y / Mathf.Max(Mathf.Abs(it.Scale.y), 1e-4f));
                        if (!PolygonUtils.InMaterial(it.Data.Polygon, it.Data.Parts, it.Data.Holes, local)) continue;
                        Vector2[] poly = null;
                        float near = float.MaxValue;
                        foreach (var outline in it.Data.Outlines())
                        {
                            float dist = EdgeDistance(outline, local);
                            if (dist < near) { near = dist; poly = outline; }
                        }
                        Rect b = PolygonUtils.Bounds(it.Data.Polygon, it.Data.Parts);
                        float uv = 1f / Mathf.Max(b.width, b.height, 1e-4f);
                        Color c = it.Data.Face != null ? it.Data.Face.GetPixelBilinear((local.x - b.xMin) * uv, (local.y - b.yMin) * uv)
                                                       : new Color(0.78f, 0.60f, 0.39f);
                        float rim = Mathf.Clamp01(EdgeDistance(poly, local) * Mathf.Abs(it.Scale.x) / (pixel * 1.6f));
                        col = Color.Lerp(new Color(0.20f, 0.12f, 0.07f), c, rim);
                        col.a = 1f;
                    }
                    px[y * size + x] = col;
                }
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true)
            {
                wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, name = "PackThumb"
            };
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
        Mesh mesh, hitMesh;

        public void Bind(PlacedAccessory p, Mesh m, Mesh hit = null) { Placed = p; mesh = m; hitMesh = hit; }

        /// <summary>Copia el transform actual al dato (lo que se guarda y viaja a la mesa).</summary>
        public void Sync()
        {
            if (Placed == null) return;
            Placed.Position = transform.localPosition;
            Placed.Rotation = transform.localRotation;
            Placed.Scale = transform.localScale;
        }

        void OnDestroy()
        {
            if (mesh != null) Scenery.Kill(mesh);
            if (hitMesh != null) Scenery.Kill(hitMesh);
        }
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

            var outline = new List<Vector2>(p.Data.Polygon);
            var mesh = CardboardMeshBuilder.Build(outline, p.Data.Thickness, holes: p.Data.Holes, parts: p.Data.Parts);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterials = new[] { FaceFor(p.Data), edge, plainFace };
            Mesh hit = null;
            if (withCollider)
            {
                if (p.Data.Holes != null) hit = CardboardMeshBuilder.Build(outline, p.Data.Thickness, parts: p.Data.Parts);
                go.AddComponent<MeshCollider>().sharedMesh = hit != null ? hit : mesh;
            }
            go.AddComponent<AccessoryInstance>().Bind(p, mesh, hit);
            return go;
        }
    }
}
