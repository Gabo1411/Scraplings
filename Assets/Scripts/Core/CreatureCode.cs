using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using UnityEngine;

namespace CardboardPets.Core
{
    /// <summary>
    /// El archivo .scrapling: todo lo que define a una criatura (forma, grosor, pintura, capa de pintura para poder editarla,
    /// accesorios y su colocación, nombre) comprimido con GZip. No hace falta ningún servidor: se manda el archivo y quien lo
    /// recibe lo importa en su mesa.
    /// </summary>
    public static class CreatureCode
    {
        const byte FormatVersion = 6;                       // 6 = además, las piezas sueltas; 5 = además, los huecos de los accesorios; 2+ = trae una miniatura justo después de la versión (la de 2 se dibujaba mal: se ignora y se rehace); 4+ = termina con la personalidad

        // Límites al leer un archivo ajeno: que uno corrupto o malicioso no pueda agotar la memoria.
        const int MaxPoints = 4000, MaxTexSide = 2048, MaxAccessories = 64, MaxPlaced = 200, MaxBytes = 32 * 1024 * 1024;

        // ------------------------------------------------------------------ Escribir

        /// <summary>Los datos comprimidos de la criatura: el contenido de un archivo .scrapling.</summary>
        public static byte[] EncodeBytes(CreatureData c)
        {
            if (c == null) throw new ArgumentNullException(nameof(c));
            using (var ms = new MemoryStream())
            {
                using (var gz = new GZipStream(ms, System.IO.Compression.CompressionLevel.Optimal, true))
                using (var w = new BinaryWriter(gz, Encoding.UTF8))
                {
                    // Sin huecos se sigue escribiendo como la versión 4, que también abren las copias anteriores del juego.
                    bool anyHoles = false, anyParts = false;
                    foreach (var p in c.Accessories)
                    {
                        if (p.Data?.Holes != null && p.Data.Holes.Count > 0) anyHoles = true;
                        if (p.Data?.Parts != null && p.Data.Parts.Count > 0) anyParts = true;
                    }
                    w.Write(anyParts ? FormatVersion : anyHoles ? (byte)5 : (byte)4);
                    byte[] thumb = null;
                    try { thumb = BuildThumbnail(c); } catch (Exception e) { Debug.LogWarning("[CardboardPets] No se pudo hacer la miniatura: " + e.Message); }
                    WriteBytes(w, thumb ?? new byte[0]);
                    w.Write(c.Name ?? "");
                    w.Write(c.Thickness);
                    WritePolygon(w, c.Polygon);
                    WriteTexture(w, c.Face);

                    var layer = c.LoadLayer(out int layerSize);
                    if (layer != null && layerSize > 0 && layer.Length == layerSize * layerSize)
                    {
                        w.Write(true);
                        w.Write(layerSize);
                        var tex = new Texture2D(layerSize, layerSize, TextureFormat.RGBA32, false);
                        tex.SetPixels32(layer);
                        WriteBytes(w, tex.EncodeToPNG());
                        Scenery.Kill(tex);
                    }
                    else w.Write(false);

                    // Los accesorios distintos una sola vez (una criatura puede llevar el mismo varias veces).
                    var unique = new List<AccessoryData>();
                    foreach (var p in c.Accessories)
                        if (p.Data != null && !unique.Contains(p.Data)) unique.Add(p.Data);
                    w.Write(unique.Count);
                    foreach (var a in unique)
                    {
                        w.Write(a.Id ?? "");
                        w.Write(a.Name ?? "");
                        w.Write(a.Thickness);
                        WritePolygon(w, a.Polygon);
                        WriteTexture(w, a.Face);
                    }
                    var placed = new List<PlacedAccessory>();
                    foreach (var p in c.Accessories) if (p.Data != null) placed.Add(p);
                    w.Write(placed.Count);
                    foreach (var p in placed)
                    {
                        w.Write(unique.IndexOf(p.Data));
                        WriteVec(w, p.Position);
                        w.Write(p.Rotation.x); w.Write(p.Rotation.y); w.Write(p.Rotation.z); w.Write(p.Rotation.w);
                        WriteVec(w, p.Scale);
                    }
                    w.Write((byte)c.Personality);
                    if (anyHoles || anyParts)
                        foreach (var a in unique)
                        {
                            w.Write(a.Holes != null ? a.Holes.Count : 0);
                            if (a.Holes != null) foreach (var h in a.Holes) WritePolygon(w, h);
                        }
                    if (anyParts)
                        foreach (var a in unique)
                        {
                            w.Write(a.Parts != null ? a.Parts.Count : 0);
                            if (a.Parts != null) foreach (var o in a.Parts) WritePolygon(w, o);
                        }
                }
                return ms.ToArray();
            }
        }

