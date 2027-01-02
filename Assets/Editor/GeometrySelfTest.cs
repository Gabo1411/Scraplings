using System.Collections.Generic;
using System.IO;
using System.Text;
using CardboardPets.Core;
using CardboardPets.Painting;
using CardboardPets.Table;
using UnityEditor;
using UnityEngine;

namespace CardboardPets.EditorTools
{
    /// <summary>Pruebas rápidas de la geometría (limpieza, triangulación, extrusión). Menú o -executeMethod.</summary>
    public static class GeometrySelfTest
    {
        [MenuItem("CardboardPets/Run Geometry Self Test")]
        public static void Run()
        {
            var sb = new StringBuilder("[SelfTest]\n");
            int fails = 0;

            void Check(string name, bool ok, string detail = "")
            {
                if (!ok) fails++;
                sb.AppendLine($"  {(ok ? "OK  " : "FAIL")} {name} {detail}");
            }

            // 1) Formas de prueba: limpieza + triangulación + área + malla
            var shapes = new Dictionary<string, List<Vector2>>
            {
                ["cuadrado"] = new List<Vector2> { new(0, 0), new(1, 0), new(1, 1), new(0, 1) },
                ["L"] = new List<Vector2> { new(0, 0), new(2, 0), new(2, .7f), new(.7f, .7f), new(.7f, 2), new(0, 2) },
                ["horario (invertido)"] = new List<Vector2> { new(0, 0), new(0, 1), new(1, 1), new(1, 0) },
                ["estrella"] = Star(),
                ["blob ruidoso"] = Noisy(200, 1234),
                ["blob ruidoso 2"] = Noisy(400, 99),
            };
            foreach (var kv in shapes)
            {
                bool ok = PolygonUtils.TryClean(kv.Value, 0.0005f, 1e-4f, out var poly, out string err);
                Check($"limpiar {kv.Key}", ok, err);
                if (!ok) continue;

                int[] tris = PolygonUtils.Triangulate(poly);
                float triArea = 0f;
                for (int i = 0; i < tris.Length; i += 3)
                    triArea += Mathf.Abs(PolygonUtils.Cross(poly[tris[i + 1]] - poly[tris[i]], poly[tris[i + 2]] - poly[tris[i]])) * 0.5f;
                float polyArea = Mathf.Abs(PolygonUtils.SignedArea(poly));
                Check($"triangular {kv.Key}",
                      tris.Length == (poly.Count - 2) * 3 && Mathf.Abs(triArea - polyArea) < polyArea * 1e-3f,
                      $"(n={poly.Count}, tris={tris.Length / 3}, área tris={triArea:0.0000} vs poly={polyArea:0.0000})");

                var mesh = CardboardMeshBuilder.Build(poly, 0.1f);
                bool meshOk = mesh.vertexCount == poly.Count * 6 &&
                              (mesh.GetIndexCount(0) + mesh.GetIndexCount(1) + mesh.GetIndexCount(2)) == (uint)(tris.Length * 2 + poly.Count * 6)
                              && mesh.GetIndexCount(0) == mesh.GetIndexCount(2);
                Check($"malla {kv.Key}", meshOk, $"(v={mesh.vertexCount})");
                Object.DestroyImmediate(mesh);
            }

            // 2) Autointersección: ocho (corbata) debe quedar simple
            var bow = new List<Vector2> { new(0, 0), new(2, 2), new(2, 0), new(0, 2) };
            Check("corbata detectada como no simple", !PolygonUtils.IsSimple(bow));
            bool bowOk = PolygonUtils.TryClean(bow, 0.0005f, 1e-4f, out var bowClean, out string bowErr);
            Check("corbata limpiada a polígono simple", bowOk && PolygonUtils.IsSimple(bowClean), bowErr);

            // 3) Sobrecorte: círculo recorrido 1.3 vueltas con ruido => no debe perder el cuerpo
            var over = new List<Vector2>();
            for (int i = 0; i <= 260; i++)
            {
                float a = i / 200f * Mathf.PI * 2f;
                float r = 2f + 0.03f * Mathf.Sin(i * 0.7f);
                over.Add(new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * r);
            }
            bool overOk = PolygonUtils.TryClean(over, 0.03f, 0.3f, out var overClean, out string overErr);
            float overArea = overOk ? Mathf.Abs(PolygonUtils.SignedArea(overClean)) : 0f;
            Check("sobrecorte conserva el cuerpo", overOk && overArea > Mathf.PI * 4f * 0.85f,
                  $"(área={overArea:0.00} esperada≈{Mathf.PI * 4f:0.00}, {overErr})");

            // 4) Casos inválidos
            Check("rechaza 2 puntos", !PolygonUtils.TryClean(new List<Vector2> { new(0, 0), new(1, 1) }, 0.03f, 0.3f, out _, out _));
            Check("rechaza área mínima", !PolygonUtils.TryClean(new List<Vector2> { new(0, 0), new(.1f, 0), new(.1f, .1f) }, 0.001f, 0.3f, out _, out _));

            // 4b) Formas predeterminadas del taller, remuestreo y distancia al polígono
            for (int i = 1; i < SampleShapes.Names.Length; i++)
            {
                var raw = SampleShapes.Get(i);
                bool ok = PolygonUtils.TryClean(raw, 0.0005f, 1e-4f, out var clean, out string err);
                bool tri = ok && PolygonUtils.Triangulate(clean).Length == (clean.Count - 2) * 3;
                Check($"forma predeterminada '{SampleShapes.Names[i]}'", ok && tri, err);
                if (!ok) continue;
                var dense = PolygonUtils.Resample(clean, 0.06f * PolygonUtils.Bounds(clean).width / 2f);
                Check($"remuestreo '{SampleShapes.Names[i]}' conserva el área",
                      Mathf.Abs(Mathf.Abs(PolygonUtils.SignedArea(dense)) - Mathf.Abs(PolygonUtils.SignedArea(clean))) < 1e-3f);
            }
            {
                var sq = new List<Vector2> { new(0, 0), new(2, 0), new(2, 2), new(0, 2) };
                Check("distancia: dentro = 0", PolygonUtils.DistanceToPolygon(sq, new Vector2(1, 1)) == 0f);
                Check("distancia: fuera", Mathf.Abs(PolygonUtils.DistanceToPolygon(sq, new Vector2(3, 1)) - 1f) < 1e-4f);
                Check("distancia: esquina", Mathf.Abs(PolygonUtils.DistanceToPolygon(sq, new Vector2(3, 3)) - Mathf.Sqrt(2f)) < 1e-4f);
            }

            // 5) Motor de pintura
            {
                const int N = 128;
                var basePx = new Color32[N * N];
                for (int i = 0; i < basePx.Length; i++) basePx[i] = new Color32(194, 148, 94, 255);
                var cv = new CardboardPets.Painting.PaintCanvas(N, basePx);
                var red = new Color(0.9f, 0.1f, 0.1f);

                cv.BeginStroke();
                cv.Stamp(64, 64, 20, red, 1f, 1f, false);
                cv.EndStroke();
                Check("pintura: centro pintado", cv.PixelAt(64, 64).a == 255 && cv.PixelAt(64, 64).r > 200);
                Check("pintura: lejos intacto", cv.PixelAt(5, 5).a == 0 && cv.FinalAt(5, 5).r == 194);

                cv.BeginStroke();
                cv.Stamp(100, 100, 10, red, 0.5f, 1f, false);
                cv.Stamp(100, 100, 10, red, 0.5f, 1f, false);
                cv.Stamp(101, 100, 10, red, 0.5f, 1f, false);
                cv.EndStroke();
                int a = cv.PixelAt(100, 100).a;
                Check("pintura: opacidad no se acumula en un trazo", a >= 120 && a <= 135, $"(alfa={a})");

                cv.BeginStroke();
                cv.Stamp(64, 64, 8, Color.white, 1f, 1f, true);
                cv.EndStroke();
                Check("borrador quita pintura", cv.PixelAt(64, 64).a == 0 && cv.PixelAt(64 + 15, 64).a == 255);

                Check("deshacer", cv.Undo() && cv.PixelAt(64, 64).a == 255);
                Check("rehacer", cv.Redo() && cv.PixelAt(64, 64).a == 0);

                cv.FillAll(red, 1f, false);
                Check("rellenar todo", cv.PixelAt(0, 0).a == 255 && cv.PixelAt(N - 1, N - 1).a == 255);
                cv.FillAll(red, 1f, true);
                Check("borrar todo", cv.PixelAt(0, 0).a == 0);
                for (int i = 0; i < 20; i++) cv.FillAll(red, 1f, false);
                int undos = 0; while (cv.Undo()) undos++;
                Check("historial acotado", undos == CardboardPets.Painting.PaintCanvas.MaxHistory, $"(undos={undos})");
                Object.DestroyImmediate(cv.Texture);

                // Rueda de color: conversión HSV <-> RGB estable
                var wheel = new CardboardPets.Painting.ColorWheel();
                var teal = new Color(0.10f, 0.65f, 0.65f);
                wheel.SetColor(teal);
                var back = wheel.Color;
                Check("rueda de color: ida y vuelta", Mathf.Abs(back.r - teal.r) < 0.01f && Mathf.Abs(back.g - teal.g) < 0.01f && Mathf.Abs(back.b - teal.b) < 0.01f);
                wheel.Destroy();
            }

            // 6) Animación de salto
            {
                bool continuous = true, inRange = true;
                float prev = HopAnimation.Squash(0f);
                for (int i = 1; i <= 1000; i++)
                {
                    float p = i / 1000f;
                    float sq = HopAnimation.Squash(p);
                    if (Mathf.Abs(sq - prev) > 0.02f) continuous = false;
                    if (sq < 0.78f || sq > 1.15f) inRange = false;
                    prev = sq;
                }
                Check("salto: squash continuo", continuous);
                Check("salto: squash acotado", inRange);
                Check("salto: empieza y termina en el suelo",
                      HopAnimation.Height(0f, 1f) == 0f && HopAnimation.Height(1f, 1f) == 0f);
                float mid = (HopAnimation.Anticipation + (1f - HopAnimation.Landing)) * 0.5f;
                Check("salto: la cima alcanza la altura máxima", Mathf.Abs(HopAnimation.Height(mid, 2f) - 2f) < 1e-3f);
                Check("salto: el tambaleo empieza y termina en 0",
                      Mathf.Abs(HopAnimation.RollShape(0f)) < 1e-5f && Mathf.Abs(HopAnimation.RollShape(1f)) < 1e-5f);
                Check("salto: easeOutBack llega a 1", Mathf.Abs(HopAnimation.EaseOutBack(1f) - 1f) < 1e-5f);
            }

            // 6b) Personalidades
            {
                bool complete = Personalities.All.Length == 8;
                var names = new HashSet<string>();
                foreach (var p in Personalities.All)
                    complete &= Personalities.Of(p).Kind == p && names.Add(Personalities.NameOf(p)) && Personalities.Of(p).Habits.Length > 10;
                Check("personalidad: ocho, cada una con su nombre y sus costumbres", complete);

                Personality Of(int shape) => Personalities.Suggest(SampleShapes.Get(shape));
                void Suggests(string name, int shape, Personality one, Personality other)
                {
                    var got = Of(shape);
                    var t = SilhouetteTraits.Measure(SampleShapes.Get(shape));
                    Check("personalidad sugerida: " + name, got == one || got == other, $"({Personalities.NameOf(got)}; puntas={t.Tips}, redondez={t.Roundness:0.00})");
                }
                Suggests("una estrella, traviesa o gruñona", 1, Personality.Mischievous, Personality.Grumpy);
                var triangle = Personalities.Suggest(new List<Vector2> { new(-1, 0), new(1, 0), new(0, 1.7f) });
                Check("personalidad sugerida: un triángulo, juguetona o tímida", triangle == Personality.Playful || triangle == Personality.Shy, Personalities.NameOf(triangle));
                Suggests("un círculo, tranquila o dormilona", 5, Personality.Calm, Personality.Sleepy);
                var square = Personalities.Suggest(new List<Vector2> { new(-1, -1), new(1, -1), new(1, 1), new(-1, 1) });
                Check("personalidad sugerida: un cuadrado, cariñosa o curiosa", square == Personality.Affectionate || square == Personality.Curious, Personalities.NameOf(square));
                Check("personalidad: la misma forma recibe siempre la misma", Of(3) == Of(3));

                // Con formas variadas salen las ocho.
                var seen = new HashSet<Personality>();
                for (int i = 1; i < SampleShapes.Names.Length; i++)
                    for (int k = 0; k < 12; k++)
                    {
                        var shape = SampleShapes.Get(i);
                        for (int v = 0; v < shape.Count; v++) shape[v] = new Vector2(shape[v].x * (1f + 0.013f * k), shape[v].y);
                        seen.Add(Personalities.Suggest(shape));
                    }
                Check("personalidad: entre formas distintas salen las ocho", seen.Count == 8, $"({seen.Count})");
                Check("personalidad: la elegida manda sobre la forma", Personalities.Resolve(Personality.Shy, SampleShapes.Get(1)) == Personality.Shy);
                Check("personalidad: un número desconocido vale como sin elegir", Personalities.Resolve((Personality)99, SampleShapes.Get(5)) == Of(5));

                // En la mesa: la personalidad cambia cómo salta, huye, se asusta y duerme siestas.
                var sq = new List<Vector2> { new(-1, 0), new(1, 0), new(1, 2), new(-1, 2) };
                var ctx = new FakeTable { mat = new Rect(-5f, -3f, 10f, 6f) };
                var plain = CardboardTextures.LitMaterial(null);
                CreatureStore.Clear();
                CreatureActor Make(Personality p)
                {
                    var data = CreatureStore.Add(PolygonUtils.NormalizeToBase(sq, CreatureStore.StandardSize), null, 0.25f);
                    data.Personality = p;
                    var actor = new GameObject("P" + p).AddComponent<CreatureActor>();
                    actor.Init(data, ctx, plain, plain, 0.5f);
                    actor.SpawnAt(Vector2.zero, false);
                    return actor;
                }
                float Highest(CreatureActor actor)
                {
                    float top = 0f;
                    for (int i = 0; i < 3000; i++) { actor.Tick(1f / 60f); top = Mathf.Max(top, actor.Lift); }
                    return top;
                }
                var calm = Make(Personality.Calm); var playful = Make(Personality.Playful);
                float low = Highest(calm), high = Highest(playful);
                Check("personalidad: la juguetona salta mucho más alto que la tranquila", high > low * 1.7f, $"({high:0.00} contra {low:0.00})");

                var shy = Make(Personality.Shy);
                shy.Flee(new Vector2(0.8f, 0f));
                for (int i = 0; i < 90; i++) shy.Tick(1f / 60f);
                Check("personalidad: la tímida se aparta", shy.Ground.x < -0.8f, $"(x={shy.Ground.x:0.00})");
                shy.Grab(1.4f);
                Check("personalidad: a la tímida la asusta que la levanten", shy.IsStartled);
                calm.Grab(1.4f);
                Check("personalidad: a la tranquila, no", !calm.IsStartled);

                var sleepy = Make(Personality.Sleepy);
                for (int i = 0; i < 5; i++) sleepy.Tick(0.02f);
                sleepy.Nap(0.5f);
                Check("siesta: se duerme y queda anotada como siesta", sleepy.Asleep && sleepy.Napping);
                for (int i = 0; i < 40; i++) sleepy.Tick(0.02f);
                Check("siesta: despierta sola al terminar", !sleepy.Asleep && !sleepy.Napping);
                foreach (var actor in new[] { calm, playful, shy, sleepy }) Object.DestroyImmediate(actor.gameObject);
                CreatureStore.Clear();

                // La personalidad viaja en el archivo .scrapling y los archivos anteriores siguen abriendo.
                var src = new CreatureData { Name = "Carácter", Polygon = sq.ToArray(), Personality = Personality.Grumpy };
                var bytes = CreatureCode.EncodeBytes(src);
                Check("archivo: conserva la personalidad",
                      CreatureCode.TryDecodeBytes(bytes, out var back, out _) && back.Personality == Personality.Grumpy);
                var raw = new System.IO.MemoryStream();
                using (var gz = new System.IO.Compression.GZipStream(new System.IO.MemoryStream(bytes), System.IO.Compression.CompressionMode.Decompress))
                    gz.CopyTo(raw);
                var old = raw.ToArray();
                System.Array.Resize(ref old, old.Length - 1);          // como se escribía antes: versión 3 y sin el último byte
                old[0] = 3;
                var packed = new System.IO.MemoryStream();
                using (var gz = new System.IO.Compression.GZipStream(packed, System.IO.Compression.CompressionLevel.Optimal, true))
                    gz.Write(old, 0, old.Length);
                Check("archivo: uno de la versión anterior abre, sin personalidad elegida",
                      CreatureCode.TryDecodeBytes(packed.ToArray(), out var before, out string why) && before.Personality == Personality.None, why ?? "");

                // Y en la partida guardada.
                string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "cp_personality_test");
                CreatureStore.Add(sq, null, 0.25f).Personality = Personality.Mischievous;
                SaveSystem.SaveTo(dir);
                CreatureStore.Clear();
                SaveSystem.LoadFrom(dir);
                Check("guardado: conserva la personalidad", CreatureStore.Count == 1 && CreatureStore.All[0].Personality == Personality.Mischievous);
                System.IO.Directory.Delete(dir, true);
                CreatureStore.Clear();
                Object.DestroyImmediate(plain);
            }

            // 7) Colección y simulación de una criatura en la mesa (sin escena)
            {
                CreatureStore.Clear();
                var sq = new List<Vector2> { new(-1, 0), new(1, 0), new(1, 2), new(-1, 2) };
                var data = CreatureStore.Add(PolygonUtils.NormalizeToBase(sq, CreatureStore.StandardSize), null, 0.25f);
                Check("colección: agrega", CreatureStore.Count == 1 && !data.HasPosition);

                var ctx = new FakeTable { mat = new Rect(-5f, -3f, 10f, 6f) };
                var go = new GameObject("TestCreature");
                var actor = go.AddComponent<CreatureActor>();
                var plain = CardboardTextures.LitMaterial(null);
                actor.Init(data, ctx, plain, plain, 0.5f);
                actor.SpawnAt(Vector2.zero, true);

                bool finite = true, inside = true;
                float path = 0f, maxLift = 0f;
                Vector2 last = actor.Ground;
                for (int i = 0; i < 6000; i++)
                {
                    actor.Tick(1f / 60f);
                    if (!float.IsFinite(actor.Ground.x) || !float.IsFinite(actor.Ground.y) || !float.IsFinite(actor.Lift)) finite = false;
                    if (!ctx.mat.Contains(actor.Ground)) inside = false;
                    path += Vector2.Distance(actor.Ground, last);
                    last = actor.Ground;
                    maxLift = Mathf.Max(maxLift, actor.Lift);
                }
                Check("criatura: valores finitos", finite);
                Check("criatura: se queda dentro del tapete", inside);
                Check("criatura: deambula", path > 10f, $"(recorrido={path:0.0})");
                Check("criatura: salta", maxLift > 0.1f, $"(altura máx={maxLift:0.00})");

                // Agarrar, mover y soltar: debe volver al suelo y quedar quieta/idle
                actor.Grab(1.4f);
                actor.SetHeldTarget(new Vector2(2f, 1f));
                for (int i = 0; i < 120; i++) actor.Tick(1f / 60f);
                Check("criatura: levantada", actor.Lift > 1.2f && Vector2.Distance(actor.Ground, new Vector2(2f, 1f)) < 0.1f,
                      $"(lift={actor.Lift:0.00})");
                actor.Drop();
                // Se detiene en cuanto aterriza (después puede empezar otro salto al azar).
                for (int i = 0; i < 240 && actor.CurrentMode == CreatureActor.Mode.Falling; i++) actor.Tick(1f / 60f);
                Check("criatura: cae y se asienta", actor.Lift < 0.01f && actor.CurrentMode == CreatureActor.Mode.Idle,
                      $"(modo={actor.CurrentMode}, lift={actor.Lift:0.000})");

                // Nombre: aparece con transición al pasar el cursor y se desvanece al salir
                actor.Hovered = true;
                for (int i = 0; i < 6; i++) actor.Tick(1f / 60f);
                float mid = actor.NameAlpha;
                for (int i = 0; i < 60; i++) actor.Tick(1f / 60f);
                Check("criatura: nombre aparece suave", mid > 0f && mid < 0.5f && actor.NameAlpha > 0.99f, $"(a los 0.1 s={mid:0.00})");
                actor.Hovered = false;
                for (int i = 0; i < 60; i++) actor.Tick(1f / 60f);
                Check("criatura: nombre se desvanece", actor.NameAlpha < 0.01f);

                // La cima de un rectángulo de 3 de alto, a escala 0.5, está a 1.5
                Check("criatura: altura del punto más alto", Mathf.Abs(actor.TopHeight - 1.5f) < 1e-3f, $"({actor.TopHeight:0.00})");

                // Accesorios: se crean como hijos de la criatura
                var heart = AccessoryStore.Add(Star(), "Test");
                var withAcc = CreatureStore.Add(PolygonUtils.NormalizeToBase(sq, CreatureStore.StandardSize), null, 0.25f);
                withAcc.Accessories.Add(new PlacedAccessory { Data = heart, Position = new Vector3(0f, 1f, -0.2f) });
                var go2 = new GameObject("TestCreature2");
                var actor2 = go2.AddComponent<CreatureActor>();
                actor2.Init(withAcc, ctx, plain, plain, 0.5f);
                Check("accesorios: se pegan a la criatura", go2.GetComponentInChildren<AccessoryInstance>() != null);
                Object.DestroyImmediate(go2);

                Object.DestroyImmediate(go);
                Object.DestroyImmediate(plain);
                CreatureStore.Clear();
            }

