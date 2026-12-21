using System.Collections.Generic;
using CardboardPets.Core;
using UnityEngine;

namespace CardboardPets.Table
{
    /// <summary>
    /// La sala de estar donde vive la mesa de juegos: una habitación cálida y tranquila con una gran
    /// ventana por donde entra el sol (luz direccional real con sombras, así los marcos proyectan su
    /// cuadrícula sobre la mesa), alfombra, sofá, estantería, plantas y una lámpara de pie.
    /// Las paredes son de una sola cara: desde fuera de la sala no se ven (la cámara puede salirse).
    /// </summary>
    public static class RoomBuilder
    {
        public const float HalfX = 20f, HalfZ = 19f, Height = 18f;

        // Ventana en la pared izquierda (x = -HalfX)
        const float WinZ0 = -6.5f, WinZ1 = 6.5f, WinY0 = 7f, WinY1 = 15f;

        /// <summary>Lo que cambia con la hora del día (cielo, lámparas, interruptor) de la última sala construida.</summary>
        public static RoomParts Parts { get; private set; }

        public static Transform Build(Transform parent, Light sun)
        {
            var root = new GameObject("LivingRoom").transform;
            root.SetParent(parent, false);
            Parts = new RoomParts();

            SetupLighting(sun);
            Shell(root);
            Window(root);
            Furniture(root);
            TableLamp(root);
            SwitchStation(root);
            DustMotes(root);
            return root;
        }

        // ------------------------------------------------------------------ Luz

        static void SetupLighting(Light sun)
        {
            QualitySettings.shadowDistance = 70f;
            QualitySettings.shadowCascades = 4;

            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.68f, 0.60f, 0.52f);
            RenderSettings.ambientEquatorColor = new Color(0.56f, 0.46f, 0.37f);
            RenderSettings.ambientGroundColor = new Color(0.30f, 0.21f, 0.15f);

            if (sun == null) return;
            sun.type = LightType.Directional;
            sun.color = new Color(1f, 0.88f, 0.70f);
            sun.intensity = 1.35f;
            sun.shadows = LightShadows.Soft;
            sun.shadowStrength = 0.7f;
            sun.shadowBias = 0.03f;
            sun.shadowNormalBias = 0.4f;
            // Sol bajo entrando por la ventana (hacia +x), algo inclinado hacia +z.
            sun.transform.rotation = Quaternion.Euler(28f, 82f, 0f);
        }

        // ------------------------------------------------------------------ Estructura

        /// <summary>Pared de una cara que mira hacia "normal" (horizontal). Centro y tamaño en el plano de la pared.</summary>
        static GameObject Wall(Transform root, string name, Vector3 center, Vector3 normal, float width, float height, Material mat)
        {
            Vector3 right = Vector3.Cross(Vector3.up, normal);
            return Scenery.Plane(name, root, center, right, Vector3.up, width, height, mat, 0.14f);
        }