        // ------------------------------------------------------------------ Leer

        /// <summary>
        /// Lee el contenido de un archivo .scrapling. Si es válido devuelve una criatura NUEVA (con otro identificador, sin
        /// posición: llega a la mesa con humo) y la bandeja no cambia. Si no, false y el motivo. Los accesorios que ya existen
        /// aquí (mismo identificador) se reutilizan; los nuevos quedan solo en la criatura.
        /// </summary>
        public static bool TryDecodeBytes(byte[] raw, out CreatureData creature, out string error)
        {
            creature = null;
            error = null;
            var created = new List<UnityEngine.Object>();            // texturas ya creadas: se liberan si algo falla
            try
            {
                if (raw == null || raw.Length < 8) { error = "Los datos están vacíos o dañados."; return false; }
                byte[] data = Inflate(raw);
                using (var r = new BinaryReader(new MemoryStream(data), Encoding.UTF8))
                {
                    byte version = r.ReadByte();
                    if (version > FormatVersion) { error = "El archivo es de una versión más nueva del juego."; return false; }
                    if (version >= 2) ReadBytes(r);                   // la miniatura no hace falta para crear la criatura

                    var c = new CreatureData
                    {
                        Name = Clean(r.ReadString(), 20, CreatureStore.DefaultName),
                        Thickness = Mathf.Clamp(Finite(r.ReadSingle()), 0.05f, 2f),
                        Polygon = ReadPolygon(r),
                    };
                    c.Face = ReadTexture(r, created);

                    if (r.ReadBoolean())
                    {
                        int size = r.ReadInt32();
                        if (size < 1 || size > MaxTexSide) throw new InvalidDataException("capa");
                        var tex = LoadImage(ReadBytes(r), created);
                        if (tex.width != size || tex.height != size) throw new InvalidDataException("capa");
                        c.PaintLayer = tex.GetPixels32();
                        c.PaintLayerSize = size;
                        Scenery.Kill(tex); created.Remove(tex);
                    }

                    int count = r.ReadInt32();
                    if (count < 0 || count > MaxAccessories) throw new InvalidDataException("accesorios");
                    var pieces = new List<AccessoryData>();
                    for (int i = 0; i < count; i++)
                    {
                        string id = r.ReadString();
                        string name = Clean(r.ReadString(), 20, AccessoryStore.DefaultName);
                        float thickness = Mathf.Clamp(Finite(r.ReadSingle()), 0.005f, 1f);
                        var poly = ReadPolygon(r);
                        var face = ReadTexture(r, created);
                        var existing = FindAccessory(id);
                        if (existing != null) { pieces.Add(existing); if (face != null) { Scenery.Kill(face); created.Remove(face); } }
                        else pieces.Add(new AccessoryData { Id = string.IsNullOrEmpty(id) ? Guid.NewGuid().ToString("N") : id, Name = name, Polygon = poly, Thickness = thickness, Face = face });
                    }

                    int placedCount = r.ReadInt32();
                    if (placedCount < 0 || placedCount > MaxPlaced) throw new InvalidDataException("colocación");
                    for (int i = 0; i < placedCount; i++)
                    {
                        int index = r.ReadInt32();
                        var pos = ReadVec(r);
                        var rot = new Quaternion(Finite(r.ReadSingle()), Finite(r.ReadSingle()), Finite(r.ReadSingle()), Finite(r.ReadSingle()));
                        var scale = ReadVec(r);
                        if (index < 0 || index >= pieces.Count) throw new InvalidDataException("colocación");
                        if (Mathf.Abs(rot.x) + Mathf.Abs(rot.y) + Mathf.Abs(rot.z) + Mathf.Abs(rot.w) < 1e-4f) rot = Quaternion.identity;
                        c.Accessories.Add(new PlacedAccessory { Data = pieces[index], Position = pos, Rotation = rot.normalized, Scale = scale });
                    }
                    if (version >= 4) c.Personality = (Personality)r.ReadByte();   // un valor desconocido se trata como "sin elegir"
                    if (version >= 5)
                        foreach (var piece in pieces)
                        {
                            int holeCount = r.ReadInt32();
                            if (holeCount < 0 || holeCount > 64) throw new InvalidDataException("huecos");
                            var holes = new List<Vector2[]>();
                            for (int i = 0; i < holeCount; i++) holes.Add(ReadPolygon(r));
                            // Los que ya existen aquí conservan los suyos.
                            if (holes.Count > 0 && FindAccessory(piece.Id) != piece) piece.Holes = holes;
                        }
                    if (version >= 6)
                        foreach (var piece in pieces)
                        {
                            int partCount = r.ReadInt32();
                            if (partCount < 0 || partCount > 64) throw new InvalidDataException("piezas");
                            var others = new List<Vector2[]>();
                            for (int i = 0; i < partCount; i++) others.Add(ReadPolygon(r));
                            if (others.Count > 0 && FindAccessory(piece.Id) != piece) piece.Parts = others;
                        }
                    creature = c;
                    return true;
                }
            }
            catch (Exception e)
            {
                foreach (var o in created) if (o != null) Scenery.Kill(o);
                creature = null;
                error = e is FormatException || e is InvalidDataException || e is EndOfStreamException || e is IOException
                    ? "Los datos están incompletos o dañados."
                    : "No se pudo leer el archivo (" + e.GetType().Name + ").";
                return false;
            }
        }