            // 8) Accesorios y gizmos (matemática)
            {
                var data = AccessoryStore.Add(new List<Vector2> { new(10, 4), new(14, 4), new(14, 6), new(10, 6) }, "Caja");
                Rect bb = PolygonUtils.Bounds(data.Polygon);
                Check("accesorios: se normalizan (centro 0, dimensión mayor 1)",
                      Mathf.Abs(bb.center.x) < 1e-4f && Mathf.Abs(bb.center.y) < 1e-4f && Mathf.Abs(Mathf.Max(bb.width, bb.height) - 1f) < 1e-4f);
                Check("accesorios: nombre y biblioteca", data.Name == "Caja" && AccessoryStore.Library.Count >= 1);

                var ray = new Ray(new Vector3(2f, 0f, -5f), Vector3.forward);
                float t = TransformGizmo.RayAxisParam(ray, Vector3.zero, Vector3.right);
                Check("gizmo: punto de la recta más cercano al rayo", Mathf.Abs(t - 2f) < 1e-4f, $"(t={t})");
                Check("gizmo: recta paralela al rayo no se mueve",
                      float.IsNaN(TransformGizmo.RayAxisParam(ray, Vector3.zero, Vector3.forward)));
                Check("gizmo: rayo contra plano", TransformGizmo.RayPlane(ray, Vector3.zero, Vector3.forward, out var hit)
                                                  && Vector3.Distance(hit, new Vector3(2f, 0f, 0f)) < 1e-4f);
                Check("gizmo: distancia a segmento",
                      Mathf.Abs(TransformGizmo.DistToSegment(new Vector2(1f, 1f), Vector2.zero, new Vector2(2f, 0f)) - 1f) < 1e-4f &&
                      Mathf.Abs(TransformGizmo.DistToSegment(new Vector2(-1f, 0f), Vector2.zero, new Vector2(2f, 0f)) - 1f) < 1e-4f);

                // Arrastrar una flecha de mover cambia la posición solo a lo largo del eje (sin escena: cámara real)
                var camGo = new GameObject("TestCam");
                var cam = camGo.AddComponent<Camera>();
                cam.transform.position = new Vector3(0f, 0f, -10f);
                cam.transform.rotation = Quaternion.identity;
                var target = new GameObject("GizmoTarget").transform;
                var gizmo = new TransformGizmo(null) { target = target };
                Vector2 c0 = cam.WorldToScreenPoint(Vector3.zero);
                float px = cam.WorldToScreenPoint(Vector3.right).x - c0.x;
                Vector2 start = c0 + new Vector2(px * 0.5f, 0f);       // sobre la flecha roja (eje X)
                gizmo.Tick(cam, start, true, true, false, true);
                gizmo.Tick(cam, start + new Vector2(px * 0.5f, 40f), false, true, false, true);   // arrastra en X y algo en Y
                gizmo.Tick(cam, start, false, false, true, true);
                Check("gizmo: mover por el eje X", target.position.x > 0.3f && Mathf.Abs(target.position.y) < 1e-3f, $"({target.position})");
                gizmo.Dispose();

                Check("gizmo: punto dentro de un cuadrilátero",
                      TransformGizmo.InQuad(new Vector2(1f, 1f), Vector2.zero, new Vector2(2f, 0f), new Vector2(2f, 2f), new Vector2(0f, 2f)) &&
                      !TransformGizmo.InQuad(new Vector2(3f, 1f), Vector2.zero, new Vector2(2f, 0f), new Vector2(2f, 2f), new Vector2(0f, 2f)));

                // Accesorio en curso (recorte -> extrusión -> pintura) y bandeja
                AccessoryDraft.Clear();
                Check("accesorio en curso: inactivo al inicio", !AccessoryDraft.Active && !ActiveWork.IsAccessory);
                AccessoryDraft.Begin(new List<Vector2> { new(0, 0), new(2, 0), new(2, 2), new(0, 2) });
                Check("accesorio en curso: ActiveWork usa el accesorio", ActiveWork.IsAccessory && ActiveWork.HasShape && ActiveWork.Shape.Count == 4);
                var layer = new Color32[4];
                var paintTex = new Texture2D(2, 2);
                AccessoryDraft.SavePaint(layer, 2, paintTex);
                Check("accesorio en curso: guarda la pintura", ActiveWork.HasPaint && ActiveWork.PaintSize == 2);
                AccessoryDraft.Begin(new List<Vector2> { new(0, 0), new(2, 0), new(2, 2), new(0, 2) });
                Check("accesorio en curso: misma forma conserva la pintura", ActiveWork.HasPaint);
                AccessoryDraft.Begin(new List<Vector2> { new(0, 0), new(3, 0), new(3, 3), new(0, 3) });
                Check("accesorio en curso: seguir recortando conserva la pintura", ActiveWork.HasPaint);
                AccessoryDraft.Clear();
                Check("accesorio en curso: empezar de nuevo la descarta", !ActiveWork.HasPaint);
                Object.DestroyImmediate(paintTex);

                var painted = AccessoryStore.Add(Star(), "Pintada", CardboardTextures.CreateTinted(Color.red, 64, 1));
                Check("accesorios: tienen miniatura y pintura", painted.Thumb != null && painted.Face != null && painted.Thumb.width == 64);
                Check("accesorios: el material usa la pintura", AccessoryView.FaceFor(painted).mainTexture == painted.Face);
                Object.DestroyImmediate(target.gameObject);
                Object.DestroyImmediate(camGo);
                AccessoryStore.ClearPlaced();
            }

            // 8b) Corte sobre rieles: el progreso se mide sobre el contorno y no salta a tramos cercanos
            {
                var square = new ContourPath(new List<Vector2> { new(0, 0), new(2, 0), new(2, 2), new(0, 2) });
                Check("corte: longitud del contorno cerrado", Mathf.Abs(square.Length - 8f) < 1e-4f);
                Check("corte: punto a una distancia de arco", Vector2.Distance(square.PointAt(3f), new Vector2(2f, 1f)) < 1e-4f &&
                                                              Vector2.Distance(square.PointAt(5f), new Vector2(1f, 2f)) < 1e-4f &&
                                                              Vector2.Distance(square.PointAt(8f), Vector2.zero) < 1e-4f);

                // Un lazo cuyo final queda pegado al inicio (el caso que antes cerraba "en corto").
                var loop = new List<Vector2>();
                for (float x = 0f; x <= 4f; x += 0.05f) loop.Add(new Vector2(x, 0f));
                for (float y = 0.05f; y <= 3f; y += 0.05f) loop.Add(new Vector2(4f, y));
                for (float x = 3.95f; x >= 0f; x -= 0.05f) loop.Add(new Vector2(x, 3f));
                for (float y = 2.95f; y >= 0.12f; y -= 0.05f) loop.Add(new Vector2(0.03f, y));   // termina a 0.12 del inicio
                var path = new ContourPath(loop);
                float sCut = 0f; bool monotonic = true; float maxJump = 0f;
                foreach (var m in loop)
                {
                    float sProj = path.ProjectInWindow(m, sCut, 0.7f, 3.0f, out _);
                    maxJump = Mathf.Max(maxJump, sProj - sCut);
                    if (sProj < sCut - 0.75f) monotonic = false;
                    sCut = Mathf.Max(sCut, sProj);
                }
                Check("corte: sigue el contorno de principio a fin sin saltos", monotonic && maxJump < 0.6f && sCut > path.Length - 0.3f,
                      $"(recorrió {sCut:0.00} de {path.Length:0.00}, salto máx {maxJump:0.00})");

                // Con la hoja recién empezada (cerca del inicio), un mouse que roza el final del trazo NO debe saltar allí.
                var nearEnd = new Vector2(0.03f, 0.2f);
                float globalS = path.ProjectInWindow(nearEnd, 0.5f, 1000f, 1000f, out _);
                float windowS = path.ProjectInWindow(nearEnd, 0.5f, 0.7f, 3.0f, out _);
                Check("corte: la ventana evita saltar del inicio al final del trazo", globalS > path.Length - 1f && windowS < 4f,
                      $"(sin ventana s={globalS:0.00}; con ventana s={windowS:0.00})");
            }

            // 8c) La hoja sigue la línea en los dos sentidos, sin quedarse trabada ni "volverse loca"
            {
                var cutShapes = new List<(string name, List<Vector2> pts)>();
                for (int i = 1; i < SampleShapes.Names.Length; i++)
                {
                    if (!PolygonUtils.TryClean(SampleShapes.Get(i), 0.0005f, 1e-4f, out var clean, out _)) continue;
                    Rect bb = PolygonUtils.Bounds(clean);
                    float k = 6.5f / Mathf.Max(bb.width, bb.height);
                    var scaled = new List<Vector2>();
                    foreach (var q in clean) scaled.Add((q - bb.center) * k);
                    cutShapes.Add((SampleShapes.Names[i], PolygonUtils.Resample(scaled, 0.06f)));
                }
                // Un trazo a mano alzada: círculo ondulado cuyo final queda cerca (0,3) del inicio.
                var free = new List<Vector2>();
                var rng = new System.Random(5);
                for (float an = 0f; an < Mathf.PI * 2f - 0.12f; an += 0.025f)
                {
                    float rad = 2.6f + 0.25f * Mathf.Sin(an * 5f) + (float)(rng.NextDouble() - 0.5) * 0.04f;
                    free.Add(new Vector2(Mathf.Cos(an) * rad, Mathf.Sin(an) * rad));
                }
                cutShapes.Add(("A mano alzada (final cerca del inicio)", free));

                int bad = 0; string firstBad = "";
                var allBad = new List<string>();
                foreach (var (name, pts) in cutShapes)
                    foreach (int dir in new[] { 1, -1 })
                        foreach (float speed in new[] { 6f, 25f, 60f })
                            foreach (float side in new[] { 0f, 0.2f, -0.2f })
                            {
                                string r = SimulateCut(pts, dir, speed, side, out bool ok);
                                if (!ok) { bad++; if (firstBad == "") firstBad = $"{name} sentido {dir} vel {speed} desvío {side}: {r}"; allBad.Add($"{name}|{dir}|{speed}|{side}: {r}"); }
                            }
                Check("corte: sigue la línea en ambos sentidos, a distintas velocidades y desvíos, sin saltos ni trabarse",
                      bad == 0, bad == 0 ? $"({cutShapes.Count} formas)" : $"({bad} fallos; primero: {firstBad})");
                foreach (var line in allBad) sb.AppendLine("      · " + line);

                // Con asistencia 100% la hoja va exactamente sobre la línea, aunque el mouse se desvíe, tiemble o corte esquinas.
                {
                    float worst = 0f;
                    foreach (var (name, pts) in cutShapes)
                    {
                        var pathT = new ContourPath(pts);
                        var fo = new CutFollower(pts);
                        var rn = new System.Random(3);
                        fo.Begin(pts[0]);
                        float sm = 0f;
                        for (int i = 0; i < 2000 && fo.Remaining > 0.2f; i++)
                        {
                            sm = Mathf.Min(pathT.Length, sm + 25f / 60f);
                            Vector2 m = pathT.PointAt(sm) + new Vector2((float)(rn.NextDouble() - 0.5), (float)(rn.NextDouble() - 0.5)) * 0.5f;
                            fo.Step(m, 1f, 1f / 60f, 25f);
                            if (fo.Direction != 0)
                            {
                                PolygonUtils.ClosestPointOnClosed(pts, fo.Blade, out float dd);
                                worst = Mathf.Max(worst, dd);
                            }
                        }
                    }
                    Check("corte: con asistencia 100% la hoja queda sobre la línea", worst < 0.02f, $"(desvío máx {worst:0.000})");
                }

                // Si el mouse se aleja mucho de la línea, la hoja no corre por su cuenta.
                var square2 = new List<Vector2>();
                for (float x = -3f; x <= 3f; x += 0.06f) square2.Add(new Vector2(x, -3f));
                for (float y = -2.94f; y <= 3f; y += 0.06f) square2.Add(new Vector2(3f, y));
                for (float x = 2.94f; x >= -3f; x -= 0.06f) square2.Add(new Vector2(x, 3f));
                for (float y = 2.94f; y > -3f; y -= 0.06f) square2.Add(new Vector2(-3f, y));
                var f2 = new CutFollower(square2);
                f2.Begin(new Vector2(-3f, -3f));
                for (int i = 0; i < 60; i++) f2.Step(new Vector2(-3f + i * 0.05f, -3f), 0.65f, 1f / 60f, 25f);
                float before = f2.Param;
                for (int i = 0; i < 120; i++) f2.Step(new Vector2(0f, 9f), 0.65f, 1f / 60f, 25f);      // mouse lejos de la línea
                Check("corte: con el mouse lejos de la línea no avanza por su cuenta", f2.Param - before < 0.3f, $"(avanzó {f2.Param - before:0.00})");
            }

            // 8d) Editar una criatura de la mesa
            {
                string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "cardboardpets_edit_" + System.Guid.NewGuid().ToString("N"));
                var sq = new List<Vector2> { new(-1, 0), new(1, 0), new(1, 2), new(-1, 2) };
                var poly = PolygonUtils.NormalizeToBase(sq, CreatureStore.StandardSize);
                CreatureStore.Restore(new List<CreatureData>());
                AccessoryStore.Restore(new List<AccessoryData>());
                ShapeStore.Clear();

                var acc = AccessoryStore.Add(Star(), "Estrella", CardboardTextures.CreateTinted(Color.green, 64, 2), 0.09f);
                var cre = CreatureStore.Add(poly, CardboardTextures.CreateTinted(Color.magenta, 64, 3), 0.25f, "Bobi");
                cre.HasPosition = true;
                cre.Position = new Vector3(2f, 0f, 1f);
                const int N = 16;
                cre.PaintLayer = new Color32[N * N];
                for (int i = 0; i < cre.PaintLayer.Length; i++) cre.PaintLayer[i] = new Color32(200, 30, 30, (byte)(i % 256));
                cre.PaintLayerSize = N;
                cre.Accessories.Add(new PlacedAccessory { Data = acc, Position = new Vector3(0.3f, 1.5f, 0f), Scale = Vector3.one * 0.6f });

                // La capa de pintura sobrevive al guardado
                SaveSystem.SaveTo(dir);
                string oldFace = System.IO.Path.Combine(dir, "cre_" + cre.Id + ".png");
                Check("editar: el guardado incluye la capa de pintura", System.IO.File.Exists(System.IO.Path.Combine(dir, "crl_" + cre.Id + ".png")) && System.IO.File.Exists(oldFace));
                string id = cre.Id;
                CreatureStore.Restore(new List<CreatureData>());
                AccessoryStore.Restore(new List<AccessoryData>());
                SaveSystem.LoadFrom(dir);
                var loaded = CreatureStore.All[0];
                var lay = loaded.LoadLayer(out int lsize);
                Check("editar: la capa se recupera del PNG", lay != null && lsize == N && lay[5].r == 200 && lay[5].a == 5, lay == null ? "(null)" : $"({lsize}, a={lay[5].a})");

                // Empezar a editar: la forma, la pintura y los accesorios (a la escala del editor) pasan a los puentes
                EditSession.Begin(loaded);
                const float editSize = 4f;
                bool init1 = EditSession.ConsumeInit(), init2 = EditSession.ConsumeInit();
                EditSession.LoadPlaced(editSize);
                Check("editar: la silueta y la pintura pasan al taller de personalización",
                      ShapeStore.HasShape && ShapeStore.Current.Count == loaded.Polygon.Length && PaintStore.Layer != null && PaintStore.Size == N);
                Check("editar: los accesorios se cargan una sola vez y a la escala del editor",
                      init1 && !init2 && AccessoryStore.Placed.Count == 1 &&
                      Mathf.Abs(AccessoryStore.Placed[0].Scale.x - 0.6f * editSize / CreatureStore.StandardSize) < 1e-4f &&
                      Mathf.Abs(AccessoryStore.Placed[0].Position.y - 1.5f * editSize / CreatureStore.StandardSize) < 1e-4f);

                // Aplicar cambios: la misma criatura, con la cara, el nombre y los accesorios nuevos, y sigue en su lugar
                var newFace = CardboardTextures.CreateTinted(Color.cyan, 64, 9);
                var newLayer = new Color32[N * N];
                newLayer[3] = new Color32(1, 2, 3, 255);
                AccessoryStore.Placed[0].Position += new Vector3(0.4f, 0f, 0f);
                bool applied = EditSession.Apply("  Bobi II ", newFace, newLayer, N, AccessoryStore.Placed, editSize);
                float k = CreatureStore.StandardSize / editSize;
                Check("editar: aplica sobre la misma criatura (mismo id, mismo lugar, nombre nuevo)",
                      applied && CreatureStore.Count == 1 && loaded.Id == id && loaded.Name == "Bobi II" && loaded.Revision == 1 && loaded.Face == newFace &&
                      Vector3.Distance(loaded.Position, new Vector3(2f, 0f, 1f)) < 1e-4f && loaded.HasPosition);
                Check("editar: los accesorios vuelven a la escala de la mesa",
                      loaded.Accessories.Count == 1 && Mathf.Abs(loaded.Accessories[0].Scale.x - 0.6f) < 1e-4f &&
                      Mathf.Abs(loaded.Accessories[0].Position.x - (0.3f * editSize / CreatureStore.StandardSize + 0.4f) * k) < 1e-4f);
                EditSession.End();
                Check("editar: al terminar quedan limpios los puentes", !EditSession.Active && !ShapeStore.HasShape && !PaintStore.HasPaint && AccessoryStore.Placed.Count == 0);

                // Lo nuevo se guarda con otro nombre de archivo y lo viejo se limpia
                SaveSystem.SaveTo(dir);
                Check("editar: el guardado reemplaza la cara y la capa viejas",
                      !System.IO.File.Exists(oldFace) && System.IO.File.Exists(System.IO.Path.Combine(dir, "cre_" + id + "_r1.png")) &&
                      System.IO.File.Exists(System.IO.Path.Combine(dir, "crl_" + id + "_r1.png")) && !System.IO.File.Exists(System.IO.Path.Combine(dir, "crl_" + id + ".png")));
                CreatureStore.Restore(new List<CreatureData>());
                AccessoryStore.Restore(new List<AccessoryData>());
                SaveSystem.LoadFrom(dir);
                var again = CreatureStore.All[0];
                var lay2 = again.LoadLayer(out _);
                Check("editar: tras recargar se conserva la edición", again.Name == "Bobi II" && again.Revision == 1 && lay2 != null && lay2[3].a == 255 && again.Accessories.Count == 1);

                // Criatura de una partida vieja (sin capa): se parte de su cara anterior
                CreatureStore.Restore(new List<CreatureData>());
                var legacy = CreatureStore.Add(poly, CardboardTextures.CreateTinted(Color.yellow, 64, 4), 0.25f, "Vieja");
                EditSession.Begin(legacy);
                Check("editar: sin capa guardada no hay pintura en el puente (el editor la reconstruye de la cara)", !PaintStore.HasPaint);
                EditSession.Apply("Vieja", CardboardTextures.CreateTinted(Color.red, 64, 5), new Color32[N * N], N, new List<PlacedAccessory>(), editSize);
                Check("editar: una criatura vieja ya guarda su capa al terminar", legacy.PaintLayer != null && legacy.PaintLayerSize == N);
                EditSession.End();

                CreatureStore.Restore(new List<CreatureData>());
                AccessoryStore.Restore(new List<AccessoryData>());
                try { System.IO.Directory.Delete(dir, true); } catch { }
            }