        static void Shell(Transform root)
        {
            var wallMat = CardboardTextures.LitMaterial(Scenery.CreatePlaster(new Color(0.93f, 0.81f, 0.65f)), 0.03f);
            var floorMat = CardboardTextures.LitMaterial(Scenery.CreatePlanks(new Color(0.64f, 0.44f, 0.27f), 12, 5), 0.22f);

            // Suelo
            Scenery.Plane("Floor", root, Vector3.zero, Vector3.right, Vector3.back, HalfX * 2f, HalfZ * 2f, floorMat, 0.1f);

            // Techo invisible: solo proyecta sombra (para que el sol entre únicamente por la ventana).
            var ceil = Scenery.Box("Ceiling", root, new Vector3(0f, Height + 0.15f, 0f),
                                   new Vector3(HalfX * 2f + 2f, 0.3f, HalfZ * 2f + 2f), wallMat);
            ceil.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly;

            // Paredes (la izquierda lleva el hueco de la ventana)
            Wall(root, "WallBack", new Vector3(0f, Height * 0.5f, HalfZ), Vector3.back, HalfX * 2f, Height, wallMat);
            Wall(root, "WallFront", new Vector3(0f, Height * 0.5f, -HalfZ), Vector3.forward, HalfX * 2f, Height, wallMat);
            Wall(root, "WallRight", new Vector3(HalfX, Height * 0.5f, 0f), Vector3.left, HalfZ * 2f, Height, wallMat);

            float x = -HalfX;
            Wall(root, "WallLeft_A", new Vector3(x, Height * 0.5f, (-HalfZ + WinZ0) * 0.5f), Vector3.right, WinZ0 + HalfZ, Height, wallMat);
            Wall(root, "WallLeft_B", new Vector3(x, Height * 0.5f, (HalfZ + WinZ1) * 0.5f), Vector3.right, HalfZ - WinZ1, Height, wallMat);
            Wall(root, "WallLeft_Below", new Vector3(x, WinY0 * 0.5f, (WinZ0 + WinZ1) * 0.5f), Vector3.right, WinZ1 - WinZ0, WinY0, wallMat);
            Wall(root, "WallLeft_Above", new Vector3(x, (WinY1 + Height) * 0.5f, (WinZ0 + WinZ1) * 0.5f), Vector3.right, WinZ1 - WinZ0, Height - WinY1, wallMat);

            // Zócalos
            var trim = Scenery.Lit(new Color(0.96f, 0.92f, 0.84f), 0.15f);
            Scenery.Box("TrimBack", root, new Vector3(0f, 0.4f, HalfZ - 0.15f), new Vector3(HalfX * 2f, 0.8f, 0.3f), trim);
            Scenery.Box("TrimFront", root, new Vector3(0f, 0.4f, -HalfZ + 0.15f), new Vector3(HalfX * 2f, 0.8f, 0.3f), trim);
            Scenery.Box("TrimRight", root, new Vector3(HalfX - 0.15f, 0.4f, 0f), new Vector3(0.3f, 0.8f, HalfZ * 2f), trim);
            Scenery.Box("TrimLeft", root, new Vector3(-HalfX + 0.15f, 0.4f, 0f), new Vector3(0.3f, 0.8f, HalfZ * 2f), trim);

            // Alfombra bajo la mesa
            var rugMat = CardboardTextures.LitMaterial(
                Scenery.CreateRug(new Color(0.74f, 0.43f, 0.28f), new Color(0.42f, 0.21f, 0.14f), new Color(0.94f, 0.86f, 0.70f)), 0.02f);
            rugMat.mainTextureScale = new Vector2(1f, 4f / 3f);
            Scenery.Plane("Rug", root, new Vector3(0f, 0.03f, 0f), Vector3.right, Vector3.back, 27f, 20.25f, rugMat, 1f / 27f);
        }