        // ------------------------------------------------------------------ Archivos .scrapling

        public const string FileExtension = ".scrapling";

        /// <summary>Carpeta donde se guardan los archivos .scrapling (dentro de los datos del juego).</summary>
        public static string DefaultFolder => Path.Combine(WebBridge.DataRoot, "criaturas");

        /// <summary>Nombre de archivo seguro a partir del nombre de la criatura (sin caracteres que Windows no admite).</summary>
        public static string SafeFileName(string name)
        {
            var sb = new StringBuilder();
            var bad = Path.GetInvalidFileNameChars();
            foreach (char ch in (name ?? "").Trim())
                if (Array.IndexOf(bad, ch) < 0 && !char.IsControl(ch)) sb.Append(ch);
            string s = sb.ToString().Trim().TrimEnd('.');
            if (s.Length > 40) s = s.Substring(0, 40).TrimEnd();
            return s.Length == 0 ? CreatureStore.DefaultName : s;
        }

        /// <summary>Guarda la criatura como archivo .scrapling (sin pisar uno existente: agrega " (2)", " (3)"...). Devuelve la ruta o null si falla.</summary>
        public static string SaveToFile(CreatureData c, string folder = null)
        {
            try
            {
                folder = folder ?? DefaultFolder;
                Directory.CreateDirectory(folder);
                string path = FreePath(folder, SafeFileName(c.Name)), tmp = path + ".tmp";
                File.WriteAllBytes(tmp, EncodeBytes(c));
                File.Move(tmp, path);
                WebBridge.Flush();
                return path;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[CardboardPets] No se pudo guardar el archivo: " + e.Message);
                return null;
            }
        }

        static string FreePath(string folder, string baseName)
        {
            string path = Path.Combine(folder, baseName + FileExtension);
            for (int n = 2; File.Exists(path); n++) path = Path.Combine(folder, $"{baseName} ({n}){FileExtension}");
            return path;
        }

        /// <summary>Copia a la carpeta un archivo .scrapling que viene de fuera (en la web, elegido en el navegador). Devuelve la ruta o null.</summary>
        public static string AddFile(string fileName, byte[] bytes)
        {
            try
            {
                Directory.CreateDirectory(DefaultFolder);
                string path = FreePath(DefaultFolder, SafeFileName(Path.GetFileNameWithoutExtension(fileName)));
                File.WriteAllBytes(path, bytes);
                WebBridge.Flush();
                return path;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[CardboardPets] No se pudo copiar el archivo: " + e.Message);
                return null;
            }
        }

        /// <summary>Borra un archivo .scrapling. Devuelve false si no se pudo.</summary>
        public static bool DeleteFile(string path)
        {
            try
            {
                File.Delete(path);
                WebBridge.Flush();
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[CardboardPets] No se pudo borrar el archivo: " + e.Message);
                return false;
            }
        }

        /// <summary>Los archivos .scrapling de la carpeta, del más nuevo al más viejo (máximo 100).</summary>
        public static List<FileInfo> ListFiles(string folder = null)
        {
            var list = new List<FileInfo>();
            try
            {
                folder = folder ?? DefaultFolder;
                if (!Directory.Exists(folder)) return list;
                foreach (var f in Directory.GetFiles(folder, "*" + FileExtension)) list.Add(new FileInfo(f));
                list.Sort((a, b) => b.LastWriteTimeUtc.CompareTo(a.LastWriteTimeUtc));
                if (list.Count > 100) list.RemoveRange(100, list.Count - 100);
            }
            catch (Exception e) { Debug.LogWarning("[CardboardPets] No se pudo leer la carpeta de criaturas: " + e.Message); }
            return list;
        }

