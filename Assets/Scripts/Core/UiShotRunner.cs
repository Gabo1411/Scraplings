using System;
using System.Collections;
using System.IO;
using System.Reflection;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace CardboardPets.Core
{
    /// <summary>
    /// Herramienta de desarrollo: si existe la variable de entorno UISHOT_PLAN (ruta de un archivo de texto), recorre las
    /// escenas indicadas en modo juego y guarda capturas de pantalla (con la interfaz IMGUI incluida).
    /// Cada línea del plan: escena|archivo.png|cuadros de espera|pasos. Un paso es "Tipo.campo=valor" o "Tipo.método(arg)"
    /// sobre el primer objeto de ese tipo de la escena (se resuelve por reflexión), separados por ";".
    /// En el juego normal no hace nada.
    /// </summary>
    public class UiShotRunner : MonoBehaviour
    {
        string planPath;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            string plan = Environment.GetEnvironmentVariable("UISHOT_PLAN");
            if (string.IsNullOrEmpty(plan) || !File.Exists(plan) || FindFirstObjectByType<UiShotRunner>() != null) return;
            var go = new GameObject("UiShotRunner");
            DontDestroyOnLoad(go);
            go.AddComponent<UiShotRunner>().planPath = plan;
        }

        IEnumerator Start()
        {
            Debug.Log("[UiShot] iniciado");
            string outDir = Path.GetDirectoryName(planPath);
            foreach (string raw in File.ReadAllLines(planPath))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#")) continue;
                var parts = line.Split('|');
                string scene = parts[0], file = parts[1];
                int frames = parts.Length > 2 && int.TryParse(parts[2], out int f) ? f : 10;
                string steps = parts.Length > 3 ? parts[3] : "";

                if (scene != "-")                        // "-" = seguir en la escena en la que se quedó
                {
                    Debug.Log("[UiShot] cargando " + scene);
                    SceneManager.LoadScene(scene);
                    for (int i = 0; i < 4; i++) yield return null;
                }

                foreach (string step in steps.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    try { RunStep(step.Trim()); }
                    catch (Exception e) { Debug.LogWarning("[UiShot] paso '" + step + "': " + e.GetBaseException().Message); }
                    yield return null;
                }
                for (int i = 0; i < frames; i++) yield return null;

                Debug.Log("[UiShot] capturando " + file);
                yield return new WaitForEndOfFrame();
                var tex = ScreenCapture.CaptureScreenshotAsTexture();
                File.WriteAllBytes(Path.Combine(outDir, file), tex.EncodeToPNG());
                Destroy(tex);
                Debug.Log("[UiShot] " + file + " " + Screen.width + "x" + Screen.height);
            }
            Debug.Log("[UiShot] listo");
#if UNITY_EDITOR
            UnityEditor.EditorApplication.Exit(0);
#else
            Application.Quit();
#endif
        }

        const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;

        static Type FindType(string name)
        {
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                foreach (var t in asm.GetTypes())
                    if (t.Name == name && t.Namespace != null && t.Namespace.StartsWith("CardboardPets")) return t;
            throw new Exception("no existe el tipo " + name);
        }

        /// <summary>"Tipo.campo=valor" o "Tipo.método(arg1,arg2)". Valores: números, true/false, texto.</summary>
        static void RunStep(string step)
        {
            int paren = step.IndexOf('(');
            int eq = step.IndexOf('=');
            bool isCall = paren > 0 && (eq < 0 || paren < eq);
            string head = isCall ? step.Substring(0, paren) : step.Substring(0, eq);
            string arg = isCall ? step.Substring(paren + 1, step.LastIndexOf(')') - paren - 1) : step.Substring(eq + 1);
            int dot = head.IndexOf('.');
            var type = FindType(head.Substring(0, dot));
            string member = head.Substring(dot + 1);

            object target = null;
            if (typeof(UnityEngine.Object).IsAssignableFrom(type)) target = FindFirstObjectByType(type);

            // Cadena de miembros: "campo.sub.método"
            var path = member.Split('.');
            object cur = target;
            Type curType = type;
            for (int i = 0; i < path.Length - 1; i++)
            {
                var fi = curType.GetField(path[i], Any);
                if (fi != null) cur = fi.GetValue(cur);
                else cur = curType.GetProperty(path[i], Any).GetValue(cur);
                curType = cur.GetType();
            }
            string last = path[path.Length - 1];

            if (isCall)
            {
                var args = arg.Length == 0 ? new string[0] : arg.Split(',');
                foreach (var m in curType.GetMethods(Any))
                {
                    if (m.Name != last || m.GetParameters().Length != args.Length) continue;
                    var ps = m.GetParameters();
                    var vals = new object[args.Length];
                    for (int i = 0; i < args.Length; i++) vals[i] = Convert(args[i].Trim(), ps[i].ParameterType);
                    m.Invoke(cur, vals);
                    return;
                }
                throw new Exception("no existe el método " + last);
            }
            else
            {
                var fi = curType.GetField(last, Any);
                if (fi != null) { fi.SetValue(cur, Convert(arg, fi.FieldType)); return; }
                var pi = curType.GetProperty(last, Any);
                pi.SetValue(cur, Convert(arg, pi.PropertyType));
            }
        }

        static object Convert(string s, Type t)
        {
            if (t == typeof(string)) return s;
            if (t == typeof(int)) return int.Parse(s);
            if (t == typeof(float)) return float.Parse(s, System.Globalization.CultureInfo.InvariantCulture);
            if (t == typeof(bool)) return s == "true";
            if (t.IsEnum) return Enum.Parse(t, s);
            throw new Exception("tipo no soportado " + t.Name);
        }
    }

    /// <summary>Atajos para preparar estados de las escenas desde un plan de capturas (solo desarrollo).</summary>
    public static class UiShotHooks
    {
        const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;

        public static void Accessories(int n)
        {
            if (AccessoryStore.Library.Count > 0) return;
            int[] shapes = { 8, 1, 3, 5, 2, 4 };
            for (int i = 0; i < n; i++)
            {
                var tex = CardboardTextures.CreateTinted(Color.HSVToRGB(i / 7f, 0.5f, 0.95f), 128, 3 + i);
                AccessoryStore.Add(SampleShapes.Get(shapes[i % shapes.Length]), i == 0 ? "Corazón" : "Pieza " + (i + 1), tex, AccessoryData.DefaultThickness);
            }
        }

        public static void Creatures(int n)
        {
            if (CreatureStore.Count > 0) return;
            for (int i = 0; i < n; i++)
            {
                if (!PolygonUtils.TryClean(SampleShapes.Get(1 + (i * 2) % 8), 0.0005f, 1e-4f, out var clean, out _)) continue;
                var poly = PolygonUtils.NormalizeToBase(clean, CreatureStore.StandardSize);
                var face = CardboardTextures.CreateTinted(Color.HSVToRGB(0.05f + i * 0.17f, 0.55f, 0.95f), 256, i + 2);
                CreatureStore.Add(poly, face, 0.25f, i == 0 ? "Hornet" : i == 1 ? "Pipa" : "Scrapling");
            }
        }

        /// <summary>Una criatura con una sola oreja: su punto más alto queda lejos del centro (para probar el agarre).</summary>
        public static void LopsidedCreature()
        {
            if (CreatureStore.Count > 0) return;
            var shape = new[] { new Vector2(0f, 0f), new Vector2(3f, 0f), new Vector2(3f, 3.2f), new Vector2(2.2f, 2.2f), new Vector2(0f, 2.2f) };
            if (!PolygonUtils.TryClean(new System.Collections.Generic.List<Vector2>(shape), 0.0005f, 1e-4f, out var clean, out _)) return;
            var face = CardboardTextures.CreateTinted(Color.HSVToRGB(0.55f, 0.55f, 0.95f), 256, 3);
            CreatureStore.Add(PolygonUtils.NormalizeToBase(clean, CreatureStore.StandardSize), face, 0.25f, "Oreja");
        }

        /// <summary>Pega el primer accesorio de la bandeja en la criatura (escena de personalizar) y lo deja seleccionado.</summary>
        public static void PlaceAccessory(int count)
        {
            var pc = UnityEngine.Object.FindFirstObjectByType(Type.GetType("CardboardPets.Painting.PaintController"));
            var ed = pc.GetType().GetField("accessories", Any).GetValue(pc);
            for (int i = 0; i < count; i++)
                ed.GetType().GetMethod("AddFromLibrary").Invoke(ed, new object[] { AccessoryStore.Library[i % AccessoryStore.Library.Count] });
        }

        /// <summary>Pega en la criatura el accesorio de la bandeja que tiene ese nombre.</summary>
        public static void PlaceAccessoryNamed(string name)
        {
            var pc = UnityEngine.Object.FindFirstObjectByType(Type.GetType("CardboardPets.Painting.PaintController"));
            var ed = pc.GetType().GetField("accessories", Any).GetValue(pc);
            AccessoryData found = null;
            foreach (var a in AccessoryStore.Library)
                if (a.Name == name) found = a;                       // el más nuevo, si el nombre se repite
            if (found != null) ed.GetType().GetMethod("AddFromLibrary").Invoke(ed, new object[] { found });
        }

        /// <summary>Guarda las criaturas de la mesa como archivos .scrapling (para las capturas de la lista de archivos).</summary>
        public static void SaveFiles(int n)
        {
            for (int i = 0; i < n && i < CreatureStore.Count; i++) CreatureCode.SaveToFile(CreatureStore.All[i]);
        }

        /// <summary>Elige la primera criatura de la mesa (abre su ficha).</summary>
        public static void SelectCreature()
        {
            var tc = UnityEngine.Object.FindFirstObjectByType(Type.GetType("CardboardPets.Table.TableController"));
            var actors = (System.Collections.IList)tc.GetType().GetField("actors", Any).GetValue(tc);
            for (int i = 0; i < 60; i++) foreach (var a in actors) a.GetType().GetMethod("Tick").Invoke(a, new object[] { 0.05f });
            tc.GetType().GetMethod("Select", Any).Invoke(tc, new[] { actors[0] });
        }

        /// <summary>Abre "Editar accesorio" con uno de la bandeja (el más nuevo de ese nombre).</summary>
        public static void EditByName(string name)
        {
            var pc = UnityEngine.Object.FindFirstObjectByType(Type.GetType("CardboardPets.Painting.PaintController"));
            AccessoryData found = null;
            foreach (var a in AccessoryStore.Library)
                if (a.Name == name) found = a;
            if (found != null) pc.GetType().GetMethod("BeginEditAccessory", Any).Invoke(pc, new object[] { found, null });
        }

        /// <summary>Selecciona en la criatura la pieza pegada de ese accesorio.</summary>
        public static void SelectPlacedNamed(string name)
        {
            var pc = UnityEngine.Object.FindFirstObjectByType(Type.GetType("CardboardPets.Painting.PaintController"));
            var ed = pc.GetType().GetField("accessories", Any).GetValue(pc);
            int n = AccessoryStore.Placed.Count;
            for (int i = 0; i < n; i++)
                if (AccessoryStore.Placed[i].Data.Name == name) ed.GetType().GetMethod("DebugSelectAt").Invoke(ed, new object[] { i });
        }

        /// <summary>Duplica el accesorio de la bandeja que tiene ese nombre, como con el botón.</summary>
        public static void DuplicateByName(string name)
        {
            var pc = UnityEngine.Object.FindFirstObjectByType(Type.GetType("CardboardPets.Painting.PaintController"));
            var ed = pc.GetType().GetField("accessories", Any).GetValue(pc);
            foreach (var a in AccessoryStore.Library)
                if (a.Name == name) { ed.GetType().GetMethod("DuplicateInTray", Any).Invoke(ed, new object[] { a }); return; }
        }

        /// <summary>Elige un accesorio de la bandeja (se muestran sus acciones).</summary>
        public static void ChooseTray(int index)
        {
            var pc = UnityEngine.Object.FindFirstObjectByType(Type.GetType("CardboardPets.Painting.PaintController"));
            var ed = pc.GetType().GetField("accessories", Any).GetValue(pc);
            ed.GetType().GetField("trayChoice", Any).SetValue(ed, AccessoryStore.Library[index]);
        }

        /// <summary>Pinta unos trazos de ejemplo sobre la criatura (escena de personalizar).</summary>
        public static void PaintDemo()
        {
            var pc = UnityEngine.Object.FindFirstObjectByType(Type.GetType("CardboardPets.Painting.PaintController"));
            var canvas = pc.GetType().GetField("canvas", Any).GetValue(pc);
            var ct = canvas.GetType();
            ct.GetMethod("BeginStroke").Invoke(canvas, null);
            var stamp = ct.GetMethod("StampSegment");
            stamp.Invoke(canvas, new object[] { new Vector2(300f, 600f), new Vector2(720f, 640f), 60f, new Color(0.88f, 0.18f, 0.16f), 1f, 0.7f, false });
            stamp.Invoke(canvas, new object[] { new Vector2(300f, 420f), new Vector2(720f, 380f), 40f, new Color(0.1f, 0.1f, 0.1f), 1f, 0.7f, false });
            ct.GetMethod("EndStroke").Invoke(canvas, null);
            ct.GetMethod("Apply").Invoke(canvas, new object[] { true });
        }

        /// <summary>Repintar un accesorio que alguna criatura lleva puesto (busca por nombre): deja listo el borrador para la escena de pintura.</summary>
        public static void EditAccessoryByName(string name)
        {
            foreach (var c in CreatureStore.All)
                foreach (var p in c.Accessories)
                    if (p.Data != null && p.Data.Name == name) { AccessoryDraft.BeginEdit(p.Data, p); Debug.Log("[UiShot] editando accesorio " + name); return; }
            Debug.LogWarning("[UiShot] no hay un accesorio llamado " + name);
        }

        /// <summary>Pone la hora "a mano" (y la sala la sigue): para ver el panel de hora con el control deslizante.</summary>
        public static void Manual(float hour)
        {
            CardboardPets.Table.RoomLighting.HourOverride = -1f;
            CardboardPets.Table.RoomLighting.ManualHour = hour;
            CardboardPets.Table.RoomLighting.Mode = CardboardPets.Table.RoomLighting.TimeMode.Manual;
        }

        /// <summary>Vacía la mesa en memoria (sin tocar el disco): sirve para ver el menú con las criaturas de muestra.</summary>
        public static void ClearStore() { CreatureStore.Clear(); }

        /// <summary>Edita una criatura de la mesa (por nombre): deja listo el borrador para la escena de personalizar.</summary>
        public static void EditCreatureByName(string name)
        {
            foreach (var c in CreatureStore.All)
                if (c.Name == name) { EditSession.Begin(c); Debug.Log("[UiShot] editando criatura " + name); return; }
            Debug.LogWarning("[UiShot] no hay una criatura llamada " + name);
        }

        /// <summary>Pinta un trazo gris sobre lo ya pintado y registra cómo quedan los píxeles a lo largo del trazo.</summary>
        public static void PaintGrayAcross()
        {
            var pc = UnityEngine.Object.FindFirstObjectByType(Type.GetType("CardboardPets.Painting.PaintController"));
            var canvas = pc.GetType().GetField("canvas", Any).GetValue(pc);
            var ct = canvas.GetType();
            ct.GetMethod("BeginStroke").Invoke(canvas, null);
            ct.GetMethod("StampSegment").Invoke(canvas, new object[] { new Vector2(105f, 300f), new Vector2(105f, 800f), 28f, new Color(0.6f, 0.6f, 0.6f), 1f, 0.7f, false });
            ct.GetMethod("EndStroke").Invoke(canvas, null);
            ct.GetMethod("Apply").Invoke(canvas, new object[] { true });
            for (int x = 50; x <= 170; x += 6)
            {
                var lay = (Color32)ct.GetMethod("PixelAt").Invoke(canvas, new object[] { x, 550 });
                var fin = (Color32)ct.GetMethod("FinalAt").Invoke(canvas, new object[] { x, 550 });
                Debug.Log($"[UiShot] x={x} capa=({lay.r},{lay.g},{lay.b},{lay.a}) final=({fin.r},{fin.g},{fin.b})");
            }
        }

        /// <summary>Pinta trazos de ejemplo sobre una decoración, por el camino del pincel (así se ve el espejo).</summary>
        public static void PaintDecorationDemo()
        {
            var pc = UnityEngine.Object.FindFirstObjectByType(Type.GetType("CardboardPets.Painting.PaintController"));
            var canvas = pc.GetType().GetField("canvas", Any).GetValue(pc);
            var wheel = pc.GetType().GetField("wheel", Any).GetValue(pc);
            var stamp = pc.GetType().GetMethod("DoStamp", Any);
            var strokes = new[]
            {
                (new Color(0.16f, 0.50f, 0.24f), new Vector2(230f, 330f), new Vector2(512f, 250f)),
                (new Color(0.85f, 0.16f, 0.14f), new Vector2(300f, 520f), new Vector2(420f, 500f)),
                (new Color(0.97f, 0.80f, 0.20f), new Vector2(360f, 700f), new Vector2(362f, 702f)),
            };
            foreach (var (color, from, to) in strokes)
            {
                wheel.GetType().GetMethod("SetColor").Invoke(wheel, new object[] { color });
                canvas.GetType().GetMethod("BeginStroke").Invoke(canvas, null);
                stamp.Invoke(pc, new object[] { from, to });
                canvas.GetType().GetMethod("EndStroke").Invoke(canvas, null);
            }
            canvas.GetType().GetMethod("Apply").Invoke(canvas, new object[] { true });
        }

        public static void ShowConfirm() =>
            UiKit.Confirm("Borrar a «Hornet»", "Se va al cesto y no se puede recuperar.", "Borrar", () => { });

        public static void Toasts()
        {
            UiKit.Toast("Guardado");
            UiKit.Toast("«Corazón» agregado");
        }
    }
}