        static void Window(Transform root)
        {
            float x = -HalfX;
            float cz = (WinZ0 + WinZ1) * 0.5f, w = WinZ1 - WinZ0, h = WinY1 - WinY0;

            // Cielo detrás del vidrio
            var sky = Scenery.Plane("Sky", root, new Vector3(x - 3f, (WinY0 + WinY1) * 0.5f, cz), Vector3.back, Vector3.up,
                                    w * 3.2f, h * 3.2f, Scenery.Unlit(Scenery.CreateSky(), Color.white), 1f / (w * 3.2f), false);
            sky.GetComponent<Renderer>().receiveShadows = false;
            Parts.SkyMat = sky.GetComponent<Renderer>().sharedMaterial;

            // Estrellas (se ven de noche) y luna, entre el cielo y la ventana.
            Parts.StarsMat = Scenery.Unlit(CreateStars(), new Color(1f, 1f, 1f, 0f));
            var stars = Scenery.Plane("Stars", root, new Vector3(x - 2.9f, (WinY0 + WinY1) * 0.5f, cz), Vector3.back, Vector3.up,
                                      w * 3.2f, h * 3.2f, Parts.StarsMat, 1f / (w * 3.2f), false);
            stars.GetComponent<Renderer>().receiveShadows = false;
            var moon = Scenery.Sphere("Moon", root, new Vector3(x - 2.2f, 12.6f, cz - 2.2f), Vector3.one * 1.7f,
                                      Scenery.Emissive(new Color(1f, 0.97f, 0.86f), 1.4f));
            moon.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            Parts.Moon = moon;

            // Marco blanco y travesaños (proyectan su cuadrícula sobre la mesa)
            var frame = Scenery.Lit(new Color(0.97f, 0.94f, 0.88f), 0.2f);
            float fx = x + 0.45f, t = 0.5f;
            Scenery.Box("FrameTop", root, new Vector3(fx, WinY1 + t * 0.5f, cz), new Vector3(0.9f, t, w + t * 2f), frame);
            Scenery.Box("FrameBottom", root, new Vector3(fx, WinY0 - 0.1f, cz), new Vector3(0.9f, 0.3f, w + t * 2f), frame);
            Scenery.Box("FrameL", root, new Vector3(fx, (WinY0 + WinY1) * 0.5f, WinZ0 - t * 0.5f), new Vector3(0.9f, h, t), frame);
            Scenery.Box("FrameR", root, new Vector3(fx, (WinY0 + WinY1) * 0.5f, WinZ1 + t * 0.5f), new Vector3(0.9f, h, t), frame);
            for (int i = -1; i <= 1; i += 2)
                Scenery.Box("Mullion" + i, root, new Vector3(fx, (WinY0 + WinY1) * 0.5f, cz + i * w / 6f), new Vector3(0.5f, h, 0.32f), frame);
            Scenery.Box("MullionH", root, new Vector3(fx, WinY0 + h * 0.55f, cz), new Vector3(0.5f, 0.32f, w), frame);
            // Alféizar
            Scenery.Box("Sill", root, new Vector3(x + 1.0f, WinY0 - 0.2f, cz), new Vector3(1.7f, 0.3f, w + 1.8f), frame);

            // Cortinas
            var curtainMat = CardboardTextures.LitMaterial(Scenery.CreateFabric(new Color(0.90f, 0.68f, 0.48f)), 0.02f);
            curtainMat.mainTextureScale = new Vector2(3f, 14f);
            Scenery.Box("CurtainL", root, new Vector3(x + 0.9f, 9.8f, WinZ0 - 1.5f), new Vector3(0.55f, 14.4f, 2.6f), curtainMat);
            Scenery.Box("CurtainR", root, new Vector3(x + 0.9f, 9.8f, WinZ1 + 1.5f), new Vector3(0.55f, 14.4f, 2.6f), curtainMat);
            Scenery.Rod("CurtainRod", root, new Vector3(x + 0.9f, 17.2f, WinZ0 - 3.4f), new Vector3(x + 0.9f, 17.2f, WinZ1 + 3.4f),
                        0.14f, Scenery.Lit(new Color(0.35f, 0.24f, 0.15f), 0.4f));
        }

        // ------------------------------------------------------------------ Muebles y adornos