        /// <summary>Lee un archivo .scrapling. Si es válido devuelve una criatura nueva (ver TryDecodeBytes).</summary>
        public static bool TryLoadFile(string path, out CreatureData creature, out string error)
        {
            creature = null;
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists) { error = "El archivo ya no existe."; return false; }
                if (info.Length > MaxBytes) { error = "El archivo es demasiado grande."; return false; }
                return TryDecodeBytes(File.ReadAllBytes(path), out creature, out error);
            }
            catch (Exception e)
            {
                error = "No se pudo abrir el archivo (" + e.GetType().Name + ").";
                return false;
            }
        }

        /// <summary>
        /// Lee solo el encabezado de un archivo .scrapling (nombre y miniatura JPG, si trae) sin crear la criatura:
        /// sirve para mostrar la lista con vista previa. Los archivos viejos no traen miniatura (thumbJpg = null).
        /// </summary>
        public static bool TryPeekFile(string path, out string name, out byte[] thumbJpg)
        {
            name = null;
            thumbJpg = null;
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists || info.Length > MaxBytes) return false;
                byte[] data = Inflate(File.ReadAllBytes(path));
                using (var r = new BinaryReader(new MemoryStream(data), Encoding.UTF8))
                {
                    byte version = r.ReadByte();
                    if (version > FormatVersion) return false;
                    if (version >= 2) { var t = ReadBytes(r); if (t.Length > 0 && version >= 3) thumbJpg = t; }
                    name = Clean(r.ReadString(), 20, CreatureStore.DefaultName);
                    return true;
                }
            }
            catch (Exception) { return false; }
        }

        // ------------------------------------------------------------------ Miniatura

        /// <summary>
        /// Miniatura de un archivo que no la trae (los guardados antes de que existiera): se lee la criatura, se dibuja y se
        /// libera lo que se creó. No modifica el archivo. Null si el archivo no se puede leer.
        /// </summary>
        public static byte[] BuildThumbnailFromFile(string path)
        {
            if (!TryLoadFile(path, out var c, out _)) return null;
            try { return BuildThumbnail(c); }
            catch (Exception e) { Debug.LogWarning("[CardboardPets] No se pudo hacer la miniatura: " + e.Message); return null; }
            finally
            {
                if (c.Face != null) Scenery.Kill(c.Face);
                foreach (var p in c.Accessories)
                {
                    var d = p.Data;
                    // Solo se liberan los accesorios que llegaron con el archivo; los que ya existen aquí se conservan.
                    if (d != null && d.Face != null && FindAccessory(d.Id) != d) { Scenery.Kill(d.Face); d.Face = null; }
                }
            }
        }

        public const int ThumbSize = 80;

        /// <summary>
        /// Vista previa de la criatura (JPG de 80×80 sobre fondo oscuro): el cuerpo con su pintura y los accesorios encima,
        /// dibujados por muestreo de cada píxel (sin cámara ni escena). Los accesorios se aproximan en el plano de la cara.
        /// </summary>
        public static byte[] BuildThumbnail(CreatureData c)
        {
            if (c == null || c.Polygon == null || c.Polygon.Length < 3) return null;
            int size = ThumbSize;
            Rect body = PolygonUtils.Bounds(c.Polygon);
            float bodyUv = 1f / Mathf.Max(body.width, body.height, 1e-4f);

            // Capas de atrás hacia adelante: la cara visible está del lado -Z, así que lo que tiene Z positivo queda DETRÁS del
            // cuerpo (solo se ve lo que sobresale de su silueta) y lo de Z negativo, delante. El cuerpo es la capa null, en Z = 0.
            var pieces = new List<PlacedAccessory>();
            foreach (var p in c.Accessories) if (p.Data != null && p.Data.Polygon != null && p.Data.Polygon.Length >= 3) pieces.Add(p);
            var layers = new List<PlacedAccessory>(pieces) { null };
            layers.Sort((a, b) => (b == null ? 0f : b.Position.z).CompareTo(a == null ? 0f : a.Position.z));

            // Encuadre: el cuerpo más lo que sobresalga de los accesorios.
            float xMin = body.xMin, xMax = body.xMax, yMin = body.yMin, yMax = body.yMax;
            foreach (var p in pieces)
                foreach (var outline in p.Data.Outlines())
                    foreach (var v in outline)
                    {
                        Vector3 w = p.Position + p.Rotation * Vector3.Scale(new Vector3(v.x, v.y, 0f), p.Scale);
                        xMin = Mathf.Min(xMin, w.x); xMax = Mathf.Max(xMax, w.x); yMin = Mathf.Min(yMin, w.y); yMax = Mathf.Max(yMax, w.y);
                    }
            float span = Mathf.Max(xMax - xMin, yMax - yMin, 1e-3f) * 1.12f;
            Vector2 center = new Vector2((xMin + xMax) * 0.5f, (yMin + yMax) * 0.5f);
            float pixel = span / size;

            Color bg = new Color(0.13f, 0.10f, 0.08f);
            Color kraft = new Color(0.78f, 0.60f, 0.39f), rimColor = new Color(0.20f, 0.12f, 0.07f);
            var px = new Color32[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    Vector2 q = center + new Vector2((x + 0.5f) / size - 0.5f, (y + 0.5f) / size - 0.5f) * span;
                    Color col = bg;

                    foreach (var p in layers)
                    {
                        if (p == null)
                        {
                            if (Sample(c.Polygon, q, out float edge))
                                col = Shade(c.Face, kraft, rimColor, (q.x - body.xMin) * bodyUv, (q.y - body.yMin) * bodyUv, edge, pixel);
                            continue;
                        }
                        Vector3 local = Quaternion.Inverse(p.Rotation) * new Vector3(q.x - p.Position.x, q.y - p.Position.y, 0f);
                        local = new Vector3(local.x / Mathf.Max(Mathf.Abs(p.Scale.x), 1e-4f), local.y / Mathf.Max(Mathf.Abs(p.Scale.y), 1e-4f), 0f);
                        Vector2[] poly = null;
                        float aEdge = 0f;
                        foreach (var outline in p.Data.Outlines())
                            if (Sample(outline, new Vector2(local.x, local.y), out aEdge)) { poly = outline; break; }
                        if (poly == null) continue;
                        if (!PolygonUtils.InMaterial(p.Data.Polygon, p.Data.Parts, p.Data.Holes, new Vector2(local.x, local.y))) continue;
                        Rect ab = PolygonUtils.Bounds(p.Data.Polygon, p.Data.Parts);
                        float auv = 1f / Mathf.Max(ab.width, ab.height, 1e-4f);
                        col = Shade(p.Data.Face, kraft, rimColor, (local.x - ab.xMin) * auv, (local.y - ab.yMin) * auv, aEdge * Mathf.Max(Mathf.Abs(p.Scale.x), 1e-4f), pixel);
                    }
                    px[y * size + x] = col;
                }
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.SetPixels32(px);
            tex.Apply(false);
            byte[] jpg = tex.EncodeToJPG(85);
            Scenery.Kill(tex);
            return jpg;
        }

        /// <summary>¿El punto está dentro del polígono? Además devuelve la distancia a su borde.</summary>
        static bool Sample(Vector2[] poly, Vector2 q, out float edgeDistance)
        {
            bool inside = false;
            float best = float.MaxValue;
            for (int i = 0, n = poly.Length, j = n - 1; i < n; j = i++)
            {
                Vector2 a = poly[i], b = poly[j];
                if ((a.y > q.y) != (b.y > q.y) && q.x < (b.x - a.x) * (q.y - a.y) / (b.y - a.y) + a.x) inside = !inside;
                best = Mathf.Min(best, PolygonUtils.DistanceToSegment(q, a, b));
            }
            edgeDistance = best;
            return inside;
        }

        static Color Shade(Texture2D face, Color kraft, Color rim, float u, float v, float edgeDistance, float pixel)
        {
            Color col = face != null ? face.GetPixelBilinear(u, v) : kraft;
            col.a = 1f;
            float k = Mathf.Clamp01(edgeDistance / (pixel * 1.6f));          // borde oscuro de un par de píxeles, como el cartón de canto
            return Color.Lerp(rim, col, k);
        }

        /// <summary>Un accesorio que ya existe aquí con ese identificador (en la bandeja o en alguna criatura).</summary>
        static AccessoryData FindAccessory(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            foreach (var a in AccessoryStore.Library) if (a.Id == id) return a;
            foreach (var c in CreatureStore.All)
                foreach (var p in c.Accessories) if (p.Data != null && p.Data.Id == id) return p.Data;
            return null;
        }

        // ------------------------------------------------------------------ Piezas del formato

        static float Finite(float v)
        {
            if (float.IsNaN(v) || float.IsInfinity(v)) throw new InvalidDataException("número");
            return v;
        }

        static string Clean(string s, int max, string fallback)
        {
            s = (s ?? "").Trim();
            var sb = new StringBuilder();
            foreach (char ch in s) if (!char.IsControl(ch)) sb.Append(ch);
            s = sb.ToString();
            if (s.Length > max) s = s.Substring(0, max);
            return s.Length == 0 ? fallback : s;
        }

        static void WriteVec(BinaryWriter w, Vector3 v) { w.Write(v.x); w.Write(v.y); w.Write(v.z); }
        static Vector3 ReadVec(BinaryReader r) => new Vector3(Finite(r.ReadSingle()), Finite(r.ReadSingle()), Finite(r.ReadSingle()));

        static void WritePolygon(BinaryWriter w, Vector2[] poly)
        {
            poly = poly ?? new Vector2[0];
            w.Write(poly.Length);
            foreach (var p in poly) { w.Write(p.x); w.Write(p.y); }
        }

        static Vector2[] ReadPolygon(BinaryReader r)
        {
            int n = r.ReadInt32();
            if (n < 3 || n > MaxPoints) throw new InvalidDataException("polígono");
            var poly = new Vector2[n];
            for (int i = 0; i < n; i++)
            {
                float x = Finite(r.ReadSingle()), y = Finite(r.ReadSingle());
                if (Mathf.Abs(x) > 1000f || Mathf.Abs(y) > 1000f) throw new InvalidDataException("polígono");
                poly[i] = new Vector2(x, y);
            }
            return poly;
        }

        static void WriteBytes(BinaryWriter w, byte[] bytes) { w.Write(bytes.Length); w.Write(bytes); }

        static byte[] ReadBytes(BinaryReader r)
        {
            int n = r.ReadInt32();
            if (n < 0 || n > MaxBytes || n > r.BaseStream.Length - r.BaseStream.Position) throw new InvalidDataException("tamaño");
            return r.ReadBytes(n);
        }

        /// <summary>Textura: 0 = ninguna; 1 = PNG (sin pérdida); 2 = JPG (más chica, para el cartón con fibra). Se elige la mejor.</summary>
        static void WriteTexture(BinaryWriter w, Texture2D tex)
        {
            if (tex == null) { w.Write((byte)0); return; }
            byte[] png = tex.EncodeToPNG();
            bool opaque = true;
            foreach (var px in tex.GetPixels32()) if (px.a < 255) { opaque = false; break; }
            byte[] jpg = opaque ? tex.EncodeToJPG(90) : null;
            // El PNG se prefiere (sin pérdida) salvo que el JPG sea mucho más chico.
            if (jpg != null && png.Length > jpg.Length * 1.3f) { w.Write((byte)2); WriteBytes(w, jpg); }
            else { w.Write((byte)1); WriteBytes(w, png); }
        }

        static Texture2D ReadTexture(BinaryReader r, List<UnityEngine.Object> created)
        {
            byte kind = r.ReadByte();
            if (kind == 0) return null;
            if (kind != 1 && kind != 2) throw new InvalidDataException("textura");
            return LoadImage(ReadBytes(r), created);
        }

        static Texture2D LoadImage(byte[] bytes, List<UnityEngine.Object> created)
        {
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            created.Add(tex);
            if (!tex.LoadImage(bytes)) throw new InvalidDataException("imagen");
            if (tex.width > MaxTexSide || tex.height > MaxTexSide) throw new InvalidDataException("imagen demasiado grande");
            return tex;
        }

        /// <summary>Descomprime con un tope de tamaño (un archivo malicioso no puede inflarse sin límite).</summary>
        static byte[] Inflate(byte[] raw)
        {
            using (var input = new MemoryStream(raw))
            using (var gz = new GZipStream(input, CompressionMode.Decompress))
            using (var output = new MemoryStream())
            {
                var buf = new byte[64 * 1024];
                int n;
                while ((n = gz.Read(buf, 0, buf.Length)) > 0)
                {
                    output.Write(buf, 0, n);
                    if (output.Length > MaxBytes) throw new InvalidDataException("demasiado grande");
                }
                return output.ToArray();
            }
        }
    }
}