            // 8d2) Reconstruir la capa de pintura a partir de una cara ya pintada, y repintar accesorios
            {
                const int N = 64;
                var baseTex = CardboardTextures.CreateFace(N, 11);
                var basePx = baseTex.GetPixels32();
                Object.DestroyImmediate(baseTex);
                var painted = new Color32[N * N];
                for (int y = 8; y < 40; y++)
                    for (int x = 10; x < 50; x++)
                        painted[y * N + x] = new Color32(40, 170, 60, 255);
                var canvas = new CardboardPets.Painting.PaintCanvas(N, basePx, painted);
                var faceTex = canvas.Texture;
                var extracted = CardboardPets.Painting.PaintCanvas.ExtractLayer(faceTex.GetPixels32(), basePx);
                var again = new CardboardPets.Painting.PaintCanvas(N, basePx, extracted);
                int worstDiff = 0, paintedPx = 0, stray = 0;
                for (int y = 0; y < N; y++)
                    for (int x = 0; x < N; x++)
                    {
                        Color32 a0 = canvas.FinalAt(x, y), a1 = again.FinalAt(x, y);
                        worstDiff = Mathf.Max(worstDiff, Mathf.Abs(a0.r - a1.r), Mathf.Abs(a0.g - a1.g), Mathf.Abs(a0.b - a1.b));
                        bool inside = x >= 10 && x < 50 && y >= 8 && y < 40;
                        if (extracted[y * N + x].a > 0) { paintedPx++; if (!inside) stray++; }
                    }
                Check("repintar: la capa reconstruida da la misma cara", worstDiff <= 3, $"(diferencia máx {worstDiff})");
                Check("repintar: solo lo pintado queda en la capa (el cartón liso no)", paintedPx > 1200 && stray == 0, $"({paintedPx} px, {stray} fuera)");

                // Repintar un accesorio de la bandeja: mismo dato, cara nueva, otro archivo en el guardado
                string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "cardboardpets_accedit_" + System.Guid.NewGuid().ToString("N"));
                CreatureStore.Restore(new List<CreatureData>());
                AccessoryStore.Restore(new List<AccessoryData>());
                var acc = AccessoryStore.Add(Star(), "Espada", CardboardTextures.CreateTinted(Color.gray, 64, 2), 0.09f);
                string id = acc.Id;
                AccessoryDraft.BeginEdit(acc);
                Check("repintar: el borrador parte de la forma, el grosor y el accesorio", AccessoryDraft.Active && AccessoryDraft.Editing == acc &&
                      AccessoryDraft.Polygon.Count == acc.Polygon.Length && Mathf.Abs(AccessoryDraft.Thickness - 0.09f) < 1e-5f);
                SaveSystem.SaveTo(dir);
                var newFace = CardboardTextures.CreateTinted(Color.red, 64, 7);
                var edited = AccessoryStore.ApplyEdit(acc, null, "Espada roja", newFace, 0.09f, AccessoryDraft.Polygon, AccessoryDraft.Parts, AccessoryDraft.Holes);
                Check("repintar: el de la bandeja se reemplaza en su lugar (nombre, cara, miniatura)",
                      AccessoryStore.Library.Count == 1 && AccessoryStore.Library[0] == edited && edited.Id != id && edited.Name == "Espada roja" && edited.Face == newFace && edited.Thumb != null);
                AccessoryDraft.Clear();
                Check("repintar: al terminar el borrador queda limpio", !AccessoryDraft.Active && AccessoryDraft.Editing == null && !AccessoryDraft.HasShape);
                SaveSystem.SaveTo(dir);
                Check("repintar: el guardado usa un archivo nuevo y limpia el viejo",
                      !System.IO.File.Exists(System.IO.Path.Combine(dir, "acc_" + id + ".png")) && System.IO.File.Exists(System.IO.Path.Combine(dir, "acc_" + edited.Id + ".png")));
                AccessoryStore.Restore(new List<AccessoryData>());
                SaveSystem.LoadFrom(dir);
                Check("repintar: tras recargar se conserva", AccessoryStore.Library.Count == 1 && AccessoryStore.Library[0].Name == "Espada roja" && AccessoryStore.Library[0].Face != null);
                AccessoryStore.Restore(new List<AccessoryData>());
                try { System.IO.Directory.Delete(dir, true); } catch { }
            }

            // 8e) Bandeja de accesorios: borrar, y deshacer/rehacer al pegar
            {
                string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "cardboardpets_tray_" + System.Guid.NewGuid().ToString("N"));
                var sq = new List<Vector2> { new(-1, 0), new(1, 0), new(1, 2), new(-1, 2) };
                var poly = PolygonUtils.NormalizeToBase(sq, CreatureStore.StandardSize);
                CreatureStore.Restore(new List<CreatureData>());
                AccessoryStore.Restore(new List<AccessoryData>());
                ShapeStore.Clear();

                var used = AccessoryStore.Add(Star(), "Usado", CardboardTextures.CreateTinted(Color.green, 64, 2), 0.09f);
                var free = AccessoryStore.Add(Star(), "Libre", CardboardTextures.CreateTinted(Color.blue, 64, 3), 0.09f);
                var cre = CreatureStore.Add(poly, null, 0.25f, "Con accesorio");
                cre.Accessories.Add(new PlacedAccessory { Data = used, Position = new Vector3(0f, 1f, 0f), Scale = Vector3.one });

                Check("bandeja: se puede saber si un accesorio está en uso", AccessoryStore.IsInUse(used) && !AccessoryStore.IsInUse(free));
                Check("bandeja: borrar uno que nadie usa libera su pintura", AccessoryStore.RemoveFromLibrary(free) && free.Face == null && AccessoryStore.Library.Count == 1);
                Check("bandeja: borrar dos veces no hace nada", !AccessoryStore.RemoveFromLibrary(free));
                Check("bandeja: borrar uno en uso conserva su pintura para la criatura", AccessoryStore.RemoveFromLibrary(used) && used.Face != null && AccessoryStore.Library.Count == 0);

                SaveSystem.SaveTo(dir);
                CreatureStore.Restore(new List<CreatureData>());
                AccessoryStore.Restore(new List<AccessoryData>());
                SaveSystem.LoadFrom(dir);
                Check("bandeja: lo borrado no vuelve a la bandeja al recargar, pero la criatura conserva su accesorio",
                      AccessoryStore.Library.Count == 0 && CreatureStore.Count == 1 &&
                      CreatureStore.All[0].Accessories.Count == 1 && CreatureStore.All[0].Accessories[0].Data != null &&
                      CreatureStore.All[0].Accessories[0].Data.Face != null && CreatureStore.All[0].Accessories[0].Data.Name == "Usado");
                // Sin criatura que lo lleve, el accesorio oculto desaparece del guardado
                CreatureStore.Restore(new List<CreatureData>());
                SaveSystem.SaveTo(dir);
                Check("bandeja: sin criaturas que lo lleven, el guardado lo limpia", System.IO.Directory.GetFiles(dir, "acc_*.png").Length == 0);

                // Deshacer / rehacer al pegar y quitar accesorios
                CreatureStore.Restore(new List<CreatureData>());
                AccessoryStore.Restore(new List<AccessoryData>());
                var star = AccessoryStore.Add(Star(), "Estrella", null, 0.09f);
                var camGo = new GameObject("TestCam");
                var cam = camGo.AddComponent<Camera>();
                var body = new GameObject("TestBody").transform;
                var ed = new CardboardPets.Painting.AccessoryEditor(cam, body, 4f, 4f, 0.33f);
                ed.AddFromLibrary(star);
                ed.AddFromLibrary(star);
                bool two = ed.Count == 2 && AccessoryStore.Placed.Count == 2 && ed.CanUndo && !ed.CanRedo;
                ed.Undo();
                bool one = ed.Count == 1 && AccessoryStore.Placed.Count == 1 && ed.CanRedo;
                ed.Redo();
                bool again = ed.Count == 2 && AccessoryStore.Placed.Count == 2 && !ed.CanRedo;
                ed.Select(null);
                ed.AddFromLibrary(star);                                  // queda seleccionado el tercero
                ed.DeleteSelected();
                bool deleted = ed.Count == 2;
                ed.Undo();
                bool restored = ed.Count == 3 && AccessoryStore.Placed.Count == 3;
                Check("deshacer: pegar y volver a pegar", two && one && again, $"({two}, {one}, {again})");
                Check("deshacer: borrar un accesorio y recuperarlo", deleted && restored, $"({deleted}, {restored})");
                ed.Dispose();
                Object.DestroyImmediate(camGo);
                Object.DestroyImmediate(body.gameObject);
                AccessoryStore.ClearPlaced();

                CreatureStore.Restore(new List<CreatureData>());
                AccessoryStore.Restore(new List<AccessoryData>());
                try { System.IO.Directory.Delete(dir, true); } catch { }
            }

            // 8f) La cámara de la mesa no sale de la habitación
            {
                int outside = 0, total = 0;
                float worst = 0f;
                float hx = RoomBuilder.HalfX, hz = RoomBuilder.HalfZ, hy = RoomBuilder.Height;
                foreach (float tx in new[] { -8.25f, 0f, 8.25f })
                    foreach (float tz in new[] { -5.6f, 0f, 5.6f })
                        for (float yaw = 0f; yaw < 360f; yaw += 15f)
                            for (float pitch = 20f; pitch <= 78f; pitch += 14.5f)
                                foreach (float dist in new[] { 6f, 12f, 18f })
                                {
                                    var target = new Vector3(tx, 2.1f, tz);
                                    var fwd = Quaternion.Euler(pitch, yaw, 0f) * Vector3.forward;
                                    float d = Mathf.Min(dist, TableController.MaxDistanceInRoom(target, fwd));
                                    Vector3 pos = target - fwd * d;
                                    total++;
                                    float beyond = Mathf.Max(Mathf.Abs(pos.x) - hx, Mathf.Abs(pos.z) - hz, pos.y - hy, -pos.y);
                                    worst = Mathf.Max(worst, beyond);
                                    if (beyond > 0f) outside++;
                                }
                Check("cámara de la mesa: siempre dentro de la habitación (paredes, techo y suelo)", outside == 0, $"({total} vistas, {outside} fuera, peor {worst:0.00})");
                var farUp = Quaternion.Euler(78f, 0f, 0f) * Vector3.forward;
                float limited = TableController.MaxDistanceInRoom(new Vector3(0f, 2.1f, 0f), farUp);
                Check("cámara de la mesa: bajo el techo se acerca en vez de atravesarlo", limited < 18f && limited > 10f, $"({limited:0.0})");
            }

            // 8g) Interfaz común (UiKit)
            {
                float prevScale = UiKit.UserScale;
                UiKit.UserScale = 1.3f;
                bool okMid = Mathf.Abs(UiKit.UserScale - 1.3f) < 1e-4f;
                UiKit.UserScale = 9f;
                bool okMax = Mathf.Abs(UiKit.UserScale - UiKit.MaxScale) < 1e-4f;
                UiKit.UserScale = 0.1f;
                bool okMin = Mathf.Abs(UiKit.UserScale - UiKit.MinScale) < 1e-4f;
                UiKit.UserScale = prevScale;
                Check("interfaz: el tamaño elegido se limita entre el mínimo y el máximo", okMid && okMax && okMin, $"({okMid}, {okMax}, {okMin})");

                UiKit.ClearToasts();
                UiKit.Toast("uno"); UiKit.Toast("uno");
                bool dedup = UiKit.ToastCount == 1;
                UiKit.Toast("dos"); UiKit.Toast("tres"); UiKit.Toast("cuatro");
                bool capped = UiKit.ToastCount == 3;
                UiKit.Toast("  ");
                Check("interfaz: los avisos no se repiten y hay como máximo tres a la vez", dedup && capped && UiKit.ToastCount == 3);
                UiKit.ClearToasts();

                ShapeStore.Clear();
                var sq = new List<Vector2> { new(-1, 0), new(1, 0), new(1, 2), new(-1, 2) };
                bool noShape = UiKit.StepEnabled(UiKit.StepTable, UiKit.StepCreate) && UiKit.StepEnabled(UiKit.StepCreate, UiKit.StepTable)
                               && !UiKit.StepEnabled(UiKit.StepExtrude, UiKit.StepCreate) && !UiKit.StepEnabled(UiKit.StepPaint, UiKit.StepTable);
                ShapeStore.Set(sq);
                bool withShape = UiKit.StepEnabled(UiKit.StepExtrude, UiKit.StepCreate) && UiKit.StepEnabled(UiKit.StepPaint, UiKit.StepTable)
                                 && !UiKit.StepEnabled(UiKit.StepPaint, UiKit.StepPaint);
                ShapeStore.Clear();
                Check("interfaz: los pasos sin pieza recortada no se pueden elegir, ni el paso actual", noShape && withShape, $"({noShape}, {withShape})");
                Check("interfaz: cada paso lleva a su escena",
                      UiKit.SceneForStep(UiKit.StepCreate) == SceneNames.Recorte && UiKit.StepNames.Length == 4 && UiKit.StepNames[UiKit.StepCreate] == "Crear" &&
                      UiKit.SceneForStep(UiKit.StepExtrude) == SceneNames.Extrusion && UiKit.SceneForStep(UiKit.StepPaint) == SceneNames.Personalizar &&
                      UiKit.SceneForStep(UiKit.StepTable) == SceneNames.Mesa);

                int confirmed = 0;
                Check("interfaz: sin diálogo abierto no se bloquea nada", !UiKit.ModalOpen);
                UiKit.Confirm("Titulo", "Mensaje", "Si", () => confirmed++);
                bool open = UiKit.ModalOpen && UiKit.PointerBlocked(Vector2.zero);
                UiKit.CancelModal();
                Check("interfaz: el diálogo de confirmación bloquea el mouse y se puede cancelar sin ejecutar nada", open && !UiKit.ModalOpen && confirmed == 0);

                int badIcons = 0; string worstIcon = "";
                foreach (UiIcon ic in System.Enum.GetValues(typeof(UiIcon)))
                {
                    var px = UiKit.Icon(ic).GetPixels32();
                    int on = 0;
                    foreach (var q in px) if (q.a > 128) on++;
                    float frac = on / (float)px.Length;
                    if (frac < 0.04f || frac > 0.75f) { badIcons++; worstIcon += $" {ic}={frac:0.00}"; }
                }
                Check("interfaz: todos los iconos se dibujan (ni vacíos ni llenos)", badIcons == 0, worstIcon == "" ? "" : "(" + worstIcon + ")");
                // El texto no debe cambiar de color (ni ponerse negro) con el mouse encima, apretado o con foco
                var uiStyles = new Dictionary<string, GUIStyle> { ["Title"] = UiTheme.Title, ["Heading"] = UiTheme.Heading, ["Hint"] = UiTheme.Hint, ["Centered"] = UiTheme.Centered,
                    ["Tag"] = UiTheme.Tag, ["Slot"] = UiTheme.Slot, ["Value"] = UiTheme.Value, ["Swatch"] = UiTheme.Swatch };
                var badStates = new List<string>();
                foreach (var kv in uiStyles)
                {
                    var st = kv.Value; Color n = st.normal.textColor;
                    if (st.hover.textColor != n || st.active.textColor != n || st.focused.textColor != n || st.onNormal.textColor != n || st.onHover.textColor != n)
                        badStates.Add(kv.Key);
                }
                var probe = new GUIStyle { fontSize = 12 };
                probe.normal.textColor = new Color(0.9f, 0.8f, 0.6f);
                UiTheme.Uniform(probe);
                Check("interfaz: el texto conserva su color con el mouse encima, apretado o con foco (no se pone negro)",
                      badStates.Count == 0 && probe.hover.textColor == probe.normal.textColor && probe.onActive.textColor == probe.normal.textColor, string.Join(", ", badStates));

                // Recorte de zonas: el clic derecho de la bandeja no debe abrir otra cosa; el hexadecimal se interpreta
                Check("interfaz: el color hexadecimal escrito se interpreta", ColorUtility.TryParseHtmlString("#E02E29", out var hexColor) && Mathf.Abs(hexColor.r - 0.878f) < 0.01f);
            }

            // 9) Guardado local y tacho de basura
            {
                string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "cardboardpets_test_" + System.Guid.NewGuid().ToString("N"));
                var sq = new List<Vector2> { new(-1, 0), new(1, 0), new(1, 2), new(-1, 2) };
                var poly = PolygonUtils.NormalizeToBase(sq, CreatureStore.StandardSize);

                // Partimos de cero: los bloques anteriores dejaron accesorios en la bandeja.
                CreatureStore.Restore(new List<CreatureData>());
                AccessoryStore.Restore(new List<AccessoryData>());

                var accData = AccessoryStore.Add(Star(), "Estrella guardada", CardboardTextures.CreateTinted(Color.green, 64, 2), 0.09f);
                var withFace = CreatureStore.Add(poly, CardboardTextures.CreateTinted(Color.magenta, 64, 3), 0.25f, "Bobi");
                withFace.HasPosition = true;
                withFace.Position = new Vector3(1.5f, 0f, -2f);
                withFace.Accessories.Add(new PlacedAccessory
                {
                    Data = accData, Position = new Vector3(0.2f, 1f, -0.3f), Rotation = Quaternion.Euler(0f, 0f, 30f), Scale = new Vector3(1f, 2f, 1f)
                });
                var plainOne = CreatureStore.Add(poly, null, 0.25f);

                // Nombres por defecto: sin número y sin contador
                var unnamed = CreatureStore.Add(poly, null, 0.25f);
                var blank = CreatureStore.Add(poly, null, 0.25f, "   ");
                var accUnnamed = AccessoryStore.Add(Star());
                Check("nombres: sin escribir nada no lleva número", unnamed.Name == "Scrapling" && blank.Name == "Scrapling" && accUnnamed.Name == "Accesorio",
                      $"({unnamed.Name}, {blank.Name}, {accUnnamed.Name})");
                CreatureStore.Remove(unnamed); CreatureStore.Remove(blank);
                var pipa = CreatureStore.Add(poly, null, 0.25f, "  Pipa ");
                Check("nombres: un nombre escrito se conserva sin espacios sobrantes", pipa.Name == "Pipa");
                CreatureStore.Remove(pipa);
                AccessoryStore.Restore(new List<AccessoryData> { accData });

                Check("guardado: escribe el archivo", SaveSystem.SaveTo(dir) && System.IO.File.Exists(System.IO.Path.Combine(dir, "game.json")));
                string wantId = withFace.Id, wantAccId = accData.Id;
                int pngs = System.IO.Directory.GetFiles(dir, "*.png").Length;
                Check("guardado: una textura por pintura (criatura + accesorio)", pngs == 2, $"({pngs})");

                CreatureStore.Restore(new List<CreatureData>());
                AccessoryStore.Restore(new List<AccessoryData>());
                Check("guardado: la memoria quedó vacía antes de cargar", CreatureStore.Count == 0 && AccessoryStore.Library.Count == 0);

                Check("guardado: carga el archivo", SaveSystem.LoadFrom(dir));
                Check("guardado: criaturas y accesorios recuperados", CreatureStore.Count == 2 && AccessoryStore.Library.Count == 1);
                var back = CreatureStore.All[0];
                Check("guardado: nombre, forma y posición", back.Id == wantId && back.Name == "Bobi" && back.Polygon.Length == poly.Count &&
                      back.HasPosition && Vector3.Distance(back.Position, new Vector3(1.5f, 0f, -2f)) < 1e-4f);
                Check("guardado: la pintura vuelve del PNG", back.Face != null && back.Face.width == 64);
                Check("guardado: criatura sin pintura sigue sin pintura", CreatureStore.All[1].Face == null);
                var accBack = AccessoryStore.Library[0];
                Check("guardado: accesorio con pintura, grosor y miniatura",
                      accBack.Id == wantAccId && accBack.Face != null && Mathf.Abs(accBack.Thickness - 0.09f) < 1e-5f && accBack.Thumb != null);
                Check("guardado: el accesorio pegado se reconecta con su dato",
                      back.Accessories.Count == 1 && back.Accessories[0].Data == accBack &&
                      Vector3.Distance(back.Accessories[0].Scale, new Vector3(1f, 2f, 1f)) < 1e-4f &&
                      Quaternion.Angle(back.Accessories[0].Rotation, Quaternion.Euler(0f, 0f, 30f)) < 0.1f);

                // Tirar una criatura a la basura: se quita del almacén y su PNG se limpia al guardar
                CreatureStore.Remove(back);
                SaveSystem.SaveTo(dir);
                Check("guardado: lo borrado no vuelve y su PNG se limpia",
                      CreatureStore.Count == 1 && System.IO.Directory.GetFiles(dir, "*.png").Length == 1);

                // Archivo dañado: no revienta y conserva una copia
                System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "game.json"), "{ esto no es json válido");
                Check("guardado: un archivo dañado no se carga", !SaveSystem.LoadFrom(dir));

                CreatureStore.Restore(new List<CreatureData>());
                AccessoryStore.Restore(new List<AccessoryData>());
                try { System.IO.Directory.Delete(dir, true); } catch { }

                // Cesto de la interfaz: zona, apertura sincronizada con la tirada
                var hit = TrashBin.HitRect(1280f, 720f);
                var drawn = TrashBin.GuiRect(1280f, 720f);
                Check("cesto: abajo a la derecha de la pantalla", drawn.xMax <= 1280f && drawn.yMax <= 720f && drawn.center.x > 1100f && drawn.center.y > 560f);
                Check("cesto: la zona de suelta contiene al dibujo y no al centro de la pantalla",
                      hit.Contains(drawn.center) && !hit.Contains(new Vector2(640f, 360f)));
                var px = TrashBin.CenterScreenPixels(1280f, 720f, 1f);
                Check("cesto: su centro en píxeles está abajo a la derecha (origen abajo-izquierda)", px.x > 1100f && px.y < 160f, $"({px})");
                Check("cesto: la tapa está abierta al soltar y cerrada justo al terminar la tirada",
                      TrashBin.OpenFromProgress(0f) > 0.999f && TrashBin.OpenFromProgress(0.5f) > 0.999f &&
                      TrashBin.OpenFromProgress(1f) < 0.001f && TrashBin.OpenFromProgress(0.9f) < TrashBin.OpenFromProgress(0.8f));
                var bin = new TrashBin();
                bin.Tick(0f, true, -1f, true);
                Check("cesto: se abre al pasar una criatura agarrada", bin.Open > 0.99f);
                bin.Tick(0f, false, 0.95f, false);
                Check("cesto: durante la tirada la tapa sigue a la criatura", Mathf.Abs(bin.Open - TrashBin.OpenFromProgress(0.95f)) < 1e-4f);
                bin.Tick(0f, false, 1f, false);
                Check("cesto: cerrado cuando la criatura terminó de caer", bin.Open < 0.001f);
                bin.Destroy();

                // Tirar una criatura: vuela al punto indicado y desaparece en TrashDuration
                var ctx = new FakeTable { mat = new Rect(-5f, -3f, 10f, 6f) };
                var plain = CardboardTextures.LitMaterial(null);
                var data = CreatureStore.Add(poly, null, 0.25f);
                var go = new GameObject("TrashTestCreature");
                var actor = go.AddComponent<CreatureActor>();
                actor.Init(data, ctx, plain, plain, 0.5f);
                actor.SpawnAt(Vector2.zero, false);
                actor.Grab(1.4f);
                var targetPoint = new Vector3(8f, 3f, 6f);
                actor.Trash(() => targetPoint);
                bool gone = false; float t = 0f, lastProgress = -1f; bool monotonic = true;
                for (int i = 0; i < 240 && !gone; i++)
                {
                    actor.Tick(1f / 60f); t += 1f / 60f;
                    if (actor.TrashProgress + 1e-5f < lastProgress) monotonic = false;
                    lastProgress = actor.TrashProgress;
                    gone = actor.IsGone;
                }
                Check("cesto: la criatura tirada desaparece en exactamente su duración", gone && Mathf.Abs(t - CreatureActor.TrashDuration) < 0.05f, $"(t={t:0.00})");
                Check("cesto: el progreso avanza sin retroceder", monotonic);
                Check("cesto: ya no se puede agarrar", !go.GetComponent<BoxCollider>().enabled);
                Object.DestroyImmediate(go);

                // Envolvente convexa para el collider
                var hullIn = new List<Vector2> { new(0, 0), new(4, 0), new(4, 3), new(0, 3), new(2, 1.5f), new(1, 1), new(3, 2) };
                var hullOut = PolygonUtils.ConvexHull(hullIn, 24);
                Check("físicas: envolvente convexa de la silueta", hullOut.Count == 4 && PolygonUtils.SignedArea(hullOut) > 11.9f, $"({hullOut.Count} puntos)");
                var manyPts = new List<Vector2>();
                for (int i = 0; i < 100; i++) { float an = i / 100f * Mathf.PI * 2f; manyPts.Add(new Vector2(Mathf.Cos(an), Mathf.Sin(an))); }
                Check("físicas: la envolvente se limita en cantidad de puntos", PolygonUtils.ConvexHull(manyPts, 20).Count <= 20);

                // Caída al suelo con físicas reales: rebote de cartón, sin atravesar el suelo, queda tendida
                var prevMode = Physics.simulationMode;
                Physics.simulationMode = SimulationMode.Script;
                var floor = new GameObject("TestFloor");
                floor.transform.position = new Vector3(0f, -1f, 0f);
                floor.AddComponent<BoxCollider>().size = new Vector3(100f, 2f, 100f);
                try
                {
                    var d2 = CreatureStore.Add(poly, null, 0.25f);
                    var g2 = new GameObject("FloorTestCreature");
                    var a2 = g2.AddComponent<CreatureActor>();
                    a2.Init(d2, ctx, plain, plain, 0.5f);
                    a2.SpawnAt(new Vector2(7f, 5f), false);
                    a2.Grab(1.4f);
                    for (int i = 0; i < 30; i++) a2.Tick(1f / 60f);
                    a2.FallToFloor(new Rect(-19f, -17f, 38f, 34f));
                    Check("suelo: no se puede agarrar mientras cae", !a2.CanBeGrabbed && a2.CurrentMode == CreatureActor.Mode.FloorFall);

                    float startLow = a2.LowestPointY, minLow = startLow, peakAfterImpact = 0f;
                    bool impacted = false, wasFalling = false; float tt = 0f;
                    for (int i = 0; i < 500 && a2.CurrentMode == CreatureActor.Mode.FloorFall; i++)
                    {
                        a2.ApplyGravity(); Physics.Simulate(0.02f);            // un paso de física, como en el juego
                        a2.Tick(0.02f); tt += 0.02f;
                        float low = a2.LowestPointY;
                        minLow = Mathf.Min(minLow, low);
                        float vyNow = a2.PhysicsVelocity.y;
                        if (vyNow < -1f) wasFalling = true;
                        if (wasFalling && !impacted && low < 0.15f) impacted = true;
                        if (impacted) peakAfterImpact = Mathf.Max(peakAfterImpact, low);
                    }
                    float fallH = startLow;
                    Check("suelo: cae, se asienta y queda tendida", a2.CurrentMode == CreatureActor.Mode.FloorLying && tt < 8f, $"(modo={a2.CurrentMode}, t={tt:0.0})");
                    // (En modo edición no actúa la detección continua de colisiones, por eso se tolera un hundimiento breve.)
                    Check("suelo: no cruza el suelo y queda apoyada encima", minLow > -0.4f && a2.LowestPointY > -0.05f,
                          $"(mínimo={minLow:0.000}, final={a2.LowestPointY:0.000})");
                    Check("suelo: el rebote es el de una pieza de cartón (muy ligero)", impacted && peakAfterImpact < 0.3f * fallH,
                          $"(rebota {peakAfterImpact:0.00} tras caer {fallH:0.00})");
                    Check("suelo: terminó apoyada en el suelo", a2.LowestPointY < 0.3f, $"({a2.LowestPointY:0.00})");

                    Quaternion lyingRot = g2.transform.rotation;
                    float w = 0f;
                    while (!a2.ReadyToRespawn && w < 3f) { a2.Tick(0.02f); w += 0.02f; }
                    Check("suelo: pasado un momento está lista para reaparecer", a2.ReadyToRespawn && w > 0.5f, $"(w={w:0.00})");

                    a2.AppearOnTable(new Vector2(0.5f, 0f));
                    a2.Tick(0.02f);
                    Check("mesa: reaparece tendida con la misma pose",
                          a2.CurrentMode == CreatureActor.Mode.Lying && Quaternion.Angle(g2.transform.rotation, lyingRot) < 0.5f);

                    float u = 0f; bool wasStanding = false;
                    while (a2.CurrentMode != CreatureActor.Mode.Idle && u < 8f)
                    {
                        a2.Tick(0.02f); u += 0.02f;
                        if (a2.CurrentMode == CreatureActor.Mode.StandUp) wasStanding = true;
                    }
                    Check("mesa: se para de forma simple (sin la animación larga de levantarse)",
                          wasStanding && a2.CurrentMode == CreatureActor.Mode.Idle && u < 1.4f, $"(t={u:0.00})");
                    Check("mesa: queda de pie y se puede agarrar", Vector3.Dot(g2.transform.up, Vector3.up) > 0.999f && a2.CanBeGrabbed);
                    Object.DestroyImmediate(g2);

                    // Un accesorio que cuelga por debajo del cuerpo también choca con el suelo al caer
                    AccessoryStore.Restore(new List<AccessoryData>());
                    var colgante = AccessoryStore.Add(Star(), "Colgante", null, 0.09f);
                    var d3 = CreatureStore.Add(poly, null, 0.25f);
                    d3.Accessories.Add(new PlacedAccessory { Data = colgante, Position = new Vector3(0f, -0.6f, -0.2f), Scale = Vector3.one * 2f });
                    var g3 = new GameObject("FloorTestWithAccessory");
                    var a3 = g3.AddComponent<CreatureActor>();
                    a3.Init(d3, ctx, plain, plain, 0.5f);
                    a3.SpawnAt(new Vector2(-7f, 5f), false);
                    a3.Grab(1.4f);
                    for (int i = 0; i < 30; i++) a3.Tick(1f / 60f);
                    a3.FallToFloor(new Rect(-19f, -17f, 38f, 34f));
                    int hulls = g3.GetComponentsInChildren<MeshCollider>().Length;
                    float min3 = a3.LowestPointY;
                    for (int i = 0; i < 500 && a3.CurrentMode == CreatureActor.Mode.FloorFall; i++)
                    {
                        a3.ApplyGravity(); Physics.Simulate(0.02f);
                        a3.Tick(0.02f);
                        min3 = Mathf.Min(min3, a3.LowestPointY);
                    }
                    Check("suelo: el accesorio tiene su propio collider además del cuerpo", hulls == 2, $"({hulls})");
                    Check("suelo: con accesorio tampoco atraviesa el suelo y queda tendida",
                          a3.CurrentMode == CreatureActor.Mode.FloorLying && min3 > -0.4f && a3.LowestPointY > -0.05f, $"(mín={min3:0.00}, final={a3.LowestPointY:0.00}, modo={a3.CurrentMode})");
                    a3.AppearOnTable(new Vector2(0f, 0f));
                    Check("mesa: al reaparecer se limpian los colliders del accesorio", g3.GetComponentsInChildren<MeshCollider>().Length == 0);
                    Object.DestroyImmediate(g3);

                    // ---- Lanzar hacia la mesa: si queda sobre ella, se para ahí mismo (no reaparece en otro lado)
                    var tableBox = new GameObject("TestTable");
                    tableBox.transform.position = new Vector3(0f, 1f, 0f);
                    tableBox.AddComponent<BoxCollider>().size = new Vector3(10.4f, 2f, 6.4f);       // la cara de arriba en y = 2 (SurfaceY)
                    var room = new Rect(-19f, -17f, 38f, 34f);
                    try
                    {
                        var dT = CreatureStore.Add(poly, null, 0.25f);
                        var gT = new GameObject("ThrownInside");
                        var aT = gT.AddComponent<CreatureActor>();
                        aT.Init(dT, ctx, plain, plain, 0.5f);
                        aT.SpawnAt(new Vector2(2f, 0.5f), false);
                        aT.Grab(1.4f);
                        for (int i = 0; i < 30; i++) aT.Tick(1f / 60f);
                        aT.FallToFloor(room);
                        for (int i = 0; i < 500 && aT.CurrentMode == CreatureActor.Mode.FloorFall; i++) { aT.ApplyGravity(); Physics.Simulate(0.02f); aT.Tick(0.02f); }
                        float wT = 0f;
                        while (!aT.ReadyToStandInPlace && wT < 3f) { aT.Tick(0.02f); wT += 0.02f; }
                        Check("lanzada adentro: queda apoyada sobre la mesa y lo sabe", aT.CurrentMode == CreatureActor.Mode.FloorLying && aT.OnTable, $"(modo={aT.CurrentMode}, onTable={aT.OnTable})");
                        Check("lanzada adentro: enseguida está lista para pararse ahí mismo", aT.ReadyToStandInPlace && !aT.ReadyToRespawn);
                        Vector2 landed = aT.BodyGround;
                        Quaternion landedRot = gT.transform.rotation;
                        aT.StandUpInPlace();
                        aT.Tick(0.02f);
                        Check("lanzada adentro: se queda donde cayó, con la misma pose y sin humo ni pop",
                              aT.CurrentMode == CreatureActor.Mode.Lying && Vector2.Distance(aT.Ground, landed) < 0.01f && Quaternion.Angle(gT.transform.rotation, landedRot) < 0.5f
                              && gT.GetComponentsInChildren<MeshCollider>().Length == 0);
                        float uT = 0f, maxStep = 0f; Vector2 lastG = aT.Ground; Vector3 lastP = gT.transform.position;
                        while (aT.CurrentMode != CreatureActor.Mode.Idle && uT < 4f)
                        {
                            aT.Tick(0.02f); uT += 0.02f;
                            maxStep = Mathf.Max(maxStep, Vector3.Distance(gT.transform.position, lastP)); lastP = gT.transform.position;
                        }
                        Check("lanzada adentro: se para y sigue como siempre, cerca de donde cayó y sin saltos",
                              aT.CurrentMode == CreatureActor.Mode.Idle && aT.CanBeGrabbed && Vector2.Distance(aT.Ground, landed) < 0.6f && maxStep < 0.8f, $"(t={uT:0.00}, paso máx={maxStep:0.00}, desvío={Vector2.Distance(aT.Ground, landed):0.00})");
                        Object.DestroyImmediate(gT);

                        var dF = CreatureStore.Add(poly, null, 0.25f);
                        var gF = new GameObject("ThrownOutside");
                        var aF = gF.AddComponent<CreatureActor>();
                        aF.Init(dF, ctx, plain, plain, 0.5f);
                        aF.SpawnAt(new Vector2(9f, 0.5f), false);
                        aF.Grab(1.4f);
                        for (int i = 0; i < 30; i++) aF.Tick(1f / 60f);
                        aF.FallToFloor(room);
                        for (int i = 0; i < 500 && aF.CurrentMode == CreatureActor.Mode.FloorFall; i++) { aF.ApplyGravity(); Physics.Simulate(0.02f); aF.Tick(0.02f); }
                        Check("lanzada afuera: cae al suelo, no cuenta como sobre la mesa", aF.CurrentMode == CreatureActor.Mode.FloorLying && !aF.OnTable && !aF.ReadyToStandInPlace, $"(onTable={aF.OnTable})");
                        Object.DestroyImmediate(gF);

                        // ---- La pelota
                        var ballMesh = BallToy.BuildCrumpledMesh(1f);
                        bool outward = true; float minR = 9f, maxR = 0f;
                        var bv = ballMesh.vertices; var bn = ballMesh.normals;
                        for (int i = 0; i < bv.Length; i++) { minR = Mathf.Min(minR, bv[i].magnitude); maxR = Mathf.Max(maxR, bv[i].magnitude); if (Vector3.Dot(bn[i], bv[i]) <= 0f) outward = false; }
                        Check("pelota: malla de papel arrugado (320 caras planas, hacia afuera, casi redonda)",
                              ballMesh.triangles.Length == 320 * 3 && outward && minR > 0.8f && maxR < 1.2f, $"(vértices={bv.Length}, radio {minR:0.00}–{maxR:0.00})");
                        Object.DestroyImmediate(ballMesh);

                        var ball = BallToy.Create(null, new Vector3(-3.5f, 2.6f, 0f));
                        Vector3 kickFrom = ball.Body.position;
                        for (int i = 0; i < 100; i++) { ball.ApplyGravity(); Physics.Simulate(0.02f); }
                        Check("pelota: cae sobre la mesa y queda apoyada", Mathf.Abs(ball.Body.position.y - (2f + BallToy.Radius)) < 0.1f && ball.Body.linearVelocity.magnitude < 0.5f, $"(y={ball.Body.position.y:0.00})");

                        var dBall = CreatureStore.Add(poly, null, 0.25f);
                        var gBall = new GameObject("BallTarget");
                        var aBall = gBall.AddComponent<CreatureActor>();
                        aBall.Init(dBall, ctx, plain, plain, 0.5f);
                        aBall.SpawnAt(new Vector2(0f, 0f), false);
                        for (int i = 0; i < 5; i++) aBall.Tick(0.02f);

                        // golpe fuerte: la derriba como cuando se la tira de la mesa
                        ball.PlaceAt(new Vector3(-3f, 2f + BallToy.Radius + 0.02f, 0f));
                        ball.Body.linearVelocity = new Vector3(9f, 0f, 0f);
                        var knockResult = BallToy.Contact.None;
                        for (int i = 0; i < 60 && knockResult == BallToy.Contact.None; i++)
                        {
                            ball.ApplyGravity(); Physics.Simulate(0.02f); aBall.Tick(0.02f); Physics.SyncTransforms();
                            knockResult = BallToy.ResolveContact(ball, aBall, room);
                        }
                        Check("pelota: un golpe rápido derriba a la criatura (pasa a cuerpo físico)", knockResult == BallToy.Contact.Knock && aBall.CurrentMode == CreatureActor.Mode.FloorFall, $"({knockResult}, {aBall.CurrentMode})");
                        Check("pelota: la criatura sale despedida en la dirección del golpe", aBall.PhysicsVelocity.x > 2f, $"(v={aBall.PhysicsVelocity})");
                        Check("pelota: rebota y pierde fuerza", ball.Body.linearVelocity.x < 5f, $"(v={ball.Body.linearVelocity})");
                        for (int i = 0; i < 500 && aBall.CurrentMode == CreatureActor.Mode.FloorFall; i++) { ball.ApplyGravity(); aBall.ApplyGravity(); Physics.Simulate(0.02f); aBall.Tick(0.02f); }
                        float wB = 0f;
                        while (aBall.CurrentMode == CreatureActor.Mode.FloorLying && !aBall.ReadyToStandInPlace && !aBall.ReadyToRespawn && wB < 3f) { aBall.Tick(0.02f); wB += 0.02f; }
                        Check("pelota: si la criatura derribada queda sobre la mesa, se para ahí", aBall.OnTable && aBall.ReadyToStandInPlace, $"(onTable={aBall.OnTable}, modo={aBall.CurrentMode}, x={aBall.BodyGround.x:0.0})");
                        aBall.StandUpInPlace();
                        for (int i = 0; i < 100 && aBall.CurrentMode != CreatureActor.Mode.Idle; i++) aBall.Tick(0.02f);
                        Check("pelota: y vuelve a su vida normal", aBall.CurrentMode == CreatureActor.Mode.Idle);

                        // golpe suave: solo rebota
                        aBall.Ground = new Vector2(0f, 0f); aBall.Tick(0.02f);
                        ball.PlaceAt(new Vector3(-1.2f, 2f + BallToy.Radius + 0.02f, 0f));
                        ball.Body.linearVelocity = new Vector3(2.5f, 0f, 0f);
                        var softResult = BallToy.Contact.None;
                        for (int i = 0; i < 80 && softResult == BallToy.Contact.None; i++)
                        {
                            ball.ApplyGravity(); Physics.Simulate(0.02f); aBall.Tick(0.02f); Physics.SyncTransforms();
                            softResult = BallToy.ResolveContact(ball, aBall, room);
                        }
                        Check("pelota: rodando despacio solo choca (no derriba)", softResult == BallToy.Contact.Bump && aBall.CurrentMode != CreatureActor.Mode.FloorFall, $"({softResult}, {aBall.CurrentMode})");
                        Check("pelota: no atraviesa a la criatura", Vector3.Distance(ball.Body.position, aBall.transform.position + Vector3.up * 0.5f) > 0.3f);

                        // patada: recorre aproximadamente la distancia pedida
                        foreach (float want in new[] { 3f, 6f })
                        {
                            ball.PlaceAt(new Vector3(-4.5f, 2f + BallToy.Radius + 0.02f, 2f));
                            for (int i = 0; i < 10; i++) { ball.ApplyGravity(); Physics.Simulate(0.02f); }
                            Vector3 start = ball.Body.position;
                            ball.Kick(new Vector2(1f, 0f), BallToy.KickSpeedFor(want));
                            for (int i = 0; i < 400; i++) { ball.ApplyGravity(); Physics.Simulate(0.02f); }
                            float rolled = ball.Body.position.x - start.x;
                            Check($"pelota: una patada pensada para {want:0} m recorre cerca de eso y se frena", rolled > want * 0.6f && rolled < want * 1.5f && ball.Body.linearVelocity.magnitude < 0.3f, $"(rodó {rolled:0.0}, v={ball.Body.linearVelocity.magnitude:0.00})");
                        }

                        // tirada a otra criatura: llega con fuerza suficiente para derribarla
                        ball.PlaceAt(new Vector3(-4.5f, 2f + BallToy.Radius + 0.02f, 2f));
                        for (int i = 0; i < 10; i++) { ball.ApplyGravity(); Physics.Simulate(0.02f); }
                        Vector3 aimStart = ball.Body.position;
                        ball.Kick(new Vector2(1f, 0f), BallToy.AimedSpeedFor(4f));
                        float arrive = 0f;
                        for (int i = 0; i < 100; i++)
                        {
                            ball.ApplyGravity(); Physics.Simulate(0.02f);
                            if (ball.Body.position.x - aimStart.x >= 4f) { arrive = ball.Body.linearVelocity.magnitude; break; }
                        }
                        Check("pelota: pateada a otra criatura a 4 m, llega con fuerza para derribarla", arrive >= BallToy.KnockSpeed, $"(llega a {arrive:0.0}, hace falta {BallToy.KnockSpeed})");

                        // agarrar y tirar: sale con la velocidad de la mano
                        ball.PlaceAt(new Vector3(-4f, 3f, 2f));
                        ball.Grab();
                        for (int i = 0; i < 20; i++) ball.HoldAt(new Vector3(-4f + i * 0.2f, 3f, 2f), 0.02f);
                        ball.Release();
                        Check("pelota: al soltarla conserva la velocidad de la mano", ball.Body.linearVelocity.x > 4f && !ball.Held, $"(v={ball.Body.linearVelocity})");
                        Object.DestroyImmediate(ball.gameObject);

                        // la criatura patea: el golpe sale a mitad del saltito
                        aBall.Ground = new Vector2(0f, 2f); aBall.Tick(0.02f);
                        Check("patada: lista para patear", aBall.CanKick);
                        aBall.BeginKick(new Vector2(2f, 2f));
                        float kt = 0f; while (!aBall.KickReady && kt < 1f) { aBall.Tick(0.02f); kt += 0.02f; }
                        Check("patada: el golpe sale a mitad del saltito y espera antes de volver a patear", aBall.KickReady && kt > 0.1f && kt < 0.3f && !aBall.CanKick && aBall.HitImmunity > 0f, $"(t={kt:0.00})");

                        // ---- Comportamientos entre criaturas: embestida y visita
                        var gA = new GameObject("Atacante"); var aA = gA.AddComponent<CreatureActor>();
                        aA.Init(CreatureStore.Add(poly, null, 0.25f), ctx, plain, plain, 0.5f); aA.SpawnAt(new Vector2(-3f, 0f), false);
                        var gT2 = new GameObject("Blanco"); var aT2 = gT2.AddComponent<CreatureActor>();
                        aT2.Init(CreatureStore.Add(poly, null, 0.25f), ctx, plain, plain, 0.5f); aT2.SpawnAt(new Vector2(2f, 0f), false);
                        for (int i = 0; i < 5; i++) { aA.Tick(0.02f); aT2.Tick(0.02f); }
                        Check("embestida: una criatura quieta puede empezar un comportamiento", aA.CanStartBehavior);
                        aA.BeginCharge(aT2);
                        Check("embestida: pasa a modo embestida y cuenta como de pie (se la puede golpear)", aA.CurrentMode == CreatureActor.Mode.Charging && aA.IsStanding && !aA.CanBeGrabbed && aA.BehaviorCooldown > 5f);
                        float ct = 0f, minSquash = 1f; bool impact = false; float startX = aA.Ground.x;
                        while (ct < 3f && !impact)
                        {
                            aA.Tick(0.02f); aT2.Tick(0.02f); ct += 0.02f;
                            impact = aA.ChargeImpact;
                        }
                        float gapNow = Vector2.Distance(aA.Ground, aT2.Ground);
                        Check("embestida: toma impulso, salta y choca (en unos 0,8 s) pegada al otro", impact && ct > CreatureActor.WindUpTime && ct < CreatureActor.WindUpTime + CreatureActor.LeapTime + 0.15f
                              && gapNow < 0.6f * (aA.WorldWidth + aT2.WorldWidth) && aA.Ground.x > startX + 2f, $"(t={ct:0.00}, separación={gapNow:0.00}, avanzó {aA.Ground.x - startX:0.0})");
                        aA.ChargeImpact = false;
                        float rt = 0f; while (aA.CurrentMode == CreatureActor.Mode.Charging && rt < 3f) { aA.Tick(0.02f); rt += 0.02f; }
                        Check("embestida: después se recupera y vuelve a estar quieta", aA.CurrentMode == CreatureActor.Mode.Idle && aA.ChargeTarget == null && rt < CreatureActor.RecoverTime + 0.2f, $"(t={rt:0.00})");

                        // Si el otro ya no está de pie al saltar (lo agarraron), se le pasan las ganas sin chocar
                        aA.Ground = new Vector2(-3f, 0f); aT2.Ground = new Vector2(2f, 0f); aA.BehaviorCooldown = 0f;
                        for (int i = 0; i < 5; i++) { aA.Tick(0.02f); aT2.Tick(0.02f); }
                        aA.BeginCharge(aT2);
                        aT2.Grab(1.4f);
                        bool impact2 = false; ct = 0f;
                        while (aA.CurrentMode == CreatureActor.Mode.Charging && ct < 3f) { aA.Tick(0.02f); aT2.Tick(0.02f); ct += 0.02f; impact2 |= aA.ChargeImpact; }
                        Check("embestida: si el otro ya no está, no hay choque y vuelve a lo suyo", !impact2 && aA.CurrentMode == CreatureActor.Mode.Idle);
                        aT2.Drop(); for (int i = 0; i < 80; i++) aT2.Tick(0.02f);

                        // Visita: se acerca, lo mira y da saltitos a su lado (se prueba con varias semillas: hay azar en los saltos)
                        var visitFails = new List<string>();
                        for (int seed = 1; seed <= 16; seed++)
                        {
                            Random.InitState(seed * 7919);
                            aA.Ground = new Vector2(-4f + (seed % 4) * 1.5f, -2f + (seed % 5) * 1f); aT2.Ground = new Vector2(2f, 0f); aA.BehaviorCooldown = 0f;
                            for (int i = 0; i < 60 && !aA.CanStartBehavior; i++) { aA.Tick(0.02f); aT2.Tick(0.02f); }
                            // aA se mueve por su cuenta mientras espera: se la pone quieta en el punto de partida
                            while (aA.CurrentMode != CreatureActor.Mode.Idle) { aA.Tick(0.02f); aT2.Tick(0.02f); }
                            aA.BehaviorCooldown = 0f;
                            Vector2 startAt = aA.Ground;
                            if (Vector2.Distance(startAt, aT2.Ground) < 2.2f) continue;
                            aA.BeginVisit(aT2);
                            string trace = ""; var lastMode = aA.CurrentMode; float vt = 0f;
                            while (vt < 14f && !(aA.CurrentMode == CreatureActor.Mode.Idle && vt > 0.3f))
                            {
                                aA.Tick(0.02f); aT2.Ground = new Vector2(2f, 0f); vt += 0.02f;
                                if (aA.CurrentMode != lastMode) trace += $" {vt:0.00}s:{aA.CurrentMode}@{aA.Ground.x:0.0},{aA.Ground.y:0.0}";
                                lastMode = aA.CurrentMode;
                            }
                            float nearBy = Vector2.Distance(aA.Ground, aT2.Ground), greetDist = (aA.HalfWidth + aT2.HalfWidth) * 0.95f + 0.15f;
                            if (!(aA.CurrentMode == CreatureActor.Mode.Idle && Mathf.Abs(nearBy - greetDist) < 0.5f && vt < 14f))
                                visitFails.Add($"semilla {seed}: inicio {startAt}, t={vt:0.0}, distancia={nearBy:0.00} (esperada {greetDist:0.00}), rastro:{trace}");
                        }
                        Check("visita: siempre llega junto al otro (a distancia de saludo) y termina quieta", visitFails.Count == 0, visitFails.Count == 0 ? "" : "\n      " + string.Join("\n      ", visitFails));
                        Check("visita: queda en espera antes de volver a elegir otro comportamiento", aA.BehaviorCooldown > 0f);
                        Object.DestroyImmediate(gA); Object.DestroyImmediate(gT2);
                        Object.DestroyImmediate(gBall);
                    }
                    finally { Object.DestroyImmediate(tableBox); }

                    Check("menú: Inicio lleva a la escena del menú y siempre se puede elegir",
                          UiKit.SceneForStep(UiKit.StepMenu) == SceneNames.Menu && UiKit.StepEnabled(UiKit.StepMenu, UiKit.StepPaint) && UiKit.StepEnabled(UiKit.StepMenu, UiKit.StepTable));
                }
                finally
                {
                    Physics.simulationMode = prevMode;
                    Object.DestroyImmediate(floor);
                }
                Object.DestroyImmediate(plain);
                CreatureStore.Clear();
            }

            // ---- Dormir: de noche con el foco apagado las criaturas caen con físicas, se quedan tendidas y sueltan Zzz
            {
                var sPrevMode = Physics.simulationMode;
                Physics.simulationMode = SimulationMode.Script;
                var sTable = new GameObject("SleepTestTable");
                sTable.transform.position = new Vector3(0f, 1f, 0f);
                sTable.AddComponent<BoxCollider>().size = new Vector3(14f, 2f, 10f);              // cara de arriba en y = 2 (SurfaceY del FakeTable)
                var sCtx = new FakeTable { mat = new Rect(-5f, -3f, 10f, 6f) };
                var sPlain = CardboardTextures.LitMaterial(null);
                var sPoly = new List<Vector2> { new(-1f, 0f), new(1f, 0f), new(1f, 3f), new(-1f, 3f) };
                float prevWake = CreatureActor.WakeOnGrabChance;
                CreatureStore.Clear();
                try
                {
                    var sData = CreatureStore.Add(sPoly, null, 0.25f, "Dormilona");
                    sData.Personality = Personality.Curious;          // ni asustadiza ni de sueño pesado
                    var sGo = new GameObject("Dormilona");
                    var sA = sGo.AddComponent<CreatureActor>();
                    sA.Init(sData, sCtx, sPlain, sPlain, 0.5f);
                    sA.SpawnAt(Vector2.zero, false);
                    for (int i = 0; i < 5; i++) sA.Tick(0.02f);
                    Check("dormir: una criatura quieta puede dormirse", sA.CanFallAsleep && !sA.Asleep);
                    sA.FallAsleep();
                    Check("dormir: primero bosteza (modo somnolienta), ya dormida pero todavía de pie", sA.CurrentMode == CreatureActor.Mode.Drowsy && sA.Asleep && !sA.CanFallAsleep);
                    float st = 0f; var seen = new HashSet<CreatureActor.Mode>();
                    while (st < 12f && !(sA.CurrentMode == CreatureActor.Mode.FloorLying))
                    {
                        sA.ApplyGravity(); Physics.Simulate(0.02f); sA.Tick(0.02f); st += 0.02f; seen.Add(sA.CurrentMode);
                    }
                    Check("dormir: se inclina y cae con físicas hasta quedar tendida sobre la mesa",
                          sA.CurrentMode == CreatureActor.Mode.FloorLying && sA.OnTable && seen.Contains(CreatureActor.Mode.FloorFall), $"(modo={sA.CurrentMode}, sobre la mesa={sA.OnTable}, t={st:0.0})");
                    Check("dormir: queda acostada (no de pie)", Vector3.Dot(sGo.transform.up, Vector3.up) < 0.5f, $"(inclinación {Vector3.Dot(sGo.transform.up, Vector3.up):0.00})");
                    Check("dormir: sueltan Zzz mientras duerme", sA.ZzzActive);
                    float stay = 0f; bool stood = false;
                    while (stay < 4f) { sA.Tick(0.02f); stay += 0.02f; stood |= sA.ReadyToStandInPlace || sA.CurrentMode != CreatureActor.Mode.FloorLying; }
                    Check("dormir: sigue tendida mientras no la despierten (no se para sola)", !stood && sA.CanBeGrabbed && !sA.CanStartBehavior && !sA.CanKick);
                    Check("dormir: tendida sobre la mesa no cuenta como caída al suelo: nunca la llevan 'de vuelta al centro'", sA.OnTable && !sA.ReadyToRespawn && sA.CurrentMode == CreatureActor.Mode.FloorLying);
                    Check("dormir: las Zzz salen de a tres (z Z Z) y no de a una", sA.ZzzCount >= 3, $"({sA.ZzzCount} en el aire)");

                    // Despertar: se para en el mismo lugar y ya no suelta Zzz
                    Vector2 where = sA.BodyGround;
                    sA.WakeUp(0.3f);
                    Check("despertar tendida: no hay susto (solo se asusta si la tienen agarrada)", !sA.IsStartled);
                    Check("despertar: con retraso, queda pendiente y todavía duerme", sA.Asleep && sA.WakePending);
                    for (int i = 0; i < 20; i++) sA.Tick(0.02f);
                    Check("despertar: pasado el retraso despierta y suspende las Zzz", !sA.Asleep && !sA.WakePending && !sA.ZzzActive && sA.ReadyToStandInPlace);
                    sA.StandUpInPlace();
                    float wu = 0f; while (sA.CurrentMode != CreatureActor.Mode.Idle && wu < 3f) { sA.Tick(0.02f); wu += 0.02f; }
                    Check("despertar: se para donde estaba y vuelve a lo suyo", sA.CurrentMode == CreatureActor.Mode.Idle && Vector2.Distance(sA.Ground, where) < 0.6f && !sA.Asleep, $"(modo={sA.CurrentMode})");

                    // Agarrar a una dormida: si no se despierta, sigue dormida colgando de la mano
                    sA.FallAsleep();
                    st = 0f; while (st < 12f && sA.CurrentMode != CreatureActor.Mode.FloorLying) { sA.ApplyGravity(); Physics.Simulate(0.02f); sA.Tick(0.02f); st += 0.02f; }
                    CreatureActor.WakeOnGrabChance = 0f;
                    bool canGrab = sA.CanBeGrabbed;
                    sA.Grab(1.4f);
                    for (int i = 0; i < 30; i++) sA.Tick(0.02f);
                    Check("agarrar dormida (sin despertar): se puede agarrar, sigue dormida y cuelga de la mano sin cuerpo físico",
                          canGrab && sA.CurrentMode == CreatureActor.Mode.Held && sA.Asleep && sA.ZzzActive && sGo.GetComponentsInChildren<MeshCollider>().Length == 0 && sGo.GetComponent<Rigidbody>() == null);
                    Check("agarrar dormida: cuelga derecha y la zona de selección vuelve a funcionar", Vector3.Dot(sGo.transform.up, Vector3.up) > 0.99f && sGo.GetComponent<BoxCollider>().enabled);
                    sA.Drop();
                    st = 0f; var seen2 = new HashSet<CreatureActor.Mode>();
                    while (st < 14f && sA.CurrentMode != CreatureActor.Mode.FloorLying) { sA.ApplyGravity(); Physics.Simulate(0.02f); sA.Tick(0.02f); st += 0.02f; seen2.Add(sA.CurrentMode); }
                    Check("soltar dormida: cae a la mesa y se vuelve a acostar a dormir", sA.CurrentMode == CreatureActor.Mode.FloorLying && sA.Asleep && seen2.Contains(CreatureActor.Mode.Falling) && seen2.Contains(CreatureActor.Mode.Drowsy), $"(modo={sA.CurrentMode})");

                    // Al agarrarla puede despertarse del susto
                    CreatureActor.WakeOnGrabChance = 1f;
                    sA.Grab(1.4f);
                    Check("agarrar dormida (con susto): se despierta al instante", sA.Asleep == false && sA.CurrentMode == CreatureActor.Mode.Held);
                    Check("susto: al despertarse en la mano se asusta y aparece el '!'", sA.IsStartled && sA.ExclaimCount >= 1, $"(! en el aire: {sA.ExclaimCount})");
                    float peak = 0f, shake = 0f, stretch = 1f; float startLift = sA.Lift;
                    for (int i = 0; i < 20; i++) { sA.Tick(0.02f); peak = Mathf.Max(peak, sA.Lift - startLift); }
                    Check("susto: brinca en la mano (sube y se sacude)", peak > 0.12f, $"(sube {peak:0.00})");
                    for (int i = 0; i < 60; i++) sA.Tick(0.02f);
                    Check("susto: dura menos de un segundo y después cuelga normal", !sA.IsStartled && sA.CurrentMode == CreatureActor.Mode.Held && Mathf.Abs(sA.Lift - 1.4f) < 0.2f, $"(Lift={sA.Lift:0.00})");
                    sA.Drop();
                    for (int i = 0; i < 120; i++) { sA.ApplyGravity(); Physics.Simulate(0.02f); sA.Tick(0.02f); }
                    Check("soltar despierta: vuelve a estar de pie, quieta", sA.CurrentMode == CreatureActor.Mode.Idle || sA.CurrentMode == CreatureActor.Mode.Hopping);

                    // Dormida en la mano, con el tiempo puede despertarse sola
                    CreatureActor.WakeOnGrabChance = 0f;
                    sA.FallAsleep();
                    st = 0f; while (st < 12f && sA.CurrentMode != CreatureActor.Mode.FloorLying) { sA.ApplyGravity(); Physics.Simulate(0.02f); sA.Tick(0.02f); st += 0.02f; }
                    sA.Grab(1.4f);
                    float held = 0f; while (sA.Asleep && held < 200f) { sA.Tick(0.05f); held += 0.05f; }
                    Check("dormida en la mano: tarde o temprano se despierta sola (probabilidad por segundo)", !sA.Asleep && held > 0.2f, $"(tardó {held:0.0} s)");

                    // Si la despiertan mientras está somnolienta, cancela la caída
                    sA.Drop();
                    for (int i = 0; i < 120; i++) { sA.ApplyGravity(); Physics.Simulate(0.02f); sA.Tick(0.02f); }
                    sA.FallAsleep();
                    sA.Tick(0.3f > 0.05f ? 0.05f : 0.3f);
                    sA.WakeUp();
                    for (int i = 0; i < 10; i++) sA.Tick(0.05f);
                    Check("somnolienta: si se despierta antes de caer, sigue de pie", sA.CurrentMode == CreatureActor.Mode.Idle && !sA.Asleep && !sA.ZzzActive);
                    Object.DestroyImmediate(sGo);
                }
                finally
                {
                    CreatureActor.WakeOnGrabChance = prevWake;
                    Physics.simulationMode = sPrevMode;
                    Object.DestroyImmediate(sTable);
                    CreatureStore.Clear();
                }
            }

            // ---- Día y noche de la sala: foco sobre la mesa e interruptor
            {
                Check("día y noche: es de noche a las 2, de día a las 13 y atardece entre medio",
                      RoomLighting.DaylightAt(2f) < 0.01f && RoomLighting.DaylightAt(13f) > 0.99f && RoomLighting.DaylightAt(23.5f) < 0.01f
                      && RoomLighting.DaylightAt(19.5f) > 0.3f && RoomLighting.DaylightAt(19.5f) < 0.7f && RoomLighting.DaylightAt(20.6f) < 0.1f && RoomLighting.DaylightAt(6.5f) > 0.3f && RoomLighting.DaylightAt(6.5f) < 0.7f);
                bool monotonic = true; float prevD = -1f;
                for (float hh = 4f; hh <= 9f; hh += 0.1f) { float dd = RoomLighting.DaylightAt(hh); if (dd + 1e-4f < prevD) monotonic = false; prevD = dd; }
                prevD = 2f;
                for (float hh = 18f; hh <= 22f; hh += 0.1f) { float dd = RoomLighting.DaylightAt(hh); if (dd > prevD + 1e-4f) monotonic = false; prevD = dd; }
                Check("día y noche: la luz del día sube de a poco al amanecer y baja de a poco al atardecer (sin saltos)", monotonic);

                var roomGo = new GameObject("RoomTest");
                var sunGo = new GameObject("SunTest"); var sunL = sunGo.AddComponent<Light>(); sunL.type = LightType.Directional;
                var camGo = new GameObject("CamTest"); var camT = camGo.AddComponent<Camera>();
                camT.transform.position = new Vector3(0f, 8f, -14f);
                try
                {
                    RoomBuilder.Build(roomGo.transform, sunL);
                    RoomLighting.HourOverride = 23f;
                    var rl = RoomLighting.Create(roomGo.transform, sunL, camT);
                    var parts = RoomBuilder.Parts;
                    Check("noche: se prende solo el foco sobre la mesa, con el interruptor en 'encendido'",
                          rl.IsDark && rl.LampOn && rl.LampLevel > 0.99f && parts.LampLight != null && parts.LampLight.enabled && parts.LampLight.intensity > 2f
                          && parts.LampLight.type == LightType.Spot && parts.LampLight.transform.position.y > 8f && Vector3.Dot(parts.LampLight.transform.forward, Vector3.down) > 0.99f);
                    Check("noche: la luz que entra por la ventana es de luna (azulada y suave) y el ambiente se oscurece",
                          sunL.color.b > sunL.color.r && sunL.intensity < 0.5f && RenderSettings.ambientSkyColor.b > RenderSettings.ambientSkyColor.r && RenderSettings.ambientSkyColor.maxColorComponent < 0.5f);
                    Check("noche: hay estrellas, luna y la lámpara de pie encendida",
                          parts.StarsMat.color.a > 0.9f && parts.Moon.activeSelf && parts.FloorLight.intensity > 0.9f * parts.FloorLightBase);

                    // El interruptor: se alcanza con el rayo del cursor y apaga / prende el foco
                    Vector3 plate = parts.SwitchCollider.bounds.center;
                    var ray = new Ray(camT.transform.position, (plate - camT.transform.position).normalized);
                    Check("interruptor: el rayo del cursor lo alcanza (y no uno que apunta a otro lado)", rl.RaySwitch(ray) && !rl.RaySwitch(new Ray(camT.transform.position, Vector3.down)));
                    rl.Toggle();
                    for (int i = 0; i < 20; i++) rl.Tick(0.05f);
                    Check("interruptor: apagado, el foco se apaga de a poco y la palanca cambia de lado",
                          !rl.LampOn && rl.LampLevel < 0.01f && !parts.LampLight.enabled && parts.SwitchRocker.localEulerAngles.x > 300f);
                    rl.Toggle();
                    for (int i = 0; i < 20; i++) rl.Tick(0.05f);
                    Check("interruptor: encendido otra vez, el foco vuelve y la palanca también", rl.LampOn && rl.LampLevel > 0.99f && parts.SwitchRocker.localEulerAngles.x < 60f);

                    // Amanece: el foco se apaga solo, entra el sol y el cielo se aclara
                    RoomLighting.HourOverride = 13f;
                    for (int i = 0; i < 20; i++) rl.Tick(0.05f);
                    Check("día: sin que nadie lo toque, el foco se apaga, el sol es cálido y fuerte y desaparecen estrellas y luna",
                          !rl.IsDark && !rl.LampOn && rl.LampLevel < 0.01f && sunL.intensity > 1.2f && sunL.color.r > sunL.color.b
                          && parts.StarsMat.color.a < 0.05f && !parts.Moon.activeSelf && parts.FloorLight.intensity < 0.05f && parts.SkyMat.color.r > 0.9f);
                    // Si de día se prende a mano, se queda prendido; al anochecer sigue prendido y de madrugada se apaga solo
                    rl.Toggle();
                    for (int i = 0; i < 20; i++) rl.Tick(0.05f);
                    bool manualDay = rl.LampOn && rl.LampLevel > 0.99f;
                    RoomLighting.HourOverride = 3f;
                    rl.Tick(0.05f);
                    Check("interruptor: de día se puede prender a mano y al llegar la noche queda prendido", manualDay && rl.LampOn);
                    RoomLighting.HourOverride = 12f;
                    rl.Tick(0.05f);
                    Check("amanecer: el foco se apaga solo aunque estuviera prendido", !rl.LampOn);

                    // La pantalla se esconde si la cámara está por encima (si no taparía la mesa)
                    camT.transform.position = new Vector3(0f, 16f, -3f); rl.Tick(0.05f);
                    bool hiddenAbove = !parts.LampRenderers[1].enabled;
                    camT.transform.position = new Vector3(0f, 8f, -14f); rl.Tick(0.05f);
                    Check("foco: la cámara por encima lo esconde (no tapa la mesa) y por debajo lo muestra", hiddenAbove && parts.LampRenderers[1].enabled);
                    Check("foco: con la cámara normal de la mesa (arriba y atrás) se ve y no tapa; mirando desde arriba del todo se esconde",
                          !RoomLighting.LampBlocksView(new Vector3(0f, 15f, -13f), 11.7f) && RoomLighting.LampBlocksView(new Vector3(0f, 16.5f, -3f), 11.7f) && !RoomLighting.LampBlocksView(new Vector3(0f, 9f, -14f), 11.7f));

                    var mode = RoomLighting.Mode;
                    RoomLighting.HourOverride = -1f;
                    var seen = new HashSet<RoomLighting.TimeMode>();
                    for (int i = 0; i < 3; i++) seen.Add(rl.NextMode());
                    Check("hora: los tres modos (real, rápida, siempre de día) se recorren en ciclo", seen.Count == 3);
                    float prevManual = RoomLighting.ManualHour;
                    rl.SetManualHour(23.5f); rl.Tick(0.05f);
                    bool manualNight = Mathf.Abs(rl.Hour - 23.5f) < 0.01f && rl.IsDark && RoomLighting.Mode == RoomLighting.TimeMode.Manual && RoomLighting.HourText(23.5f) == "23:30";
                    bool jumpedDay = !rl.JumpDayNight() && !rl.IsDark && Mathf.Abs(rl.Hour - 13f) < 0.01f;
                    bool jumpedNight = rl.JumpDayNight() && rl.IsDark && Mathf.Abs(rl.Hour - 23f) < 0.01f;
                    Check("hora a mano: se fija la hora (queda de noche a las 23:30) y el salto día/noche va y vuelve", manualNight && jumpedDay && jumpedNight);
                    for (int i = 0; i < 20; i++) rl.Tick(0.05f);
                    Check("hora a mano: al saltar a la noche el foco se prende solo y se ven las estrellas", rl.LampOn && rl.LampLevel > 0.99f && parts.StarsMat.color.a > 0.9f);
                    RoomLighting.ManualHour = prevManual;
                    rl.SetMode(mode);
                }
                finally
                {
                    RoomLighting.HourOverride = -1f;
                    Object.DestroyImmediate(roomGo); Object.DestroyImmediate(sunGo); Object.DestroyImmediate(camGo);
                }
            }

            // ---- Pintar gris sobre colores (también al repintar un accesorio guardado, cuya capa se reconstruye de la cara)
            {
                const int N = 512;
                var gBase = CardboardTextures.CreateFace(N, 11);
                var gBasePx = gBase.GetPixels32();
                Object.DestroyImmediate(gBase);
                var gray = new Color(0.6f, 0.6f, 0.6f);
                var red = new Color(0.88f, 0.18f, 0.16f);

                var cv1 = new PaintCanvas(N, gBasePx);
                cv1.BeginStroke(); cv1.StampSegment(new Vector2(100, 200), new Vector2(400, 200), 40f, red, 1f, 0.7f, false); cv1.EndStroke();
                cv1.Apply(true);
                var rebuilt = PaintCanvas.ExtractLayer(cv1.Texture.GetPixels32(), gBasePx);
                foreach (var mode in new[] { "directo", "reconstruida" })
                {
                    var cv = mode == "directo" ? cv1 : new PaintCanvas(N, gBasePx, rebuilt);
                    cv.BeginStroke(); cv.StampSegment(new Vector2(250, 120), new Vector2(250, 280), 15f, gray, 1f, 0.7f, false); cv.EndStroke();
                    var trail = new System.Text.StringBuilder();
                    bool halo = false; bool redKept = true;
                    for (int x = 200; x <= 300; x += 4)
                    {
                        var px = cv.PixelAt(x, 200);
                        trail.Append($" {x}:({px.r},{px.g},{px.b},{px.a})");
                        // en el borde del trazo gris la mezcla debe ir de rojo a gris, nunca a transparente ni a blanco
                        if (px.a < 250 || (px.r > 215 && px.g > 100)) halo = true;
                    }
                    var far = cv.PixelAt(150, 200);
                    redKept = far.r > 200 && far.g < 80 && far.a > 250;
                    var mid = cv.PixelAt(250, 200);
                    Check($"gris sobre rojo ({mode}): el centro del trazo es gris, sin borrar el rojo de alrededor ni dejar halo",
                          mid.r > 140 && mid.r < 165 && Mathf.Abs(mid.r - mid.g) < 4 && mid.a == 255 && redKept && !halo, $"(centro {mid}, lejos {far}, recorrido:{trail})");
                }
            }

            // ---- El contenido de un archivo .scrapling
            {
                CreatureStore.Clear();
                AccessoryStore.Restore(new List<AccessoryData>());
                var shareFace = CardboardTextures.CreateTinted(new Color(0.9f, 0.4f, 0.3f), 512, 4);
                var srcPoly = Star();
                var src = CreatureStore.Add(srcPoly, shareFace, 0.3f, "Estrella");
                src.PaintLayerSize = 64;
                src.PaintLayer = new Color32[64 * 64];
                for (int i = 0; i < src.PaintLayer.Length; i += 7) src.PaintLayer[i] = new Color32(200, 30, 30, 255);
                var shareAcc = AccessoryStore.Add(Star(), "Ojo", CardboardTextures.CreateTinted(Color.white, 128, 2), 0.08f);
                var placement = new PlacedAccessory { Data = shareAcc, Position = new Vector3(0.2f, 1.1f, -0.1f), Rotation = Quaternion.Euler(0f, 0f, 30f), Scale = new Vector3(1.5f, 1.5f, 1f) };
                src.Accessories.Add(placement);
                src.Accessories.Add(new PlacedAccessory { Data = shareAcc, Position = new Vector3(-0.4f, 1.0f, -0.1f), Scale = Vector3.one });
                var srcFacePx = shareFace.GetPixels32();
                var srcLayerPx = (Color32[])src.PaintLayer.Clone();
                string srcId = src.Id, accId = shareAcc.Id;

                byte[] code = CreatureCode.EncodeBytes(src);

                // En "otra partida": mesa y bandeja vacías
                CreatureStore.Clear();
                AccessoryStore.Restore(new List<AccessoryData>());
                bool ok = CreatureCode.TryDecodeBytes(code, out var c1, out string err1);
                Check("datos: se lee de vuelta", ok && c1 != null, err1);
                if (ok)
                {
                    bool samePoly = c1.Polygon.Length == srcPoly.Count;
                    for (int i = 0; samePoly && i < srcPoly.Count; i++) samePoly = c1.Polygon[i] == srcPoly[i];
                    Check("datos: conserva nombre, grosor y silueta", c1.Name == "Estrella" && Mathf.Abs(c1.Thickness - 0.3f) < 1e-5f && samePoly);
                    Check("datos: es una criatura nueva (otro identificador, sin posición)", c1.Id != srcId && !c1.HasPosition);
                    var px = c1.Face.GetPixels32();
                    long diff = 0; for (int i = 0; i < px.Length; i++) diff += Mathf.Abs(px[i].r - srcFacePx[i].r) + Mathf.Abs(px[i].g - srcFacePx[i].g) + Mathf.Abs(px[i].b - srcFacePx[i].b);
                    float meanDiff = diff / (3f * px.Length);
                    Check("datos: la pintura vuelve igual (tamaño y colores)", c1.Face.width == 512 && px.Length == srcFacePx.Length && meanDiff < 3f, $"(diferencia media {meanDiff:0.00})");
                    bool sameLayer = c1.PaintLayer != null && c1.PaintLayerSize == 64 && c1.PaintLayer.Length == srcLayerPx.Length;
                    for (int i = 0; sameLayer && i < srcLayerPx.Length; i++) sameLayer = c1.PaintLayer[i].r == srcLayerPx[i].r && c1.PaintLayer[i].a == srcLayerPx[i].a;
                    Check("datos: la capa de pintura vuelve idéntica (se puede seguir editando)", sameLayer);
                    Check("datos: los accesorios vuelven, colocados igual, y el repetido se comparte",
                          c1.Accessories.Count == 2 && ReferenceEquals(c1.Accessories[0].Data, c1.Accessories[1].Data) && c1.Accessories[0].Data.Id == accId
                          && c1.Accessories[0].Data.Name == "Ojo" && c1.Accessories[0].Data.Face != null
                          && (c1.Accessories[0].Position - placement.Position).sqrMagnitude < 1e-8f && (c1.Accessories[0].Scale - placement.Scale).sqrMagnitude < 1e-8f
                          && Quaternion.Angle(c1.Accessories[0].Rotation, placement.Rotation) < 0.01f);
                    Check("datos: los accesorios que llegan no ensucian la bandeja", AccessoryStore.Library.Count == 0);

                    // Importarla otra vez en la misma partida reutiliza el accesorio que ya está
                    CreatureStore.AddExisting(c1);
                    bool ok2 = CreatureCode.TryDecodeBytes(code, out var c2, out _);
                    Check("datos: importar de nuevo reutiliza el accesorio existente y da otra criatura", ok2 && ReferenceEquals(c2.Accessories[0].Data, c1.Accessories[0].Data) && c2.Id != c1.Id);
                }

                // Datos malos: nunca lanzan excepciones, siempre dan un motivo
                var half = new byte[code.Length / 2];
                System.Array.Copy(code, half, half.Length);
                var changed = (byte[])code.Clone();
                for (int i = 300; i < 311; i++) changed[i] ^= 0x5A;
                var bad = new Dictionary<string, byte[]>
                {
                    ["vacío"] = new byte[0], ["texto cualquiera"] = System.Text.Encoding.UTF8.GetBytes("hola, esto no es una criatura"),
                    ["basura"] = new byte[24], ["cortado a la mitad"] = half, ["con un trozo cambiado"] = changed,
                };
                // Una "bomba": 40 MB de ceros que comprimen a casi nada
                using (var ms = new System.IO.MemoryStream())
                {
                    using (var gz = new System.IO.Compression.GZipStream(ms, System.IO.Compression.CompressionLevel.Optimal, true))
                        gz.Write(new byte[40 * 1024 * 1024], 0, 40 * 1024 * 1024);
                    bad["bomba de compresión"] = ms.ToArray();
                }
                foreach (var kv in bad)
                {
                    bool threw = false, accepted = false; string why = null;
                    try { accepted = CreatureCode.TryDecodeBytes(kv.Value, out var junk, out why); }
                    catch (System.Exception) { threw = true; }
                    Check($"datos inválidos ({kv.Key}): se rechazan con un motivo y sin errores", !threw && !accepted && !string.IsNullOrEmpty(why), $"({why})");
                }

                // ---- Archivos .scrapling
                string dirF = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "scrap_files_" + System.Guid.NewGuid().ToString("N"));
                try
                {
                    CreatureStore.Clear();
                    AccessoryStore.Restore(new List<AccessoryData>());
                    var fc = CreatureStore.Add(Star(), CardboardTextures.CreateTinted(new Color(0.3f, 0.7f, 0.4f), 256, 9), 0.25f, "Mi: bicho/raro?");
                    fc.PaintLayerSize = 32;
                    fc.PaintLayer = new Color32[32 * 32];
                    fc.PaintLayer[5] = new Color32(1, 2, 3, 255);
                    string f1 = CreatureCode.SaveToFile(fc, dirF), f2 = CreatureCode.SaveToFile(fc, dirF);
                    Check("archivo: nombre seguro (sin caracteres prohibidos) y extensión .scrapling",
                          f1 != null && System.IO.Path.GetFileName(f1) == "Mi bichoraro.scrapling", $"({(f1 == null ? "null" : System.IO.Path.GetFileName(f1))})");
                    Check("archivo: no pisa uno existente (agrega un número)", f2 != null && System.IO.Path.GetFileName(f2) == "Mi bichoraro (2).scrapling");
                    Check("archivo: la lista los encuentra", CreatureCode.ListFiles(dirF).Count == 2 && CreatureCode.ListFiles(dirF + "_noexiste").Count == 0);
                    bool okF = CreatureCode.TryLoadFile(f1, out var fl, out string errF);
                    Check("archivo: se lee de vuelta (nombre, capa de pintura, criatura nueva)",
                          okF && fl.Name == "Mi: bicho/raro?" && fl.PaintLayer != null && fl.PaintLayer[5].g == 2 && fl.Id != fc.Id && !fl.HasPosition, errF);

                    string junk = System.IO.Path.Combine(dirF, "basura.scrapling"), empty = System.IO.Path.Combine(dirF, "vacio.scrapling"), text = System.IO.Path.Combine(dirF, "texto.scrapling");
                    System.IO.File.WriteAllBytes(junk, new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16 });
                    System.IO.File.WriteAllBytes(empty, new byte[0]);
                    System.IO.File.WriteAllText(text, "esto es solo texto, no una criatura");
                    foreach (var kv in new Dictionary<string, string> { ["basura"] = junk, ["vacío"] = empty, ["texto"] = text, ["no existe"] = System.IO.Path.Combine(dirF, "nada.scrapling") })
                    {
                        bool threwF = false, acceptedF = false; string whyF = null;
                        try { acceptedF = CreatureCode.TryLoadFile(kv.Value, out var jf, out whyF); } catch (System.Exception) { threwF = true; }
                        Check($"archivo inválido ({kv.Key}): se rechaza con un motivo y sin errores", !threwF && !acceptedF && !string.IsNullOrEmpty(whyF), $"({whyF})");
                    }
                    // Vista previa (miniatura) dentro del archivo
                    bool peeked = CreatureCode.TryPeekFile(f1, out string peekName, out byte[] peekJpg);
                    var thumbTex = new Texture2D(2, 2);
                    bool thumbOk = peekJpg != null && thumbTex.LoadImage(peekJpg);
                    Check("miniatura: el archivo trae una vista previa de 80×80 y su nombre se lee sin abrir la criatura",
                          peeked && peekName == "Mi: bicho/raro?" && thumbOk && thumbTex.width == CreatureCode.ThumbSize && thumbTex.height == CreatureCode.ThumbSize, $"({peekJpg?.Length} bytes)");
                    if (thumbOk)
                    {
                        Color mid = thumbTex.GetPixel(CreatureCode.ThumbSize / 2, CreatureCode.ThumbSize / 2), corner = thumbTex.GetPixel(1, 1);
                        Check("miniatura: el cuerpo se ve con su color y las esquinas son el fondo oscuro", mid.g > mid.r && mid.g > mid.b && corner.r < 0.25f && corner.g < 0.25f,
                              $"(centro {mid}, esquina {corner})");
                    }
                    Object.DestroyImmediate(thumbTex);
                    Check("miniatura: no cuesta mucho (menos de 12 KB)", peekJpg != null && peekJpg.Length < 12 * 1024);

                    // Con accesorios: aparecen en la vista previa (cambia respecto de la criatura sin ellos)
                    var accT = AccessoryStore.Add(Star(), "Ojo", CardboardTextures.CreateTinted(new Color(0.9f, 0.1f, 0.1f), 64, 3), 0.08f);
                    byte[] without = CreatureCode.BuildThumbnail(fc);
                    fc.Accessories.Add(new PlacedAccessory { Data = accT, Position = new Vector3(0f, 0.2f, -0.2f), Scale = Vector3.one * 0.6f });
                    byte[] withAcc = CreatureCode.BuildThumbnail(fc);
                    var tA = new Texture2D(2, 2); var tB = new Texture2D(2, 2); tA.LoadImage(without); tB.LoadImage(withAcc);
                    Color ca = tA.GetPixel(40, 44), cb = tB.GetPixel(40, 44);
                    Check("miniatura: los accesorios se dibujan encima del cuerpo", cb.r > 0.5f && cb.g < 0.35f && Mathf.Abs(ca.r - cb.r) > 0.2f, $"(sin {ca}, con {cb})");
                    // Un accesorio DETRÁS del cuerpo (Z positivo, como una capa o una aguja) queda tapado por él
                    fc.Accessories.Clear();
                    fc.Accessories.Add(new PlacedAccessory { Data = accT, Position = new Vector3(0f, 0.2f, 0.2f), Scale = Vector3.one * 0.6f });
                    var tC = new Texture2D(2, 2); tC.LoadImage(CreatureCode.BuildThumbnail(fc));
                    Color cc = tC.GetPixel(40, 44);
                    Check("miniatura: un accesorio detrás del cuerpo queda tapado por él (no se dibuja encima)", Mathf.Abs(cc.r - ca.r) < 0.08f && Mathf.Abs(cc.g - ca.g) < 0.08f, $"(sin {ca}, detrás {cc})");
                    Object.DestroyImmediate(tA); Object.DestroyImmediate(tB); Object.DestroyImmediate(tC);
                    fc.Accessories.Clear();

                    // Archivos de la versión 2 (miniatura mal ordenada): se leen, pero su miniatura se ignora para rehacerla
                    string v2 = System.IO.Path.Combine(dirF, "v2.scrapling");
                    using (var ms = new System.IO.MemoryStream())
                    {
                        using (var gz = new System.IO.Compression.GZipStream(ms, System.IO.Compression.CompressionLevel.Optimal, true))
                        using (var bw = new System.IO.BinaryWriter(gz, System.Text.Encoding.UTF8))
                        {
                            bw.Write((byte)2); bw.Write(4); bw.Write(new byte[] { 1, 2, 3, 4 }); bw.Write("Dos"); bw.Write(0.25f);
                            var sq = new[] { new Vector2(0, 0), new Vector2(3, 0), new Vector2(3, 3), new Vector2(0, 3) };
                            bw.Write(sq.Length); foreach (var q in sq) { bw.Write(q.x); bw.Write(q.y); }
                            bw.Write((byte)0); bw.Write(false); bw.Write(0); bw.Write(0);
                        }
                        System.IO.File.WriteAllBytes(v2, ms.ToArray());
                    }
                    Check("archivo de la versión 2: se importa y su miniatura vieja se ignora", CreatureCode.TryLoadFile(v2, out var dos, out _) && dos.Name == "Dos" && CreatureCode.TryPeekFile(v2, out string dosName, out byte[] dosThumb) && dosName == "Dos" && dosThumb == null);

                    // Archivos de la versión 1 (sin miniatura) se siguen leyendo
                    string v1 = System.IO.Path.Combine(dirF, "viejo.scrapling");
                    using (var ms = new System.IO.MemoryStream())
                    {
                        using (var gz = new System.IO.Compression.GZipStream(ms, System.IO.Compression.CompressionLevel.Optimal, true))
                        using (var bw = new System.IO.BinaryWriter(gz, System.Text.Encoding.UTF8))
                        {
                            bw.Write((byte)1); bw.Write("Viejito"); bw.Write(0.25f);
                            var sq = new[] { new Vector2(0, 0), new Vector2(3, 0), new Vector2(3, 3), new Vector2(0, 3) };
                            bw.Write(sq.Length); foreach (var q in sq) { bw.Write(q.x); bw.Write(q.y); }
                            bw.Write((byte)0); bw.Write(false); bw.Write(0); bw.Write(0);
                        }
                        System.IO.File.WriteAllBytes(v1, ms.ToArray());
                    }
                    bool v1Ok = CreatureCode.TryLoadFile(v1, out var viejo, out string v1Err);
                    bool v1Peek = CreatureCode.TryPeekFile(v1, out string v1Name, out byte[] v1Thumb);
                    Check("archivo viejo (sin miniatura): se importa y el encabezado no trae vista previa", v1Ok && viejo.Name == "Viejito" && v1Peek && v1Name == "Viejito" && v1Thumb == null, v1Err);

                    // ...pero se le dibuja una al listarlo, sin tocar el archivo ni los accesorios que ya existen
                    long v1Size = new System.IO.FileInfo(v1).Length;
                    byte[] generated = CreatureCode.BuildThumbnailFromFile(v1);
                    var tG = new Texture2D(2, 2);
                    bool genOk = generated != null && tG.LoadImage(generated) && tG.width == CreatureCode.ThumbSize;
                    Object.DestroyImmediate(tG);
                    Check("archivo viejo: se le dibuja la vista previa sin modificar el archivo", genOk && new System.IO.FileInfo(v1).Length == v1Size && CreatureCode.BuildThumbnailFromFile(System.IO.Path.Combine(dirF, "nada.scrapling")) == null);

                    fc.Accessories.Add(new PlacedAccessory { Data = accT, Position = new Vector3(0f, 0.2f, -0.2f), Scale = Vector3.one * 0.6f });
                    string withAccFile = CreatureCode.SaveToFile(fc, dirF);
                    fc.Accessories.Clear();
                    byte[] fromFile = CreatureCode.BuildThumbnailFromFile(withAccFile);
                    Check("archivo viejo: dibujar la vista previa no libera los accesorios que ya existen", fromFile != null && accT.Face != null);

                    int before = CreatureCode.ListFiles(dirF).Count;
                    Check("archivo: borrarlo lo saca de la lista", CreatureCode.DeleteFile(f2) && !System.IO.File.Exists(f2) && CreatureCode.ListFiles(dirF).Count == before - 1);

                    Check("archivo: un nombre vacío o solo de símbolos cae al nombre por defecto",
                          CreatureCode.SafeFileName("  ") == CreatureStore.DefaultName && CreatureCode.SafeFileName("???") == CreatureStore.DefaultName && CreatureCode.SafeFileName(new string('a', 80)).Length == 40);
                }
                finally { try { System.IO.Directory.Delete(dirF, true); } catch { } }
                CreatureStore.Clear();
                AccessoryStore.Restore(new List<AccessoryData>());
            }

            // Decoraciones: media silueta reflejada y dos láminas ranuradas en cruz
            {
                // Media figura a pulso: de abajo (casi sobre el eje) a arriba, con temblor.
                var stroke = new List<Vector2>();
                var corners = new[] { new Vector2(0.4f, 0f), new Vector2(0.7f, 2f), new Vector2(2.5f, 2.4f), new Vector2(1.6f, 4.5f), new Vector2(0.5f, 6f) };
                for (int i = 0; i + 1 < corners.Length; i++)
                    for (int k = 0; k < 20; k++)
                        stroke.Add(Vector2.Lerp(corners[i], corners[i + 1], k / 20f) + new Vector2(0.015f * Mathf.Sin(k * 1.7f), 0f));
                stroke.Add(corners[corners.Length - 1]);

                bool ok = SymmetricShape.TryHalf(stroke, 0.3f, 0.2f, 0.03f, 0.3f, out var half, out string err);
                Check("decoración: cierra la media silueta", ok, err);
                if (ok)
                {
                    bool ends = half[0].x == 0f && half[half.Count - 1].x == 0f && half[0].y < half[half.Count - 1].y;
                    bool inner = true;
                    for (int i = 1; i + 1 < half.Count; i++) inner &= half[i].x >= 0.3f - 1e-4f && half[i].y >= 0.2f - 1e-4f;
                    Check("decoración: puntas sobre el eje, sin cruzarlo y con el pie plano", ends && inner);

                    var full = SymmetricShape.Full(half);
                    float fullArea = PolygonUtils.SignedArea(full);
                    Check("decoración: la silueta entera es simple, antihoraria y el doble de la media",
                          PolygonUtils.IsSimple(full) && Mathf.Abs(fullArea - 2f * PolygonUtils.SignedArea(half)) < 0.01f, $"({fullArea:0.00})");

                    var reversed = new List<Vector2>(stroke);
                    reversed.Reverse();
                    bool okR = SymmetricShape.TryHalf(reversed, 0.3f, 0.2f, 0.03f, 0.3f, out var halfR, out _);
                    Check("decoración: dibujarla de arriba hacia abajo da lo mismo",
                          okR && Mathf.Abs(PolygonUtils.SignedArea(SymmetricShape.Full(halfR)) - fullArea) < 0.15f);

                    var data = DecorationStore.FromHalf(half);
                    var shape = SymmetricShape.Full(data.Half);
                    Rect b = PolygonUtils.Bounds(shape);
                    Check("decoración: queda del tamaño de la mesa, centrada y apoyada",
                          Mathf.Abs(Mathf.Max(b.width, b.height) - DecorationStore.StandardSize) < 1e-2f && Mathf.Abs(b.yMin) < 1e-3f && Mathf.Abs(b.center.x) < 1e-3f);

                    for (int part = 0; part < 2; part++)
                    {
                        var slot = SymmetricShape.Slotted(data.Half, part == 0, data.Thickness);
                        var tris = PolygonUtils.Triangulate(slot);
                        float area = 0f;
                        for (int t = 0; t < tris.Length; t += 3)
                            area += PolygonUtils.Cross(slot[tris[t + 1]] - slot[tris[t]], slot[tris[t + 2]] - slot[tris[t]]) * 0.5f;
                        float removed = PolygonUtils.SignedArea(shape) - PolygonUtils.SignedArea(slot);
                        float expected = data.Thickness * b.height * 0.5f;
                        Check($"decoración: lámina {part + 1} con su ranura (simple, triangulable y del ancho del cartón)",
                              PolygonUtils.IsSimple(slot) && Mathf.Abs(area - PolygonUtils.SignedArea(slot)) < 0.01f && Mathf.Abs(removed - expected) < expected * 0.25f,
                              $"(quitado={removed:0.00}, esperado={expected:0.00})");
                    }
                    // La ranura de una está arriba y la de la otra abajo: se encastran sin pisarse.
                    var topSlot = SymmetricShape.Slotted(data.Half, true, data.Thickness);
                    var bottomSlot = SymmetricShape.Slotted(data.Half, false, data.Thickness);
                    var high = new Vector2(0f, b.height * 0.75f);
                    var low = new Vector2(0f, b.height * 0.25f);
                    Check("decoración: las ranuras se complementan",
                          PolygonUtils.DistanceToPolygon(topSlot, high) > 0f && PolygonUtils.DistanceToPolygon(topSlot, low) == 0f &&
                          PolygonUtils.DistanceToPolygon(bottomSlot, low) > 0f && PolygonUtils.DistanceToPolygon(bottomSlot, high) == 0f);

                    var f = new CutFollower(half, true);
                    f.Begin(half[0]);
                    for (int i = 0; i + 1 < half.Count; i++)
                        for (int k = 0; k <= 30; k++) f.Step(Vector2.Lerp(half[i], half[i + 1], k / 30f), 1f, 1f / 60f, 25f);
                    for (int k = 0; k < 30; k++) f.Step(half[half.Count - 1], 1f, 1f / 60f, 25f);
                    Check("decoración: el cúter corta la línea abierta de una punta a la otra", f.ReachedEnd(0.5f) && f.End == half[half.Count - 1],
                          $"(falta={f.Remaining:0.00} de {f.Length:0.00})");

                    DecorationStore.Clear();
                    data.HasPosition = true;
                    data.Position = new Vector3(2f, 0f, -1f);
                    data.Yaw = 45f;
                    DecorationStore.Add(data);
                    string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "scrap_deco_" + System.Guid.NewGuid().ToString("N"));
                    try
                    {
                        SaveSystem.SaveTo(dir);
                        DecorationStore.Clear();
                        SaveSystem.LoadFrom(dir);
                        var back = DecorationStore.Count == 1 ? DecorationStore.All[0] : null;
                        Check("decoración: se guarda y se carga con su forma, lugar y giro",
                              back != null && back.Half.Length == data.Half.Length && back.HasPosition && back.Position.x == 2f && Mathf.Abs(back.Yaw - 45f) < 1e-3f);
                    }
                    finally { try { System.IO.Directory.Delete(dir, true); } catch { } }
                    DecorationStore.Clear();

                    // Pintura: de recién cortada a la mesa, guardada y repintada.
                    DecorationDraft.SetCut(half, 1f);
                    Check("decoración: recién cortada queda en borrador, fuera de la mesa", DecorationDraft.IsNew && DecorationStore.Count == 0 && !ActiveWork.IsDecoration);
                    DecorationDraft.Painting = true;
                    Check("decoración: la pantalla de pintura trabaja con su contorno entero",
                          ActiveWork.IsDecoration && ActiveWork.HasShape && ActiveWork.Shape.Count == DecorationDraft.Piece.Half.Length * 2 - 2);

                    var layer = new Color32[64 * 64];
                    for (int i = 0; i < 200; i++) layer[i] = new Color32(200, 30, 30, 255);
                    var drawn = new Texture2D(64, 64, TextureFormat.RGBA32, false);
                    ActiveWork.SavePaint(layer, 64, drawn);
                    var painted = DecorationDraft.Piece;
                    DecorationDraft.Finish();
                    Check("decoración: al confirmar llega a la mesa con su pintura",
                          DecorationStore.Count == 1 && painted.Face != null && painted.Face != drawn && painted.PaintLayer != null && painted.PaintLayerSize == 64);

                    string paintDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "scrap_decop_" + System.Guid.NewGuid().ToString("N"));
                    try
                    {
                        SaveSystem.SaveTo(paintDir);
                        SaveSystem.LoadFrom(paintDir);
                        var back = DecorationStore.Count == 1 ? DecorationStore.All[0] : null;
                        var backLayer = back != null ? back.LoadLayer(out int backSize) : null;
                        Check("decoración: la pintura se guarda y se carga", back != null && back.Face != null && backLayer != null && backLayer[0].r == 200);

                        if (back != null)
                        {
                            DecorationDraft.BeginRepaint(back);
                            bool resumed = !DecorationDraft.IsNew && ActiveWork.IsDecoration && ActiveWork.PaintLayer != null && ActiveWork.PaintSize == 64;
                            var before = back.Face;
                            DecorationDraft.Clear();                              // cancelar
                            Check("decoración: repintar retoma la capa y cancelar no la toca", resumed && back.Face == before && back.LoadLayer(out _) != null);

                            DecorationDraft.BeginRepaint(back);
                            var blank = new Texture2D(64, 64, TextureFormat.RGBA32, false);
                            ActiveWork.SavePaint(new Color32[64 * 64], 64, blank);
                            DecorationDraft.Finish();
                            Check("decoración: borrar toda la pintura la deja en cartón liso",
                                  DecorationStore.Count == 1 && back.Face == null && back.LoadLayer(out _) == null);
                            Object.DestroyImmediate(blank);
                        }
                    }
                    finally { try { System.IO.Directory.Delete(paintDir, true); } catch { } }
                    Object.DestroyImmediate(drawn);
                    DecorationStore.Clear();

                    // Las dos láminas llevan la textura en el mismo sitio (si no, la ranura la correría).
                    {
                        var holder = new GameObject("TestPaintedDecoration");
                        var mat = CardboardTextures.LitMaterial(null);
                        var view = DecorationView.Build(data, holder.transform, mat, mat, 0);
                        Rect area = PolygonUtils.Bounds(SymmetricShape.Full(data.Half));
                        float scaleUv = 1f / Mathf.Max(area.width, area.height);
                        bool same = true;
                        foreach (var mf in view.GetComponentsInChildren<MeshFilter>())
                        {
                            var v = mf.sharedMesh.vertices;
                            var uv = mf.sharedMesh.uv;
                            foreach (int i in mf.sharedMesh.GetIndices(0))
                                same &= Vector2.Distance(uv[i], new Vector2(v[i].x - area.xMin, v[i].y - area.yMin) * scaleUv) < 1e-4f;
                        }
                        Check("decoración: la pintura cae igual en las dos láminas", same);
                        Object.DestroyImmediate(holder);
                    }

                    var root = new GameObject("TestDecorationRoot");
                    var go = new GameObject("TestDecoration");
                    go.transform.SetParent(root.transform, false);
                    var actor = go.AddComponent<DecorationActor>();
                    var plain = CardboardTextures.LitMaterial(null);
                    data.Yaw = 0f;
                    actor.Init(data, 2f, 0.5f, plain, plain, false);
                    var second = go.transform.Find("Decoration/Part1");
                    Check("decoración: dos láminas a 90° con colisión",
                          go.GetComponentsInChildren<MeshCollider>().Length == 2 && second != null && Mathf.Abs(second.localEulerAngles.y - 90f) < 0.1f && !actor.Assembling);
                    actor.Footprint(0, out Vector2 a0, out Vector2 a1);
                    actor.Footprint(1, out Vector2 c0, out Vector2 c1);
                    Check("decoración: su huella en la mesa es una cruz", DecorationActor.SegmentDistance(a0, a1, c0, c1) == 0f && Vector2.Distance(a0, a1) > 0.2f);
                    Object.DestroyImmediate(root);
                }

                // Figura con base: una sola lámina, desparejada (un banderín: el palo a la izquierda).
                {
                    var corners2 = new[] { new Vector2(1f, 0f), new Vector2(1.6f, 0f), new Vector2(1.6f, 3f), new Vector2(4.6f, 3.8f),
                                           new Vector2(1.6f, 5f), new Vector2(1f, 5f) };
                    var drawn = PolygonUtils.Resample(corners2, 0.06f);
                    var flattened = StandeeShape.FlattenFoot(drawn);
                    Rect fb = PolygonUtils.Bounds(flattened);
                    StandeeShape.Foot(flattened, out float fl, out float fr);
                    Check("con base: se aplana el pie sin cambiar el comienzo del trazo",
                          Mathf.Abs(fb.yMin - 0.25f) < 1e-3f && Mathf.Abs(flattened[0].x - drawn[0].x) < 1e-3f && fr - fl > 0.55f);

                    bool cleanOk = PolygonUtils.TryClean(flattened, 0.03f, 0.3f, out var cut, out string cutError);
                    Check("con base: el recorte es válido", cleanOk, cutError);
                    var data = DecorationStore.FromOutline(cut);
                    Rect ob = PolygonUtils.Bounds(data.Outline);
                    StandeeShape.Foot(data.Outline, out float left, out float right);
                    Check("con base: queda del tamaño de la mesa, apoyada y con el pie en el centro",
                          data.Based && Mathf.Abs(Mathf.Max(ob.width, ob.height) - DecorationStore.StandardSize) < 0.15f && Mathf.Abs(ob.yMin) < 1e-3f &&
                          Mathf.Abs(left + right) < 0.1f, $"(pie de {left:0.00} a {right:0.00})");
                    Check("con base: el disco tapa el pie", data.BaseRadius > (right - left) * 0.5f + 0.2f, $"(radio={data.BaseRadius:0.00})");

                    var root = new GameObject("TestStandeeRoot");
                    var go = new GameObject("TestStandee");
                    go.transform.SetParent(root.transform, false);
                    var actor = go.AddComponent<DecorationActor>();
                    var mat = CardboardTextures.LitMaterial(null);
                    data.Yaw = 0f;
                    actor.Init(data, 2f, 0.5f, mat, mat, false);
                    var disc = go.transform.Find("Decoration/Part0");
                    var figure = go.transform.Find("Decoration/Part1");
                    Bounds discBounds = disc.GetComponent<Renderer>().bounds, figureBounds = figure.GetComponent<Renderer>().bounds;
                    Check("con base: disco acostado sobre la mesa y la figura de pie encima",
                          Mathf.Abs(discBounds.min.y - 2f) < 1e-2f && discBounds.size.y < discBounds.size.x * 0.3f &&
                          Mathf.Abs(discBounds.size.x - discBounds.size.z) < 0.05f && figureBounds.min.y > 2f && figureBounds.min.y < discBounds.max.y,
                          $"(disco {discBounds.size}, figura desde {figureBounds.min.y:0.000})");
                    actor.Footprint(1, out Vector2 c0, out Vector2 c1);
                    actor.Footprint(0, out Vector2 s0, out Vector2 s1);
                    Check("con base: ocupa el disco y la lámina",
                          c0 == c1 && Mathf.Abs(actor.Radius(1) - data.BaseRadius * 0.5f) < 1e-4f && s1.x - s0.x > 0.5f && s1.x > -s0.x + 0.3f);
                    Object.DestroyImmediate(root);

                    DecorationStore.Clear();
                    DecorationStore.Add(data);
                    DecorationStore.Add(DecorationStore.FromHalf(new[] { new Vector2(0f, 0f), new Vector2(2f, 1f), new Vector2(0f, 4f) }));
                    string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "scrap_base_" + System.Guid.NewGuid().ToString("N"));
                    try
                    {
                        SaveSystem.SaveTo(dir);
                        DecorationStore.Clear();
                        SaveSystem.LoadFrom(dir);
                        Check("con base: se guarda y se carga junto a una en cruz",
                              DecorationStore.Count == 2 && DecorationStore.All[0].Based && DecorationStore.All[0].Outline.Length == data.Outline.Length &&
                              !DecorationStore.All[1].Based && DecorationStore.All[1].Half.Length == 3);
                    }
                    finally { try { System.IO.Directory.Delete(dir, true); } catch { } }
                    DecorationStore.Clear();

                    DecorationDraft.SetCutOutline(cut);
                    DecorationDraft.Painting = true;
                    Check("con base: se pinta su contorno", ActiveWork.IsDecoration && ActiveWork.Shape.Count == DecorationDraft.Piece.Outline.Length);
                    DecorationDraft.Clear();
                }

                var flat = new List<Vector2>();
                for (int i = 0; i <= 20; i++) flat.Add(new Vector2(0.5f + i * 0.2f, 1f));
                Check("decoración: rechaza un trazo que no sube", !SymmetricShape.TryHalf(flat, 0.3f, 0.2f, 0.03f, 0.3f, out _, out _));
            }

            // ---- huecos en accesorios y packs
            {
                System.Func<float, float, float, Vector2[]> ring = (cx, cy, r) =>
                {
                    var h = new Vector2[24];
                    for (int i = 0; i < h.Length; i++)
                    {
                        float a = i / 24f * Mathf.PI * 2f;
                        h[i] = new Vector2(cx + Mathf.Cos(a) * r, cy + Mathf.Sin(a) * r);
                    }
                    return h;
                };
                var box = new List<Vector2> { new(-2, -1), new(2, -1), new(2, 1), new(-2, 1) };
                var two = new List<Vector2[]> { ring(-1f, 0f, 0.6f), ring(1f, 0f, 0.6f), ring(0f, 0.6f, 0.2f) };
                var merged = PolygonUtils.Bridge(box, two);
                var tris = PolygonUtils.Triangulate(merged);
                float area = 0f, want = Mathf.Abs(PolygonUtils.SignedArea(box));
                foreach (var h in two) want -= Mathf.Abs(PolygonUtils.SignedArea(h));
                bool inHole = false;
                for (int t = 0; t < tris.Length; t += 3)
                {
                    Vector2 a = merged[tris[t]], b = merged[tris[t + 1]], c = merged[tris[t + 2]];
                    area += Mathf.Abs(PolygonUtils.Cross(b - a, c - a)) * 0.5f;
                    if (!PolygonUtils.InShape(box, two, (a + b + c) / 3f) && Mathf.Abs(PolygonUtils.Cross(b - a, c - a)) > 1e-4f) inHole = true;
                }
                Check("huecos: la malla cubre justo el cartón que queda", Mathf.Abs(area - want) < 0.01f && !inHole, $"({area:0.000} de {want:0.000})");

                AccessoryStore.Restore(new List<AccessoryData>());
                CreatureStore.Clear();
                AccessoryStore.GiveExamples();
                var glasses = AccessoryStore.Library[2];
                Check("huecos: los lentes redondos tienen dos", AccessoryStore.Library.Count == 4 && glasses.Holes != null && glasses.Holes.Count == 2);
                var outline = new List<Vector2>(glasses.Polygon);
                var ringG = PolygonUtils.Bridge(outline, glasses.Holes);
                var trisG = PolygonUtils.Triangulate(ringG);
                float areaG = 0f, wantG = Mathf.Abs(PolygonUtils.SignedArea(outline));
                foreach (var h in glasses.Holes) wantG -= Mathf.Abs(PolygonUtils.SignedArea(h));
                for (int t = 0; t < trisG.Length; t += 3)
                    areaG += Mathf.Abs(PolygonUtils.Cross(ringG[trisG[t + 1]] - ringG[trisG[t]], ringG[trisG[t + 2]] - ringG[trisG[t]])) * 0.5f;
                Check("huecos: malla de los lentes redondos", Mathf.Abs(areaG - wantG) < 0.002f, $"({areaG:0.0000} de {wantG:0.0000})");

                var pack = new AccessoryPack { Name = "Cara", Anchor = new Vector2(0.05f, 0.5f) };
                pack.Items.Add(new PackItem { Data = glasses, Offset = new Vector2(0f, 0.3f), Lift = 0.15f, Scale = Vector3.one * 1.3f });
                pack.Items.Add(new PackItem { Data = AccessoryStore.Library[3], Offset = new Vector2(0f, -0.4f), Lift = 0.16f, Back = true, Scale = Vector3.one });
                AccessoryStore.Packs.Add(pack);
                var thumb = AccessoryThumb.BuildPack(pack);
                Check("packs: miniatura", thumb != null);
                AccessoryStore.RemoveFromLibrary(glasses);
                Check("packs: una pieza borrada de la bandeja sigue en el pack", glasses.Face != null && AccessoryStore.IsInUse(glasses));

                var body = new List<Vector2> { new(-1, 0), new(1, 0), new(1, 2), new(-1, 2) };
                var wearer = CreatureStore.Add(body, null, 0.25f, "Lentudo");
                wearer.Accessories.Add(new PlacedAccessory { Data = glasses, Position = new Vector3(0f, 1f, -0.2f), Scale = Vector3.one });
                var bytes = CreatureCode.EncodeBytes(wearer);

                string dir = Path.Combine(Path.GetTempPath(), "cp_huecos_" + System.Guid.NewGuid().ToString("N"));
                string wantId = pack.Id;
                SaveSystem.SaveTo(dir);
                AccessoryStore.Restore(new List<AccessoryData>());
                CreatureStore.Clear();
                SaveSystem.LoadFrom(dir);
                var back = AccessoryStore.Packs.Count == 1 ? AccessoryStore.Packs[0] : null;
                Check("guardado: el pack vuelve con sus piezas", back != null && back.Id == wantId && back.Name == "Cara" && back.Items.Count == 2 &&
                      back.Items[1].Back && Mathf.Abs(back.Items[0].Scale.x - 1.3f) < 1e-4f && Mathf.Abs(back.Anchor.y - 0.5f) < 1e-4f);
                Check("guardado: los huecos vuelven", back != null && back.Items[0].Data.Holes != null && back.Items[0].Data.Holes.Count == 2);
                Directory.Delete(dir, true);

                AccessoryStore.Restore(new List<AccessoryData>());
                CreatureStore.Clear();
                Check("archivo: los huecos viajan con la criatura", CreatureCode.TryDecodeBytes(bytes, out var got, out var why) &&
                      got.Accessories.Count == 1 && got.Accessories[0].Data.Holes != null && got.Accessories[0].Data.Holes.Count == 2, why);
                AccessoryStore.Restore(new List<AccessoryData>());
            }

            // ---- accesorios de piezas sueltas, huecos en piezas ya hechas y vuelta a la bandeja
            {
                AccessoryStore.Restore(new List<AccessoryData>());
                CreatureStore.Clear();
                var left = new List<Vector2> { new(-3, 0), new(-2, 0), new(-2.5f, 2) };
                var right = new[] { new Vector2(2, 0), new Vector2(3, 0), new Vector2(2.5f, 2) };
                var horns = AccessoryStore.Add(left, "Cuernos", null, 0.1f, null, new List<Vector2[]> { right });
                Rect hb = PolygonUtils.Bounds(horns.Polygon, horns.Parts);
                Check("piezas: se centran juntas y conservan su lugar", horns.Parts != null && horns.Parts.Count == 1 &&
                      Mathf.Abs(hb.width - 1f) < 1e-4f && hb.center.magnitude < 1e-4f &&
                      PolygonUtils.Bounds(horns.Polygon).xMax < 0f && PolygonUtils.Bounds(horns.Parts[0]).xMin > 0f);
                var mesh = CardboardMeshBuilder.Build(horns.Polygon, horns.Thickness, parts: horns.Parts);
                Check("piezas: una sola malla con las dos", mesh.GetIndexCount(0) == 6 && mesh.GetIndexCount(2) == 6 && mesh.GetIndexCount(1) == 36,
                      $"({mesh.GetIndexCount(0)}, {mesh.GetIndexCount(1)}, {mesh.GetIndexCount(2)})");

                var holePts = new Vector2[8];
                Vector2 mid = (horns.Parts[0][0] + horns.Parts[0][1] + horns.Parts[0][2]) / 3f;
                for (int i = 0; i < 8; i++) holePts[i] = mid + new Vector2(Mathf.Cos(i * Mathf.PI / 4f), Mathf.Sin(i * Mathf.PI / 4f)) * 0.03f;
                horns = AccessoryStore.ApplyEdit(horns, null, "Cuernos", null, horns.Thickness, horns.Polygon, horns.Parts, new List<Vector2[]> { holePts });
                var holed = CardboardMeshBuilder.Build(horns.Polygon, horns.Thickness, holes: horns.Holes, parts: horns.Parts);
                float faceArea = 0f;
                var mv = holed.vertices; var mt = holed.GetTriangles(0);
                for (int t = 0; t < mt.Length; t += 3) faceArea += Vector3.Cross(mv[mt[t + 1]] - mv[mt[t]], mv[mt[t + 2]] - mv[mt[t]]).magnitude * 0.5f;
                float wanted = Mathf.Abs(PolygonUtils.SignedArea(horns.Polygon)) + Mathf.Abs(PolygonUtils.SignedArea(horns.Parts[0])) - Mathf.Abs(PolygonUtils.SignedArea(holePts));
                Check("huecos en una pieza ya hecha: se abren en la que corresponde", Mathf.Abs(faceArea - wanted) < 1e-4f,
                      $"({faceArea:0.0000} de {wanted:0.0000})");

                var body = new List<Vector2> { new(-1, 0), new(1, 0), new(1, 2), new(-1, 2) };
                var wearer = CreatureStore.Add(body, null, 0.25f, "Cornudo");
                wearer.Accessories.Add(new PlacedAccessory { Data = horns, Position = new Vector3(0f, 2f, -0.2f), Scale = Vector3.one });
                var bytes = CreatureCode.EncodeBytes(wearer);

                string dir = Path.Combine(Path.GetTempPath(), "cp_piezas_" + System.Guid.NewGuid().ToString("N"));
                AccessoryStore.RemoveFromLibrary(horns);
                Check("bandeja: quitar un accesorio puesto lo deja en la criatura", !AccessoryStore.InLibrary(horns) && AccessoryStore.IsInUse(horns));
                Check("bandeja: se puede devolver", AccessoryStore.AddToLibrary(horns) && AccessoryStore.InLibrary(horns) && horns.Thumb != null && !AccessoryStore.AddToLibrary(horns));
                SaveSystem.SaveTo(dir);
                AccessoryStore.Restore(new List<AccessoryData>());
                CreatureStore.Clear();
                SaveSystem.LoadFrom(dir);
                var again = AccessoryStore.Library.Count == 1 ? AccessoryStore.Library[0] : null;
                Check("guardado: vuelven las piezas sueltas y sus huecos", again != null && again.Parts != null && again.Parts.Count == 1 && again.Holes != null && again.Holes.Count == 1);
                Directory.Delete(dir, true);

                AccessoryStore.Restore(new List<AccessoryData>());
                CreatureStore.Clear();
                Check("archivo: las piezas sueltas viajan con la criatura", CreatureCode.TryDecodeBytes(bytes, out var got, out var why) &&
                      got.Accessories.Count == 1 && got.Accessories[0].Data.Parts != null && got.Accessories[0].Data.Parts.Count == 1 &&
                      got.Accessories[0].Data.Holes.Count == 1, why);
                AccessoryStore.Restore(new List<AccessoryData>());
                CreatureStore.Clear();
            }

            // ---- recortes libres: huecos, muescas, piezas partidas y miles de casos al azar
            {
                static Vector2[] Box(float x0, float y0, float x1, float y1) => new[] { new Vector2(x0, y0), new Vector2(x1, y0), new Vector2(x1, y1), new Vector2(x0, y1) };
                static float MeshArea(Mesh m)
                {
                    var v = m.vertices; var t = m.GetTriangles(0);
                    float a = 0f;
                    for (int i = 0; i < t.Length; i += 3) a += Vector3.Cross(v[t[i + 1]] - v[t[i]], v[t[i + 2]] - v[t[i]]).magnitude * 0.5f;
                    return a;
                }
                static int Outer(List<Vector2[]> l) => l.FindAll(p => PolygonUtils.SignedArea(p) > 0f).Count;
                var square = new List<Vector2[]> { Box(-2, -2, 2, 2) };

                Check("recorte: dentro queda un hueco", PolygonClip.Subtract(square, Box(-1, -1, 1, 1), 0.01f, out var ring) && ring.Count == 2 && Outer(ring) == 1 &&
                      Mathf.Abs(PolygonClip.Area(ring) - 12f) < 1e-3f);
                Check("recorte: por el borde queda una muesca", PolygonClip.Subtract(square, Box(1, -0.5f, 3, 0.5f), 0.01f, out var notch) && notch.Count == 1 &&
                      Mathf.Abs(PolygonClip.Area(notch) - 15f) < 1e-3f);
                Check("recorte: de lado a lado parte la pieza en dos", PolygonClip.Subtract(square, Box(-0.5f, -3, 0.5f, 3), 0.01f, out var halves) && Outer(halves) == 2 &&
                      halves.Count == 2 && Mathf.Abs(PolygonClip.Area(halves) - 12f) < 1e-3f);
                Check("recorte: justo sobre el borde y las esquinas también sale", PolygonClip.Subtract(square, Box(0, -2, 2, 2), 0.01f, out var half) && half.Count == 1 &&
                      Mathf.Abs(PolygonClip.Area(half) - 8f) < 0.02f, half == null ? "" : $"({half.Count}, {PolygonClip.Area(half):0.000})");
                Check("recorte: puede llevarse toda la pieza", PolygonClip.Subtract(square, Box(-3, -3, 3, 3), 0.01f, out var none) && none.Count == 0);
                Check("recorte: lejos no cambia nada", PolygonClip.Subtract(square, Box(5, 5, 6, 6), 0.01f, out var same) && same.Count == 1 && Mathf.Abs(PolygonClip.Area(same) - 16f) < 1e-3f);

                var random = new System.Random(2024);
                float Rand(float a, float b) => a + (float)random.NextDouble() * (b - a);
                int cases = 0, broken = 0, wrong = 0, badMesh = 0;
                float worst = 0f;
                for (int run = 0; run < 300; run++)
                {
                    var shape = new List<Vector2[]> { Box(-4, -3, 4, 3) };
                    for (int step = 0; step < 6; step++)
                    {
                        int n = random.Next(3, 24);
                        var c = new Vector2(Rand(-4.5f, 4.5f), Rand(-3.5f, 3.5f));
                        float radius = Rand(0.3f, 2.2f);
                        var cut = new Vector2[n];
                        for (int i = 0; i < n; i++)
                        {
                            float a = i / (float)n * Mathf.PI * 2f;
                            cut[i] = c + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * radius * (step % 2 == 0 ? 1f : Rand(0.4f, 1f));
                        }
                        cases++;
                        if (!PolygonClip.Subtract(shape, cut, 0.02f, out var next)) { broken++; continue; }
                        // Punto por punto: es cartón lo que ya lo era y no cae dentro del lazo (salvo junto a un borde o en una miga).
                        for (int k = 0; k < 40; k++)
                        {
                            var q = new Vector2(Rand(-4f, 4f), Rand(-3f, 3f));
                            bool nearEdge = false;
                            foreach (var l in shape) { PolygonUtils.ClosestPointOnClosed(l, q, out float d); nearEdge |= d < 0.2f; }
                            { PolygonUtils.ClosestPointOnClosed(cut, q, out float d); nearEdge |= d < 0.2f; }
                            if (nearEdge) continue;
                            bool Material(List<Vector2[]> loops) { bool m = false; foreach (var l in loops) if (PolygonUtils.Contains(l, q)) m = !m; return m; }
                            if (Material(next) != (Material(shape) && !PolygonUtils.Contains(cut, q))) wrong++;
                        }
                        shape = next;
                        var outer = shape.FindAll(l => PolygonUtils.SignedArea(l) > 0f);
                        if (outer.Count == 0) break;
                        var holesNow = shape.FindAll(l => PolygonUtils.SignedArea(l) < 0f);
                        var parts = outer.Count > 1 ? outer.GetRange(1, outer.Count - 1) : null;
                        var mesh = CardboardMeshBuilder.Build(outer[0], 0.2f, holes: holesNow.Count > 0 ? holesNow : null, parts: parts);
                        float off = Mathf.Abs(MeshArea(mesh) - PolygonClip.Area(shape));
                        worst = Mathf.Max(worst, off);
                        if (off > 0.05f) badMesh++;
                        Object.DestroyImmediate(mesh);
                    }
                }
                Check("recorte al azar: siempre se puede calcular", broken == 0, $"({broken} de {cases})");
                Check("recorte al azar: queda exactamente lo que no se cortó", wrong == 0, $"({wrong} puntos mal en {cases} recortes)");
                Check("recorte al azar: la malla cubre toda la forma, con huecos y piezas sueltas", badMesh == 0, $"({badMesh} mallas mal; la peor difiere {worst:0.000})");
            }

            // ---- editar un accesorio cambia solo ese, duplicar, y la pintura sigue en su sitio
            {
                AccessoryStore.Restore(new List<AccessoryData>());
                CreatureStore.Clear();
                var sword = AccessoryStore.Add(Star(), "Aguijón", CardboardTextures.CreateTinted(Color.gray, 64, 2), 0.1f);
                var body = new List<Vector2> { new(-1, 0), new(1, 0), new(1, 2), new(-1, 2) };
                var hornet = CreatureStore.Add(body, null, 0.25f, "Hornet");
                var other = CreatureStore.Add(body, null, 0.25f, "Otra");
                var onHornet = new PlacedAccessory { Data = sword, Position = new Vector3(1f, 2f, -0.2f), Rotation = Quaternion.Euler(0f, 0f, 90f), Scale = Vector3.one * 2f };
                hornet.Accessories.Add(onHornet);
                other.Accessories.Add(new PlacedAccessory { Data = sword, Scale = Vector3.one });

                var piece = onHornet.Clone();
                AccessoryStore.Placed.Add(piece);
                Rect was = PolygonUtils.Bounds(sword.Polygon);
                var keep = new List<Vector2> { new(was.xMin, was.yMin), new(0f, was.yMin), new(0f, was.yMax), new(was.xMin, was.yMax) };
                var face = CardboardTextures.CreateTinted(Color.red, 64, 3);
                var mine = AccessoryStore.ApplyEdit(sword, piece, "Aguijón", face, 0.1f, keep, null, null);
                Rect now = PolygonUtils.Bounds(mine.Polygon);
                Check("editar: la pieza elegida recibe su propia versión", piece.Data == mine && mine != sword && mine.Id != sword.Id);
                Check("editar: los demás conservan el original", onHornet.Data == sword && other.Accessories[0].Data == sword && sword.Face != null &&
                      sword.Polygon.Length > 4 && AccessoryStore.Library.Count == 1 && AccessoryStore.Library[0] == sword);
                Vector3 before = onHornet.Position + onHornet.Rotation * Vector3.Scale(onHornet.Scale, new Vector3(was.xMin, was.yMin));
                Vector3 after = piece.Position + piece.Rotation * Vector3.Scale(piece.Scale, new Vector3(now.xMin, now.yMin));
                Check("editar: lo que queda de la pieza no se mueve", now.center.magnitude < 1e-5f && (before - after).magnitude < 1e-4f, $"({(before - after).magnitude:0.00000})");

                var copy = AccessoryStore.Duplicate(sword);
                var copy2 = AccessoryStore.Duplicate(copy);
                Check("duplicar: copia independiente al lado, con nombre propio", AccessoryStore.Library.Count == 3 && AccessoryStore.Library[1] == copy &&
                      copy.Id != sword.Id && copy.Polygon != sword.Polygon && copy.Face != sword.Face && copy.Thumb != null &&
                      copy.Name == "Aguijón 2" && copy2.Name == "Aguijón 3", $"({copy.Name}, {copy2.Name})");
                var changed = AccessoryStore.ApplyEdit(copy, null, "Corto", null, 0.1f, keep, null, null);
                Check("duplicar: editar la copia no toca el original", AccessoryStore.Library[0] == sword && AccessoryStore.Library[1] == changed && sword.Polygon.Length > 4);

                int inTray = AccessoryStore.Library.Count;
                var kept = AccessoryStore.SaveCopy(sword, "Aguijón", CardboardTextures.CreateTinted(Color.blue, 64, 4), 0.1f, keep, null, null);
                Check("guardar en la bandeja: copia de la pieza editada, con nombre propio, sin tocar las demás",
                      AccessoryStore.Library.Count == inTray + 1 && AccessoryStore.Library[0] == sword && piece.Data == mine && kept != mine &&
                      kept.Name != "Aguijón" && kept.Name.StartsWith("Aguijón ") && kept.Thumb != null &&
                      PolygonUtils.Bounds(kept.Polygon).center.magnitude < 1e-5f && Mathf.Abs(PolygonUtils.Bounds(kept.Polygon).width - PolygonUtils.Bounds(mine.Polygon).width) < 1e-5f,
                      $"({kept.Name})");
                Check("guardar en la bandeja: una pieza con nombre repetido se distingue", AccessoryStore.AddToLibrary(mine) && mine.Name != "Aguijón" && mine.Name != kept.Name,
                      $"({mine.Name})");

                const int N = 32;
                var layer = new Color32[N * N];
                for (int y = 0; y < N; y++) for (int x = 16; x < N; x++) layer[y * N + x] = new Color32(200, 10, 10, 255);   // mitad derecha pintada
                var cut = PaintCanvas.Reframe(layer, N, new Rect(0f, 0f, 2f, 2f), new Rect(1f, 0f, 1f, 1f));                 // se recorta la mitad izquierda
                int painted = 0;
                for (int y = 0; y < N; y++)                                                                               // (la columna del borde queda suavizada)
                    for (int x = 1; x < N; x++) if (cut[y * N + x].a == 255 && cut[y * N + x].r == 200) painted++;
                var bare = PaintCanvas.Reframe(layer, N, new Rect(0f, 0f, 2f, 2f), new Rect(0f, 0f, 0.9f, 0.9f));         // queda solo la zona sin pintar
                Check("editar: al recortar, la pintura sigue en el mismo lugar del cartón", painted == N * (N - 1) && System.Array.TrueForAll(bare, c => c.a == 0),
                      $"({painted} de {N * (N - 1)})");
                AccessoryStore.Restore(new List<AccessoryData>());
                CreatureStore.Clear();
            }

            sb.AppendLine(fails == 0 ? "RESULTADO: todo OK" : $"RESULTADO: {fails} FALLOS");
            Debug.Log(sb.ToString());
            if (Application.isBatchMode) EditorApplication.Exit(fails == 0 ? 0 : 1);
        }

        /// <summary>
        /// Simula a alguien cortando: el mouse recorre el contorno (en el sentido dir) a "speed" unidades/s, con un desvío lateral
        /// y un poco de temblor. Verifica que la hoja avance con el mouse (sin quedarse atrás ni adelantarse) y que cierre la forma.
        /// </summary>
        static string SimulateCut(List<Vector2> contour, int dir, float speed, float lateral, out bool ok)
        {
            ok = true;
            var truth = dir > 0 ? new List<Vector2>(contour) : Reversed(contour);
            var path = new ContourPath(truth);
            var f = new CutFollower(contour);
            var rnd = new System.Random(11);
            float L = path.Length, dt = 1f / 60f, s = 0f;
            Vector2 start = contour[0];
            f.Begin(start + new Vector2(0.15f, 0.1f));

            float maxLag = 0f, maxLead = 0f;
            bool finished = false;
            for (int i = 0; i < 6000 && !finished; i++)
            {
                s = Mathf.Min(L, s + speed * dt);
                Vector2 p = path.PointAt(s);
                Vector2 tangent = (path.PointAt(Mathf.Min(L, s + 0.05f)) - path.PointAt(Mathf.Max(0f, s - 0.05f))).normalized;
                Vector2 normal = new Vector2(-tangent.y, tangent.x);
                Vector2 mouse = p + normal * lateral + new Vector2((float)(rnd.NextDouble() - 0.5), (float)(rnd.NextDouble() - 0.5)) * 0.05f;
                f.Step(mouse, 0.65f, dt, 25f);

                if (s > 1.0f && s < L - 0.8f)
                {
                    if (f.Direction != dir) { ok = false; return $"eligió el sentido {f.Direction}"; }
                    maxLag = Mathf.Max(maxLag, s - f.Param);
                    maxLead = Mathf.Max(maxLead, f.Param - s);
                }
                if (f.ReachedEnd(0.5f)) finished = true;
                if (s >= L && i > 0 && !finished)
                {
                    // el mouse llegó al final: se le da medio segundo para que la hoja termine de cerrar
                    for (int k = 0; k < 40 && !finished; k++) { f.Step(start, 0.65f, dt, 25f); finished = f.ReachedEnd(0.5f); }
                    break;
                }
            }
            float maxAllowedLag = 1.2f + speed * 0.06f;
            if (!finished) { ok = false; return $"no cerró la forma (recorrió {f.Param:0.0} de {L:0.0})"; }
            if (maxLead > 1.5f) { ok = false; return $"se adelantó al mouse {maxLead:0.00}"; }
            if (maxLag > maxAllowedLag) { ok = false; return $"se quedó atrás {maxLag:0.00}"; }
            return "ok";
        }

        static List<Vector2> Reversed(List<Vector2> c)
        {
            var r = new List<Vector2> { c[0] };
            for (int i = c.Count - 1; i >= 1; i--) r.Add(c[i]);
            return r;
        }

        class FakeTable : ITableContext
        {
            public Rect mat;
            public Rect TableRect => mat;
            public float SurfaceY => 2f;
            public Rect MatRect => mat;
            public float CameraYaw => 0f;
            public Vector2 PickWanderTarget(CreatureActor who) =>
                new Vector2(Random.Range(mat.xMin + 0.5f, mat.xMax - 0.5f), Random.Range(mat.yMin + 0.5f, mat.yMax - 0.5f));
            public bool CanLeap(Vector2 from, Vector2 to, CreatureActor who) => true;
        }

        static List<Vector2> Star()
        {
            var p = new List<Vector2>();
            for (int i = 0; i < 10; i++)
            {
                float a = Mathf.PI * 0.5f + i * Mathf.PI / 5f;
                float r = i % 2 == 0 ? 1f : 0.45f;
                p.Add(new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * r);
            }
            return p;
        }

        static List<Vector2> Noisy(int count, int seed)
        {
            var rnd = new System.Random(seed);
            var p = new List<Vector2>();
            for (int i = 0; i < count; i++)
            {
                float a = i / (float)count * Mathf.PI * 2f;
                float r = 1.5f + 0.5f * Mathf.Sin(a * 3f) + (float)(rnd.NextDouble() - 0.5) * 0.08f;
                p.Add(new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * r);
            }
            return p;
        }
    }
}