        static void Furniture(Transform root)
        {
            var wood = Scenery.Lit(new Color(0.42f, 0.27f, 0.16f), 0.3f);
            var sofaMat = CardboardTextures.LitMaterial(Scenery.CreateFabric(new Color(0.52f, 0.58f, 0.42f)), 0.03f);
            sofaMat.mainTextureScale = new Vector2(4f, 4f);

            // --- Sofá (pared del fondo)
            var sofa = new GameObject("Sofa").transform;
            sofa.SetParent(root, false);
            sofa.localPosition = new Vector3(5f, 0f, HalfZ - 2.3f);
            Scenery.Box("Base", sofa, new Vector3(0f, 0.9f, 0f), new Vector3(12f, 1.4f, 4.2f), sofaMat);
            Scenery.Box("SeatL", sofa, new Vector3(-2.6f, 2.0f, -0.35f), new Vector3(5.2f, 0.9f, 3.3f), sofaMat);
            Scenery.Box("SeatR", sofa, new Vector3(2.6f, 2.0f, -0.35f), new Vector3(5.2f, 0.9f, 3.3f), sofaMat);
            Scenery.Box("Back", sofa, new Vector3(0f, 3.4f, 1.55f), new Vector3(12f, 3.4f, 1.1f), sofaMat);
            Scenery.Box("ArmL", sofa, new Vector3(-5.8f, 2.2f, 0f), new Vector3(1.3f, 2.6f, 4.2f), sofaMat);
            Scenery.Box("ArmR", sofa, new Vector3(5.8f, 2.2f, 0f), new Vector3(1.3f, 2.6f, 4.2f), sofaMat);
            Scenery.Box("LegL", sofa, new Vector3(-5.6f, 0.15f, 0f), new Vector3(0.5f, 0.3f, 3.6f), wood);
            Scenery.Box("LegR", sofa, new Vector3(5.6f, 0.15f, 0f), new Vector3(0.5f, 0.3f, 3.6f), wood);
            var c1 = Scenery.Box("Cushion1", sofa, new Vector3(-3.4f, 3.3f, 0.3f), new Vector3(1.9f, 1.9f, 0.7f),
                                 Scenery.Lit(new Color(0.88f, 0.55f, 0.28f), 0.03f));
            c1.transform.localRotation = Quaternion.Euler(-12f, 14f, 8f);
            var c2 = Scenery.Box("Cushion2", sofa, new Vector3(3.2f, 3.2f, 0.3f), new Vector3(1.9f, 1.9f, 0.7f),
                                 Scenery.Lit(new Color(0.95f, 0.88f, 0.72f), 0.03f));
            c2.transform.localRotation = Quaternion.Euler(-10f, -18f, -6f);

            Painting(root, new Vector3(5f, 10.5f, HalfZ - 0.12f), Vector3.back, 8.5f, 5.2f, 3);
            Painting(root, new Vector3(-9f, 9.5f, HalfZ - 0.12f), Vector3.back, 3.6f, 4.6f, 8);
            Painting(root, new Vector3(-8f, 10f, -HalfZ + 0.12f), Vector3.forward, 6.5f, 4.6f, 12);
            Painting(root, new Vector3(6f, 10f, -HalfZ + 0.12f), Vector3.forward, 4.2f, 5.6f, 21);

            // --- Estantería (pared derecha)
            Bookshelf(root, new Vector3(HalfX - 1.2f, 0f, 1.5f), wood);

            // --- Lámpara de pie con luz cálida (rincón del fondo, junto a la ventana)
            FloorLamp(root, new Vector3(-16.5f, 0f, 16.2f));

            // --- Plantas
            Plant(root, new Vector3(15.5f, 0f, HalfZ - 2f), 1.25f);
            Plant(root, new Vector3(-16.5f, 0f, -16.5f), 1.0f);
            Plant(root, new Vector3(HalfX - 2f, 0f, -14f), 0.8f);

            // --- Banquito bajo la ventana
            Scenery.Box("Bench", root, new Vector3(-16.8f, 1.1f, -1.0f), new Vector3(2.4f, 0.5f, 9f), wood);
            Scenery.Box("BenchCushion", root, new Vector3(-16.8f, 1.55f, -1.0f), new Vector3(2.2f, 0.4f, 8.6f),
                        Scenery.Lit(new Color(0.86f, 0.62f, 0.42f), 0.03f));
            for (int i = 0; i < 4; i++)
                Scenery.Box("BenchLeg" + i, root, new Vector3(-16.8f + (i % 2 == 0 ? -0.9f : 0.9f), 0.45f, -1.0f + (i < 2 ? -3.8f : 3.8f)),
                            new Vector3(0.3f, 0.9f, 0.3f), wood);
        }

