using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace CardboardPets.Core
{
    /// <summary>
    /// Guardado local: las criaturas de la mesa (forma, pintura, accesorios, nombre y posición), las decoraciones y la bandeja
    /// de accesorios. Un JSON (game.json) más las texturas como PNG, en la carpeta de datos del juego.
    /// Se guarda solo (al llevar una criatura a la mesa, al guardar un accesorio, al tirar algo a la basura,
    /// cada cierto tiempo y al salir) y se carga solo al arrancar. Lo que está a medias en el taller no se guarda.
    /// </summary>
    public static class SaveSystem
    {
        const int Version = 1;

        public static DateTime LastSaved { get; private set; }
        public static bool HasSaved => LastSaved != default;

        public static string DefaultDir => Path.Combine(WebBridge.DataRoot, "save");

        // ------------------------------------------------------------------ Formato en disco

        [Serializable] class PlacedRecord { public string accessoryId; public Vector3 position; public Quaternion rotation; public Vector3 scale; }

        [Serializable] class HoleRecord { public Vector2[] points; }

        [Serializable] class PackItemRecord
        {
            public string accessoryId;
            public Vector2 offset;
            public float lift;
            public bool back;
            public Quaternion rotation;
            public Vector3 scale;
        }

        [Serializable] class PackRecord
        {
            public string id, name;
            public Vector2 anchor;
            public List<PackItemRecord> items = new List<PackItemRecord>();
        }

        [Serializable] class AccessoryRecord
        {
            public string id, name, face;           // face = nombre del PNG ("" = cartón liso)
            public int revision;
            public Vector2[] polygon;
            public float thickness;
            public bool hidden;                     // ya no está en la bandeja, pero alguna criatura lo lleva puesto
            public float placeScale;                // tamaño con que se pega (0 en partidas viejas = 1)
            public List<HoleRecord> holes = new List<HoleRecord>();
            public List<HoleRecord> parts = new List<HoleRecord>();   // otras piezas sueltas del mismo accesorio
        }

        [Serializable] class CreatureRecord
        {
            public string id, name, face, layer;   // layer = PNG de la capa de pintura ("" = no hay)
            public int revision;
            public int personality;                // 0 = sin elegir (partidas anteriores): la propone la silueta
            public Vector2[] polygon;
            public float thickness;
            public bool hasPosition;
            public Vector3 position;
            public List<PlacedRecord> accessories = new List<PlacedRecord>();
        }

        [Serializable] class DecorationRecord
        {
            public string id;
            public Vector2[] half, outline;         // en cruz: la media silueta; con base: la figura entera
            public float thickness, yaw;
            public bool hasPosition;
            public Vector3 position;
            public string face, layer;              // PNG de la pintura y de su capa ("" = cartón liso)
            public int revision;
        }

        [Serializable] class SaveFile
        {
            public int version = Version;
            public List<AccessoryRecord> accessories = new List<AccessoryRecord>();
            public bool examplesGiven;              // los accesorios de ejemplo ya se entregaron
            public List<PackRecord> packs = new List<PackRecord>();
            public List<CreatureRecord> creatures = new List<CreatureRecord>();
            public List<Color> recentColors = new List<Color>();
            public List<DecorationRecord> decorations = new List<DecorationRecord>();
        }

        // ------------------------------------------------------------------ Arranque y guardado automático

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Boot() => Load();

        /// <summary>Guarda en la carpeta de datos del juego. No hace nada fuera del modo juego (así las pruebas del editor no pisan la partida).</summary>
        public static void Save()
        {
            if (!Application.isPlaying) return;
            SaveTo(DefaultDir);
        }

        /// <summary>Carga la partida guardada (si existe). No hace nada fuera del modo juego.</summary>
        public static void Load()
        {
            if (!Application.isPlaying) return;
            LoadFrom(DefaultDir);
        }

        // ------------------------------------------------------------------ Guardar

        public static bool SaveTo(string dir)
        {
            try
            {
                Directory.CreateDirectory(dir);
                var used = new HashSet<string>();
                var file = new SaveFile();
                file.recentColors.AddRange(ColorHistory.Recent);
                file.examplesGiven = AccessoryStore.ExamplesGiven;

                // La bandeja y, además, los accesorios que algún Scrapling lleva puestos aunque ya no estén en la bandeja.
                var toSave = new List<AccessoryData>(AccessoryStore.Library);
                foreach (var c in CreatureStore.All)
                    foreach (var p in c.Accessories)
                        if (p.Data != null && !toSave.Contains(p.Data)) toSave.Add(p.Data);
                foreach (var pack in AccessoryStore.Packs)
                {
                    var rec = new PackRecord { id = pack.Id, name = pack.Name, anchor = pack.Anchor };
                    foreach (var item in pack.Items)
                    {
                        if (!toSave.Contains(item.Data)) toSave.Add(item.Data);
                        rec.items.Add(new PackItemRecord { accessoryId = item.Data.Id, offset = item.Offset, lift = item.Lift, back = item.Back, rotation = item.Rotation, scale = item.Scale });
                    }
                    file.packs.Add(rec);
                }
                foreach (var a in toSave)
                {
                    var holes = new List<HoleRecord>();
                    if (a.Holes != null) foreach (var h in a.Holes) holes.Add(new HoleRecord { points = h });
                    file.accessories.Add(new AccessoryRecord
                    {
                        holes = holes,
                        parts = a.Parts != null ? a.Parts.ConvertAll(o => new HoleRecord { points = o }) : new List<HoleRecord>(),
                        id = a.Id, name = a.Name, polygon = a.Polygon, thickness = a.Thickness,
                        hidden = !AccessoryStore.InLibrary(a), revision = a.Revision, placeScale = a.PlaceScale,
                        face = WriteTexture(dir, "acc_" + a.Id + (a.Revision > 0 ? "_r" + a.Revision : ""), a.Face, used),
                    });
                }
                foreach (var c in CreatureStore.All)
                {
                    string rev = c.Revision > 0 ? "_r" + c.Revision : "";
                    var rec = new CreatureRecord
                    {
                        id = c.Id, name = c.Name, polygon = c.Polygon, thickness = c.Thickness, personality = (int)c.Personality,
                        hasPosition = c.HasPosition, position = c.Position, revision = c.Revision,
                        face = WriteTexture(dir, "cre_" + c.Id + rev, c.Face, used),
                        layer = WriteLayer(dir, "crl_" + c.Id + rev, c.PaintLayer, c.PaintLayerSize, c.LayerPath, used),
                    };
                    foreach (var p in c.Accessories)
                        if (p.Data != null)
                            rec.accessories.Add(new PlacedRecord { accessoryId = p.Data.Id, position = p.Position, rotation = p.Rotation, scale = p.Scale });
                    file.creatures.Add(rec);
                }

                foreach (var d in DecorationStore.All)
                {
                    string rev = d.Revision > 0 ? "_r" + d.Revision : "";
                    file.decorations.Add(new DecorationRecord
                    {
                        id = d.Id, half = d.Half, outline = d.Outline, thickness = d.Thickness, yaw = d.Yaw,
                        hasPosition = d.HasPosition, position = d.Position, revision = d.Revision,
                        face = WriteTexture(dir, "dec_" + d.Id + rev, d.Face, used),
                        layer = d.Face != null ? WriteLayer(dir, "del_" + d.Id + rev, d.PaintLayer, d.PaintLayerSize, d.LayerPath, used) : "",
                    });
                }

                // Escritura atómica: primero a un temporal y luego se reemplaza el archivo.
                string path = Path.Combine(dir, "game.json"), tmp = path + ".tmp";
                File.WriteAllText(tmp, JsonUtility.ToJson(file, true));
                if (File.Exists(path)) File.Delete(path);
                File.Move(tmp, path);

                // Limpia las texturas de lo que ya no existe (criaturas tiradas a la basura, etc.).
                foreach (var f in Directory.GetFiles(dir, "*.png"))
                    if (!used.Contains(Path.GetFileName(f))) File.Delete(f);

                LastSaved = DateTime.Now;
                WebBridge.Flush();
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[CardboardPets] No se pudo guardar la partida: " + e.Message);
                return false;
            }
        }

        /// <summary>Guarda la capa de pintura (para poder editarla después). "" si no tiene.</summary>
        static string WriteLayer(string dir, string baseName, Color32[] layer, int size, string layerPath, HashSet<string> used)
        {
            string name = baseName + ".png", path = Path.Combine(dir, name);
            if (layer != null)
            {
                if (!File.Exists(path))
                {
                    var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
                    tex.SetPixels32(layer);
                    File.WriteAllBytes(path, tex.EncodeToPNG());
                    if (Application.isPlaying) UnityEngine.Object.Destroy(tex); else UnityEngine.Object.DestroyImmediate(tex);
                }
            }
            else if (!File.Exists(path))
            {
                // Venía de otra carpeta (por ejemplo, una prueba): se copia si existe.
                if (string.IsNullOrEmpty(layerPath) || !File.Exists(layerPath)) return "";
                File.Copy(layerPath, path, true);
            }
            used.Add(name);
            return name;
        }

        static string WriteTexture(string dir, string baseName, Texture2D tex, HashSet<string> used)
        {
            if (tex == null) return "";
            string name = baseName + ".png";
            used.Add(name);
            string path = Path.Combine(dir, name);
            if (!File.Exists(path)) File.WriteAllBytes(path, tex.EncodeToPNG());     // las pinturas ya hechas no cambian
            return name;
        }

        // ------------------------------------------------------------------ Cargar

        public static bool LoadFrom(string dir)
        {
            string path = Path.Combine(dir, "game.json");
            if (!File.Exists(path)) return false;
            try
            {
                var file = JsonUtility.FromJson<SaveFile>(File.ReadAllText(path));
                if (file == null || file.version > Version) throw new InvalidDataException("formato desconocido");

                var accessories = new List<AccessoryData>();
                var byId = new Dictionary<string, AccessoryData>();
                foreach (var r in file.accessories)
                {
                    var d = new AccessoryData
                    {
                        Id = r.id, Name = r.name, Polygon = r.polygon, Thickness = r.thickness,
                        Face = ReadTexture(dir, r.face), Revision = r.revision,
                        PlaceScale = r.placeScale > 0f ? r.placeScale : 1f,
                    };
                    if (r.holes != null && r.holes.Count > 0)
                    {
                        d.Holes = new List<Vector2[]>();
                        foreach (var h in r.holes) if (h.points != null && h.points.Length >= 3) d.Holes.Add(h.points);
                    }
                    if (r.parts != null && r.parts.Count > 0)
                    {
                        d.Parts = new List<Vector2[]>();
                        foreach (var o in r.parts) if (o.points != null && o.points.Length >= 3) d.Parts.Add(o.points);
                    }
                    if (!r.hidden) accessories.Add(d);           // los ocultos solo sirven para las criaturas que los llevan
                    byId[d.Id] = d;
                }
                AccessoryStore.Restore(accessories);
                AccessoryStore.ExamplesGiven = file.examplesGiven;
                if (file.packs != null)
                    foreach (var r in file.packs)
                    {
                        var pack = new AccessoryPack { Id = r.id, Name = r.name, Anchor = r.anchor };
                        foreach (var item in r.items)
                            if (byId.TryGetValue(item.accessoryId, out var data))
                                pack.Items.Add(new PackItem { Data = data, Offset = item.offset, Lift = item.lift, Back = item.back, Rotation = item.rotation, Scale = item.scale });
                        if (pack.Items.Count > 0) AccessoryStore.Packs.Add(pack);
                    }

                var creatures = new List<CreatureData>();
                foreach (var r in file.creatures)
                {
                    var c = new CreatureData
                    {
                        Id = r.id, Name = r.name, Polygon = r.polygon, Thickness = r.thickness,
                        HasPosition = r.hasPosition, Position = r.position, Face = ReadTexture(dir, r.face),
                        Revision = r.revision, Personality = (Personality)r.personality,
                        LayerPath = string.IsNullOrEmpty(r.layer) ? null : Path.Combine(dir, r.layer),
                    };
                    foreach (var p in r.accessories)
                        if (byId.TryGetValue(p.accessoryId, out var data))
                            c.Accessories.Add(new PlacedAccessory { Data = data, Position = p.position, Rotation = p.rotation, Scale = p.scale });
                    creatures.Add(c);
                }
                CreatureStore.Restore(creatures);
                var decorations = new List<DecorationData>();
                foreach (var r in file.decorations ?? new List<DecorationRecord>())
                    if ((r.half != null && r.half.Length >= 3) || (r.outline != null && r.outline.Length >= 3))
                        decorations.Add(new DecorationData
                        {
                            Id = r.id, Half = r.half, Outline = r.outline != null && r.outline.Length >= 3 ? r.outline : null,
                            Thickness = r.thickness, Yaw = r.yaw,
                            HasPosition = r.hasPosition, Position = r.position, Revision = r.revision,
                            Face = ReadTexture(dir, r.face),
                            LayerPath = string.IsNullOrEmpty(r.layer) ? null : Path.Combine(dir, r.layer),
                        });
                DecorationStore.Restore(decorations);
                ColorHistory.Restore(file.recentColors ?? new List<Color>());
                LastSaved = File.GetLastWriteTime(path);
                return true;
            }
            catch (Exception e)
            {
                // Si el archivo está dañado se conserva una copia y se empieza de cero.
                Debug.LogWarning("[CardboardPets] No se pudo leer la partida guardada: " + e.Message);
                try { File.Copy(path, path + ".dañado", true); } catch { /* sin copia */ }
                return false;
            }
        }

        static Texture2D ReadTexture(string dir, string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            string path = Path.Combine(dir, name);
            if (!File.Exists(path)) return null;
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            if (!tex.LoadImage(File.ReadAllBytes(path))) { Scenery.Kill(tex); return null; }
            return tex;
        }

        // ------------------------------------------------------------------ Borrar

        /// <summary>Borra la partida guardada del disco (no toca lo que está en memoria).</summary>
        public static void DeleteSave(string dir = null)
        {
            dir = dir ?? DefaultDir;
            try { if (Directory.Exists(dir)) Directory.Delete(dir, true); LastSaved = default; WebBridge.Flush(); }
            catch (Exception e) { Debug.LogWarning("[CardboardPets] No se pudo borrar el guardado: " + e.Message); }
        }
    }
}
