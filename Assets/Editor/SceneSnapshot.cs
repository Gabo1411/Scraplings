using System;
using System.IO;
using System.Reflection;
using CardboardPets.Painting;
using CardboardPets.Table;
using CardboardPets.Viewer;
using CardboardPets.Workshop;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace CardboardPets.EditorTools
{
    /// <summary>Renderiza capturas de las escenas desde el modo edición (para revisar el aspecto sin abrir el juego).</summary>
    public static class SceneSnapshot
    {
        const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

        static string OutDir()
        {
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++) if (args[i] == "-snapOut") return args[i + 1];
            return Path.Combine(Application.dataPath, "../Snapshots");
        }

        static void Invoke(object o, string method, params object[] a) => o.GetType().GetMethod(method, Any).Invoke(o, a);
        static object GetField(object o, string f) => o.GetType().GetField(f, Any).GetValue(o);
        static void SetField(object o, string f, object v) => o.GetType().GetField(f, Any).SetValue(o, v);

        public static void Run()
        {
            string dir = OutDir();
            Directory.CreateDirectory(dir);
            try
            {
                Shoot<WorkshopController>("P1_Recorte", dir, "P1_taller", c => { });
                Shoot<WorkshopController>("P1_Recorte", dir, "P1_taller_forma", c =>
                {
                    Invoke(c, "UsePreset", 3);
                    SetField(c, "bladeDir", new Vector2(0.9f, -0.4f).normalized);
                    var contour0 = (System.Collections.Generic.List<Vector2>)GetField(c, "contour");
                    Invoke(c, "UpdateStartMarker", contour0[0]);
                    Invoke(c, "UpdateKnife", new Vector2(-1.0f, 2.2f));
                });
                Shoot<WorkshopController>("P1_Recorte", dir, "P1_cuter_cortando", c =>
                {
                    Invoke(c, "UsePreset", 3);
                    var contour = (System.Collections.Generic.List<Vector2>)GetField(c, "contour");
                    var line = (LineRenderer)GetField(c, "trailLine");
                    int n = Mathf.Min(contour.Count, 90);
                    line.positionCount = n;
                    for (int i = 0; i < n; i++) line.SetPosition(i, new Vector3(contour[i].x, contour[i].y, -0.35f));
                    Invoke(c, "SyncTrail");
                    Vector2 tip = contour[n - 1];
                    Vector2 dir = (contour[n - 1] - contour[n - 4]).normalized;
                    SetField(c, "bladeDir", dir);
                    SetField(c, "bladePos", tip);
                    SetField(c, "cutting", true);
                    SetField(c, "bladeMoved", 0.1f);
                    var knife = GetField(c, "knife");
                    knife.GetType().GetMethod("SetVisible").Invoke(knife, new object[] { true });
                    knife.GetType().GetMethod("Place").Invoke(knife, new object[] { tip, dir, true, true, 1f });
                });
                Shoot<WorkshopController>("P1_Recorte", dir, "P1_hueco", c =>
                {
                    Invoke(c, "UsePreset", 3);
                    Invoke(c, "AutoCut");
                    SetField(c, "pieceT", 1f);
                    Invoke(c, "AnimatePiece");
                });
                Shoot<ExtrusionViewer>("P2_Extrusion", dir, "P2_extrusion", c => Invoke(c, "Update"));
                Shoot<PaintController>("P3_Personalizar", dir, "P3_pintura", c => Invoke(c, "Update"));
                foreach (var tool in new[] { CardboardPets.Painting.TransformGizmo.Tool.Move, CardboardPets.Painting.TransformGizmo.Tool.Rotate, CardboardPets.Painting.TransformGizmo.Tool.Scale })
                {
                    var t = tool;
                    Shoot<PaintController>("P3_Personalizar", dir, "P3_gizmo_" + t, c => PrepareCustomize(c, t));
                }
                Shoot<TableController>("P4_Mesa", dir, "P4_accesorios", c =>
                {
                    var poly = CardboardPets.Core.PolygonUtils.NormalizeToBase(CardboardPets.Core.SampleShapes.Get(3), CardboardPets.Core.CreatureStore.StandardSize);
                    var face = CardboardPets.Core.CardboardTextures.CreateTinted(new Color(0.6f, 0.8f, 0.5f), 256, 3);
                    var data = CardboardPets.Core.CreatureStore.Add(poly, face, 0.25f, "Gatito");
                    var heart = CardboardPets.Core.AccessoryStore.Add(CardboardPets.Core.SampleShapes.Get(8), "Corazón");
                    data.Accessories.Add(new CardboardPets.Core.PlacedAccessory
                    {
                        Data = heart, Position = new Vector3(0.1f, 1.6f, -0.2f), Scale = Vector3.one * 1.1f,
                        Rotation = Quaternion.Euler(0f, 0f, 12f)
                    });
                    Invoke(c, "SpawnActor", data);
                    var actors = c.GetComponentsInChildren<CreatureActor>();
                    for (int i = 0; i < 40; i++) foreach (var a in actors) a.Tick(0.05f);
                    SetField(c, "camYaw", 0f); SetField(c, "camPitch", 40f); SetField(c, "camDist", 7f);
                    SetField(c, "camTarget", new Vector3(actors[0].Ground.x, 2.6f, actors[0].Ground.y));
                    Invoke(c, "ApplyCamera", 0f);
                });
                Shoot<TableController>("P4_Mesa", dir, "P4_mesa", c => PrepareTable(c, 0f, 48f, 16f, true));
                Shoot<TableController>("P4_Mesa", dir, "P4_hover", c =>
                {
                    PrepareTable(c, 0f, 60f, 6.5f, true);
                    var all = c.GetComponentsInChildren<CreatureActor>();
                    for (int i = 1; i < all.Length; i++) all[i].gameObject.SetActive(false);
                    SetField(c, "camTarget", new Vector3(all[0].Ground.x, 2f, all[0].Ground.y));
                    Invoke(c, "ApplyCamera", 0f);
                });
                Shoot<TableController>("P4_Mesa", dir, "P4_mesa_sala", c => PrepareTable(c, 55f, 30f, 18f, false));
                Shoot<TableController>("P4_Mesa", dir, "P4_mesa_ventana", c => PrepareTable(c, -90f, 32f, 18f, false));
                // Caída al suelo con físicas reales y reaparición tendida en la mesa
                Shoot<TableController>("P4_Mesa", dir, "P4_suelo", c =>
                {
                    var poly = CardboardPets.Core.PolygonUtils.NormalizeToBase(CardboardPets.Core.SampleShapes.Get(1), CardboardPets.Core.CreatureStore.StandardSize);
                    var face = CardboardPets.Core.CardboardTextures.CreateTinted(new Color(0.95f, 0.8f, 0.2f), 256, 5);
                    var data = CardboardPets.Core.CreatureStore.Add(poly, face, 0.25f, "Estrella");
                    Invoke(c, "SpawnActor", data);
                    var a = c.GetComponentInChildren<CreatureActor>();
                    for (int i = 0; i < 40; i++) a.Tick(0.05f);
                    a.Ground = new Vector2(9f, 1f);
                    a.Grab(1.4f);
                    for (int i = 0; i < 30; i++) a.Tick(0.02f);
                    var prev = Physics.simulationMode; Physics.simulationMode = SimulationMode.Script;
                    a.FallToFloor(new Rect(-18f, -17f, 36f, 34f));
                    for (int i = 0; i < 400 && a.CurrentMode == CreatureActor.Mode.FloorFall; i++) { a.ApplyGravity(); Physics.Simulate(0.02f); a.Tick(0.02f); }
                    Physics.simulationMode = prev;
                    SetField(c, "camYaw", 0f); SetField(c, "camPitch", 40f); SetField(c, "camDist", 10f);
                    SetField(c, "camTarget", new Vector3(9f, 0.5f, 1f));
                    Invoke(c, "ApplyCamera", 0f);
                });
                Shoot<TableController>("P4_Mesa", dir, "P4_tendida_en_mesa", c =>
                {
                    var poly = CardboardPets.Core.PolygonUtils.NormalizeToBase(CardboardPets.Core.SampleShapes.Get(1), CardboardPets.Core.CreatureStore.StandardSize);
                    var face = CardboardPets.Core.CardboardTextures.CreateTinted(new Color(0.95f, 0.8f, 0.2f), 256, 5);
                    var data = CardboardPets.Core.CreatureStore.Add(poly, face, 0.25f, "Estrella");
                    Invoke(c, "SpawnActor", data);
                    var a = c.GetComponentInChildren<CreatureActor>();
                    for (int i = 0; i < 40; i++) a.Tick(0.05f);
                    a.Grab(1.4f);
                    var prev = Physics.simulationMode; Physics.simulationMode = SimulationMode.Script;
                    a.FallToFloor(new Rect(-18f, -17f, 36f, 34f));
                    for (int i = 0; i < 400 && a.CurrentMode == CreatureActor.Mode.FloorFall; i++) { a.ApplyGravity(); Physics.Simulate(0.02f); a.Tick(0.02f); }
                    Physics.simulationMode = prev;
                    for (int i = 0; i < 60; i++) a.Tick(0.02f);
                    a.AppearOnTable(new Vector2(0f, 0f));
                    for (int i = 0; i < 30; i++) a.Tick(0.02f);
                    SetField(c, "camYaw", 0f); SetField(c, "camPitch", 40f); SetField(c, "camDist", 8f);
                    SetField(c, "camTarget", new Vector3(0f, 2.3f, 0f));
                    Invoke(c, "ApplyCamera", 0f);
                });

                // Cesto de la interfaz (3D renderizado a textura): cerrado, a medio abrir y abierto
                {
                    var bin = new TrashBin();
                    var strip = new Texture2D(3 * 396, 492, TextureFormat.RGB24, false);
                    float[] progress = { -1f, 0.89f, 0.3f };       // cerrado (sin tirada), mitad de apertura, abierto de lleno
                    for (int k = 0; k < 3; k++)
                    {
                        if (k == 0) bin.Tick(0f, false, -1f, false); else bin.Tick(0f, false, progress[k], false);
                        var rtex = (RenderTexture)bin.Rendered;
                        var read = new Texture2D(rtex.width, rtex.height, TextureFormat.RGBA32, false);
                        var old = RenderTexture.active; RenderTexture.active = rtex;
                        read.ReadPixels(new Rect(0, 0, rtex.width, rtex.height), 0, 0); read.Apply();
                        RenderTexture.active = old;
                        var px = read.GetPixels();
                        var backdrop = new Color(0.62f, 0.50f, 0.40f);
                        for (int y = 0; y < rtex.height; y++)
                            for (int x = 0; x < rtex.width; x++)
                            {
                                var c = px[y * rtex.width + x];
                                strip.SetPixel(k * 396 + x, y, Color.Lerp(backdrop, new Color(c.r, c.g, c.b), c.a));
                            }
                        UnityEngine.Object.DestroyImmediate(read);
                    }
                    strip.Apply();
                    File.WriteAllBytes(Path.Combine(dir, "cesto.png"), strip.EncodeToPNG());
                    UnityEngine.Object.DestroyImmediate(strip);
                    bin.Destroy();
                }

                // Accesorio en curso: la extrusión y la pintura trabajan con él en vez de con la criatura
                CardboardPets.Core.AccessoryDraft.Begin(CardboardPets.Core.SampleShapes.Get(1));
                Shoot<ExtrusionViewer>("P2_Extrusion", dir, "P2_accesorio_extrusion", c => Invoke(c, "Update"));
                Shoot<PaintController>("P3_Personalizar", dir, "P3_accesorio_pintura", c => Invoke(c, "Update"));
                CardboardPets.Core.AccessoryDraft.Clear();

                // Miniatura de un accesorio pintado (bandeja)
                var tinted = CardboardPets.Core.CardboardTextures.CreateTinted(new Color(0.95f, 0.45f, 0.6f), 256, 7);
                var thumbData = CardboardPets.Core.AccessoryStore.Add(CardboardPets.Core.SampleShapes.Get(8), "Corazón", tinted);
                File.WriteAllBytes(Path.Combine(dir, "bandeja_miniatura.png"), thumbData.Thumb.EncodeToPNG());

                // Cursor de la mesa (pompón) sobre fondo de la mesa, para revisar su aspecto
                var gc = new CardboardPets.Core.GameCursor();
                var pom = (Texture2D)typeof(CardboardPets.Core.GameCursor).GetField("pompom", Any).GetValue(gc);
                var big = new Texture2D(128, 128, TextureFormat.RGBA32, false);
                var bg = new Color(0.97f, 0.72f, 0.42f);
                var src = pom.GetPixels(0);
                for (int i = 0; i < src.Length; i++) big.SetPixel(i % 128, i / 128, Color.Lerp(bg, new Color(src[i].r, src[i].g, src[i].b), src[i].a));
                big.Apply();
                File.WriteAllBytes(Path.Combine(dir, "cursor_pompon.png"), big.EncodeToPNG());
                gc.Destroy();
                Debug.Log("[Snapshot] listo en " + dir);
            }
            catch (Exception e) { Debug.LogError("[Snapshot] " + e); }
        }

        static void PrepareCustomize(PaintController c, CardboardPets.Painting.TransformGizmo.Tool tool)
        {
            var heart = CardboardPets.Core.AccessoryStore.Add(CardboardPets.Core.SampleShapes.Get(8), "Corazón");
            var star = CardboardPets.Core.AccessoryStore.Add(CardboardPets.Core.SampleShapes.Get(1), "Estrella");
            var ed = GetField(c, "accessories");
            var edType = ed.GetType();
            edType.GetMethod("AddFromLibrary").Invoke(ed, new object[] { star });
            edType.GetMethod("AddFromLibrary").Invoke(ed, new object[] { heart });
            var gizmo = edType.GetProperty("Gizmo").GetValue(ed);
            gizmo.GetType().GetField("tool").SetValue(gizmo, tool);
            var tabField = c.GetType().GetField("tab", Any);
            tabField.SetValue(c, System.Enum.ToObject(tabField.FieldType, 1));
            edType.GetMethod("Enter").Invoke(ed, new object[] { -25f, 12f, 8f });
            Invoke(c, "Update");
        }

        static void PrepareTable(TableController c, float yaw, float pitch, float dist, bool hover)
        {
            for (int i = 0; i < 4; i++) Invoke(c, "AddTestCreature");
            var actors = c.GetComponentsInChildren<CreatureActor>();
            for (int t = 0; t < 40; t++) foreach (var a in actors) a.Tick(0.05f);
            if (hover && actors.Length > 0)
            {
                actors[0].Hovered = true;
                for (int t = 0; t < 12; t++) actors[0].Tick(0.05f);
                var ringGo = (GameObject)typeof(CreatureActor).GetField("ring", Any).GetValue(actors[0]);
                var mat = (Material)typeof(CreatureActor).GetField("ringMat", Any).GetValue(actors[0]);
                var rr = ringGo.GetComponent<Renderer>();
                Debug.Log("[Snapshot] ringTex=" + (mat.mainTexture != null) + " shader=" + mat.shader.name + " queue=" + mat.renderQueue + " rendererEnabled=" + rr.enabled + " bounds=" + rr.bounds + " layer=" + ringGo.layer);
                Debug.Log("[Snapshot] ring active=" + ringGo.activeSelf + " pos=" + ringGo.transform.position + " scale=" + ringGo.transform.localScale + " color=" + mat.color + " actor=" + actors[0].Ground + " mode=" + actors[0].CurrentMode);
            }
            SetField(c, "camYaw", yaw); SetField(c, "camPitch", pitch); SetField(c, "camDist", dist);
            Invoke(c, "ApplyCamera", 0f);
            foreach (var ps in c.GetComponentsInChildren<ParticleSystem>()) ps.Simulate(8f, true, true);
        }

        static void Shoot<T>(string scene, string dir, string file, Action<T> setup) where T : MonoBehaviour
        {
            EditorSceneManager.OpenScene("Assets/Scenes/" + scene + ".unity", OpenSceneMode.Single);
            var ctrl = UnityEngine.Object.FindFirstObjectByType<T>();
            Invoke(ctrl, "Awake");
            setup(ctrl);

            var cam = Camera.main;
            var rt = new RenderTexture(1280, 720, 24, RenderTextureFormat.ARGB32);
            cam.targetTexture = rt;
            foreach (var b in cam.GetComponentsInChildren<CardboardPets.Core.CameraBackdrop>()) b.Fit();
            cam.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(1280, 720, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0);
            tex.Apply();
            File.WriteAllBytes(Path.Combine(dir, file + ".png"), tex.EncodeToPNG());
            RenderTexture.active = null;
            cam.targetTexture = null;
            UnityEngine.Object.DestroyImmediate(rt);
            UnityEngine.Object.DestroyImmediate(tex);
        }
    }
}