        static void Painting(Transform root, Vector3 pos, Vector3 normal, float w, float h, int seed)
        {
            var frameMat = Scenery.Lit(new Color(0.30f, 0.19f, 0.11f), 0.35f);
            Vector3 right = Vector3.Cross(Vector3.up, normal);
            var frame = Scenery.Box("Frame", root, pos - normal * 0.1f, new Vector3(w + 0.5f, h + 0.5f, 0.25f), frameMat);
            frame.transform.rotation = Quaternion.LookRotation(-normal);
            var art = Scenery.Plane("Art", root, pos + normal * 0.06f, right, Vector3.up, w, h,
                                    CardboardTextures.LitMaterial(Scenery.CreateArt(seed), 0.1f), 1f / w, false);
            art.GetComponent<Renderer>().material.mainTextureScale = new Vector2(1f, w / h);
        }

        static void Bookshelf(Transform root, Vector3 pos, Material wood)
        {
            var g = new GameObject("Bookshelf").transform;
            g.SetParent(root, false);
            g.localPosition = pos;
            float w = 13f, h = 11.5f, d = 2f;           // ancho en z
            Scenery.Box("BackPanel", g, new Vector3(d * 0.5f - 0.1f, h * 0.5f, 0f), new Vector3(0.2f, h, w), wood);
            Scenery.Box("SideA", g, new Vector3(0f, h * 0.5f, -w * 0.5f), new Vector3(d, h, 0.35f), wood);
            Scenery.Box("SideB", g, new Vector3(0f, h * 0.5f, w * 0.5f), new Vector3(d, h, 0.35f), wood);
            var rnd = new System.Random(11);
            float[] shelfY = { 0.4f, 3.1f, 5.8f, 8.5f, 11.3f };
            for (int s = 0; s < shelfY.Length; s++)
            {
                Scenery.Box("Shelf" + s, g, new Vector3(0f, shelfY[s], 0f), new Vector3(d, 0.35f, w), wood);
                if (s == shelfY.Length - 1) break;
                float z = -w * 0.5f + 0.6f;
                float room = w - 1.2f;
                float used = 0f;
                while (used < room - 0.5f)
                {
                    float bw = 0.35f + (float)rnd.NextDouble() * 0.45f;
                    if (rnd.NextDouble() < 0.12) { used += 0.9f; continue; }        // hueco
                    if (used + bw > room) break;
                    float bh = 1.5f + (float)rnd.NextDouble() * 0.9f;
                    var col = Color.HSVToRGB((float)rnd.NextDouble() < 0.5f ? 0.02f + (float)rnd.NextDouble() * 0.1f : 0.08f + (float)rnd.NextDouble() * 0.55f,
                                             0.35f + (float)rnd.NextDouble() * 0.3f, 0.45f + (float)rnd.NextDouble() * 0.4f);
                    var b = Scenery.Box("Book", g, new Vector3(0.05f, shelfY[s] + 0.175f + bh * 0.5f, z + used + bw * 0.5f),
                                        new Vector3(1.4f, bh, bw), Scenery.Lit(col, 0.15f));
                    used += bw + 0.02f;
                }
            }
        }

        static void FloorLamp(Transform root, Vector3 pos)
        {
            var metal = Scenery.Lit(new Color(0.25f, 0.20f, 0.16f), 0.5f);
            var shadeMat = Scenery.Emissive(new Color(0.98f, 0.84f, 0.60f), 0.9f);
            Scenery.Lathe("LampBase", root, pos, new[]
            {
                new Vector2(0f, 0.25f), new Vector2(0.8f, 0.22f), new Vector2(1.0f, 0.1f), new Vector2(1.05f, 0f)
            }, metal, 24);
            Scenery.Rod("LampPole", root, pos + new Vector3(0f, 0.2f, 0f), pos + new Vector3(0f, 10.2f, 0f), 0.11f, metal);
            Parts.FloorShadeMat = shadeMat;
            var shade = Scenery.Lathe("LampShade", root, pos + new Vector3(0f, 9.6f, 0f), new[]
            {
                new Vector2(0.9f, -0.2f), new Vector2(1.0f, 0.4f), new Vector2(1.7f, 1.7f), new Vector2(1.75f, 1.75f)
            }, shadeMat, 30, true);
            shade.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            var lg = new GameObject("LampLight");
            lg.transform.SetParent(root, false);
            lg.transform.localPosition = pos + new Vector3(0f, 10.6f, 0f);
            var l = lg.AddComponent<Light>();
            l.type = LightType.Point;
            l.color = new Color(1f, 0.74f, 0.42f);
            l.intensity = 1.1f;
            l.range = 24f;
            l.shadows = LightShadows.None;
            Parts.FloorLight = l;
            Parts.FloorLightBase = l.intensity;
        }

        /// <summary>Estrellas sueltas sobre transparente (se mezclan con el cielo según la hora).</summary>
        static Texture2D CreateStars()
        {
            const int w = 256, h = 160;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, name = "Stars" };
            var px = new Color32[w * h];
            var rnd = new System.Random(77);
            for (int i = 0; i < 150; i++)
            {
                int x = rnd.Next(1, w - 1), y = rnd.Next(1, h - 1);
                byte a = (byte)rnd.Next(120, 256);
                px[y * w + x] = new Color32(255, 250, 235, a);
                if (rnd.NextDouble() < 0.18)                                         // alguna más grande, en cruz
                {
                    byte b = (byte)(a / 2);
                    px[y * w + x + 1] = new Color32(255, 250, 235, b); px[y * w + x - 1] = new Color32(255, 250, 235, b);
                    px[(y + 1) * w + x] = new Color32(255, 250, 235, b); px[(y - 1) * w + x] = new Color32(255, 250, 235, b);
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false);
            return tex;
        }

        // ------------------------------------------------------------------ Foco sobre la mesa e interruptor

        /// <summary>Foco colgado del techo sobre el centro de la mesa. Se prende de noche (ver RoomLighting).</summary>
        static void TableLamp(Transform root)
        {
            var g = new GameObject("TableLamp").transform;
            g.SetParent(root, false);
            g.localPosition = Vector3.zero;

            var metal = Scenery.Lit(new Color(0.20f, 0.17f, 0.14f), 0.4f);
            var enamel = Scenery.Lit(new Color(0.34f, 0.45f, 0.38f), 0.3f);
            var bulb = Scenery.Emissive(new Color(1f, 0.88f, 0.62f), 2.2f);
            Parts.LampBulbMat = bulb;

            const float shadeBottom = 11f, shadeTop = 12.4f;
            var cord = Scenery.Rod("Cord", g, new Vector3(0f, Height, 0f), new Vector3(0f, shadeTop + 0.2f, 0f), 0.06f, metal);
            var shade = Scenery.Lathe("Shade", g, new Vector3(0f, shadeBottom, 0f), new[]
            {
                new Vector2(0.25f, shadeTop - shadeBottom + 0.2f), new Vector2(0.35f, shadeTop - shadeBottom),
                new Vector2(2.3f, 0.12f), new Vector2(2.45f, 0f)
            }, enamel, 32, true);
            var bulbGo = Scenery.Sphere("Bulb", g, new Vector3(0f, shadeBottom + 0.2f, 0f), Vector3.one * 0.9f, bulb);

            var rends = new[] { cord.GetComponent<Renderer>(), shade.GetComponent<Renderer>(), bulbGo.GetComponent<Renderer>() };
            foreach (var r in rends) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;      // la pantalla no tapa su propia luz
            Parts.LampRenderers = rends;
            Parts.LampShadeY = shadeTop;

            var lg = new GameObject("LampLight");
            lg.transform.SetParent(g, false);
            lg.transform.localPosition = new Vector3(0f, shadeBottom - 0.1f, 0f);
            lg.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);                   // apunta hacia abajo
            var l = lg.AddComponent<Light>();
            l.type = LightType.Spot;
            l.spotAngle = 105f;
            l.color = new Color(1f, 0.82f, 0.55f);
            l.intensity = 0f;
            l.range = 30f;
            l.shadows = LightShadows.Soft;
            l.shadowStrength = 0.75f;
            l.shadowBias = 0.05f;
            l.shadowNormalBias = 0.4f;
            l.enabled = false;
            Parts.LampLight = l;
        }

        /// <summary>Dónde está la caja del interruptor: sobre el borde de madera del fondo de la mesa de juegos (x, z) y a la altura del tablero.</summary>
        public const float SwitchX = 5.6f, SwitchZ = 5.7f, TableTopY = 2f;

        /// <summary>
        /// Caja del interruptor de la luz sobre el borde de madera del fondo de la mesa (a la vista desde la cámara normal, que mira la mesa
        /// desde arriba y adelante). Se pulsa con el cursor, con la tecla L o con el botón del panel. Antes estaba en la pared del fondo y en
        /// una mesita aparte, pero la cámara normal no las mostraba bien. La palanca tiene un piloto ámbar con un halo que respira cuando la
        /// luz está apagada, para encontrarlo también de noche.
        /// </summary>
        static void SwitchStation(Transform root)
        {
            var g = new GameObject("LightSwitch").transform;
            g.SetParent(root, false);
            g.localPosition = new Vector3(SwitchX, TableTopY, SwitchZ);

            // Caja inclinada hacia atrás para que su cara mire a la cámara (que está arriba y adelante).
            var boxMat = Scenery.Lit(new Color(0.30f, 0.45f, 0.40f), 0.25f);         // verde oscuro: la palanca crema se destaca sobre él
            Parts.SwitchPlateMat = boxMat;
            var box = new GameObject("SwitchBox").transform;
            box.SetParent(g, false);
            box.localPosition = new Vector3(0f, 0.74f, 0f);
            box.localRotation = Quaternion.Euler(32f, 0f, 0f);
            var body = Scenery.Box("Body", box, Vector3.zero, new Vector3(1.8f, 1.2f, 0.8f), boxMat);
            body.layer = RoomParts.SwitchLayer;
            var col = body.AddComponent<BoxCollider>();                                  // Scenery.Box le quita el collider: se vuelve a poner (más grande que la caja, para acertarle fácil)
            col.size = new Vector3(1.2f, 1.3f, 2.0f);
            col.center = Vector3.zero;
            Parts.SwitchCollider = col;

            var pivot = new GameObject("RockerPivot").transform;
            pivot.SetParent(box, false);
            pivot.localPosition = new Vector3(0f, -0.05f, -0.4f);
            var rocker = Scenery.Box("Rocker", pivot, new Vector3(0f, 0f, -0.12f), new Vector3(0.85f, 0.8f, 0.26f), Scenery.Lit(new Color(0.97f, 0.92f, 0.80f), 0.3f));
            rocker.layer = RoomParts.SwitchLayer;
            Parts.SwitchRocker = pivot;

            // Piloto ámbar arriba de la palanca.
            var led = new Material(Shader.Find("Sprites/Default")) { color = new Color(1f, 0.68f, 0.25f) };     // sin luces: brilla igual en el editor y en el juego compilado
            Parts.SwitchLedMat = led;
            var dot = Scenery.Sphere("Led", box, new Vector3(0f, 0.47f, -0.42f), Vector3.one * 0.2f, led);
            dot.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            // Halo ámbar que respira alrededor del piloto (siempre mira a la cámara): de noche, con la luz apagada, se ve de lejos.
            var glowGo = new GameObject("LedGlow");
            glowGo.transform.SetParent(box, false);
            glowGo.transform.localPosition = new Vector3(0f, 0.47f, -0.55f);
            var gps = glowGo.AddComponent<ParticleSystem>();
            gps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var gm = gps.main;
            gm.loop = true; gm.startLifetime = 2.6f; gm.startSpeed = 0f; gm.startSize = 2.2f; gm.maxParticles = 4;
            gm.simulationSpace = ParticleSystemSimulationSpace.Local; gm.playOnAwake = false; gm.prewarm = true;
            gm.startColor = Color.white;
            var ge = gps.emission; ge.rateOverTime = 0.9f;
            var gsh = gps.shape; gsh.enabled = false;
            var gc = gps.colorOverLifetime; gc.enabled = true;
            var gg = new Gradient();
            gg.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                       new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.4f), new GradientAlphaKey(0f, 1f) });
            gc.color = gg;
            var gr = glowGo.GetComponent<ParticleSystemRenderer>();
            Parts.SwitchGlowMat = new Material(Shader.Find("Sprites/Default")) { mainTexture = CardboardTextures.CreateRadialSoft(32), color = new Color(1f, 0.62f, 0.2f, 0f) };
            gr.sharedMaterial = Parts.SwitchGlowMat;
            gr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            gr.receiveShadows = false;
            gps.Play();
        }

        static void Plant(Transform root, Vector3 pos, float scale)
        {
            var g = new GameObject("Plant").transform;
            g.SetParent(root, false);
            g.localPosition = pos;
            g.localScale = Vector3.one * scale;
            var clay = Scenery.Lit(new Color(0.74f, 0.40f, 0.26f), 0.1f);
            Scenery.Lathe("Pot", g, Vector3.zero, new[]
            {
                new Vector2(0f, 0f), new Vector2(1.0f, 0f), new Vector2(1.35f, 2.4f), new Vector2(1.5f, 2.5f),
                new Vector2(1.5f, 2.7f), new Vector2(1.3f, 2.7f), new Vector2(1.2f, 2.5f), new Vector2(0f, 2.5f)
            }, clay, 24, true);
            var rnd = new System.Random((int)(pos.x * 7 + pos.z * 13));
            for (int i = 0; i < 11; i++)
            {
                float a = i / 11f * 360f + (float)rnd.NextDouble() * 20f;
                float lean = 18f + (float)rnd.NextDouble() * 38f;
                float len = 3.2f + (float)rnd.NextDouble() * 2.2f;
                var leafMat = Scenery.Lit(Color.HSVToRGB(0.27f + (float)rnd.NextDouble() * 0.07f, 0.55f, 0.42f + (float)rnd.NextDouble() * 0.25f), 0.2f);
                var pivot = new GameObject("Leaf").transform;
                pivot.SetParent(g, false);
                pivot.localPosition = new Vector3(0f, 2.5f, 0f);
                pivot.localRotation = Quaternion.Euler(0f, a, lean);
                Scenery.Sphere("Blade", pivot, new Vector3(0f, len * 0.5f, 0f), new Vector3(0.65f, len, 0.12f), leafMat);
            }
        }

        // ------------------------------------------------------------------ Polvo en el rayo de sol

        static void DustMotes(Transform root)
        {
            var go = new GameObject("DustMotes");
            go.transform.SetParent(root, false);
            go.transform.localPosition = new Vector3(-9f, 6f, 3f);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            var main = ps.main;
            main.loop = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(8f, 14f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.02f, 0.18f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.05f, 0.12f);
            main.startColor = new Color(1f, 0.93f, 0.78f, 0.55f);
            main.maxParticles = 90;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.prewarm = true;

            var emission = ps.emission;
            emission.rateOverTime = 9f;

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(19f, 8f, 12f);

            var noise = ps.noise;
            noise.enabled = true;
            noise.strength = 0.25f;
            noise.frequency = 0.25f;

            var col = ps.colorOverLifetime;
            col.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.2f), new GradientAlphaKey(1f, 0.8f), new GradientAlphaKey(0f, 1f) });
            col.color = grad;

            var rend = go.GetComponent<ParticleSystemRenderer>();
            rend.sharedMaterial = new Material(Shader.Find("Sprites/Default")) { mainTexture = CardboardTextures.CreateRadialSoft(32) };
            Parts.DustMat = rend.sharedMaterial;
            rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            ps.Play();
        }
    }
}
