using UnityEngine;

namespace CardboardPets.Core
{
    /// <summary>Texturas procedurales de cartón (cara lisa y canto corrugado) y materiales base.</summary>
    public static class CardboardTextures
    {
        static readonly Color Kraft = new Color(0.76f, 0.58f, 0.37f);

        public static Texture2D CreateFace(int size = 512, int seed = 7)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true)
            {
                name = "CardboardFace", wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear
            };
            var px = new Color32[size * size];
            float off = seed * 31.7f;
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float fx = x / (float)size, fy = y / (float)size;
                    float big = Mathf.PerlinNoise(off + fx * 6f, off + fy * 6f) - 0.5f;
                    float fine = Mathf.PerlinNoise(off + fx * 60f, off + fy * 60f) - 0.5f;
                    float fibers = Mathf.PerlinNoise(off + fx * 200f, off + fy * 8f) - 0.5f; // fibras horizontales
                    float ridges = Mathf.Sin(fx * Mathf.PI * 2f * 40f) * 0.015f;           // ondulación suave
                    float v = 1f + big * 0.18f + fine * 0.12f + fibers * 0.14f + ridges;
                    Color c = Kraft * v;
                    c.a = 1f;
                    px[y * size + x] = c;
                }
            tex.SetPixels32(px);
            tex.Apply(true);
            return tex;
        }

        /// <summary>
        /// Canto corrugado: u recorre el perímetro (dos ondas por baldosa), v recorre el grosor.
        /// Dos "liners" (capas lisas) claras arriba y abajo y una onda (flauta) sombreada, con huecos oscuros.
        /// </summary>
        public static Texture2D CreateEdge(int width = 256, int height = 128)
        {
            var tex = new Texture2D(width, height, TextureFormat.RGBA32, true)
            {
                name = "CardboardEdge", wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear, anisoLevel = 8
            };
            var px = new Color32[width * height];
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    float u = x / (float)width, v = y / (float)height;
                    float n = (Mathf.PerlinNoise(u * 60f, v * 20f) - 0.5f) * 0.16f;
                    Color c;
                    if (v < 0.17f || v > 0.83f)
                    {
                        c = Kraft * (v < 0.03f || v > 0.97f ? 0.8f : 1.12f);
                    }
                    else
                    {
                        float phase = u * Mathf.PI * 4f;
                        float centre = 0.5f + 0.27f * Mathf.Sin(phase);
                        float slope = Mathf.Abs(Mathf.Cos(phase));        // en las bajadas la onda se ve más ancha
                        float d = Mathf.Abs(v - centre);
                        float k = Mathf.InverseLerp(0.11f + 0.05f * slope, 0.08f + 0.05f * slope, d);
                        Color hollow = Kraft * Mathf.Lerp(0.14f, 0.34f, Mathf.InverseLerp(0.05f, 0.25f, d));
                        c = Color.Lerp(hollow, Kraft * (v > centre ? 1.05f : 0.82f), k);
                    }
                    c *= 1f + n;
                    c.a = 1f;
                    px[y * width + x] = c;
                }
            tex.SetPixels32(px);
            tex.Apply(true);
            return tex;
        }

        /// <summary>Círculo blanco con borde suave (alfa), para sombras y humo.</summary>
        public static Texture2D CreateRadialSoft(int size = 64)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear
            };
            var px = new Color32[size * size];
            float half = size * 0.5f;
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float d = Mathf.Sqrt((x + 0.5f - half) * (x + 0.5f - half) + (y + 0.5f - half) * (y + 0.5f - half)) / half;
                    float a = Mathf.Clamp01(1f - d);
                    a = a * a * (3f - 2f * a);
                    px[y * size + x] = new Color(1f, 1f, 1f, a);
                }
            tex.SetPixels32(px);
            tex.Apply(false);
            return tex;
        }

        /// <summary>Cara de cartón teñida con un color (criaturas de prueba).</summary>
        public static Texture2D CreateTinted(Color tint, int size = 256, int seed = 1)
        {
            var tex = CreateFace(size, seed);
            var px = tex.GetPixels32();
            for (int i = 0; i < px.Length; i++)
            {
                Color c = px[i];
                float lum = (c.r + c.g + c.b) / 3f / 0.57f;
                px[i] = new Color(tint.r * lum, tint.g * lum, tint.b * lum, 1f);
            }
            tex.SetPixels32(px);
            tex.Apply(true);
            return tex;
        }

        public static Texture2D CreateWood()
        {
            const int size = 256;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Repeat };
            var px = new Color32[size * size];
            Color baseCol = new Color(0.55f, 0.4f, 0.28f);
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float g = Mathf.PerlinNoise(x * 0.01f, y * 0.25f) * 0.35f + Mathf.PerlinNoise(x * 0.05f, y * 0.9f) * 0.12f;
                    Color c = baseCol * (0.78f + g);
                    c.a = 1f;
                    px[y * size + x] = c;
                }
            tex.SetPixels32(px);
            tex.Apply(true);
            return tex;
        }

        public static Material LitMaterial(Texture tex, float smoothness = 0.04f)
        {
            var m = new Material(Shader.Find("Standard")) { mainTexture = tex };
            m.SetFloat("_Glossiness", smoothness);
            m.SetFloat("_Metallic", 0f);
            return m;
        }

        /// <summary>
        /// Material de las caras pintadas: difuso puro (sin brillo). Con el sombreador Standard cualquier superficie refleja
        /// un 4% de la luz y el negro se ve gris; con este el negro es negro y los colores se ven como se eligieron.
        /// </summary>
        public static Material PaintedMaterial(Texture tex)
        {
            var shader = Shader.Find("Legacy Shaders/Diffuse");
            if (shader == null) return LitMaterial(tex, 0f);
            return new Material(shader) { mainTexture = tex, color = Color.white };
        }

        /// <summary>
        /// Material de la cara mientras se pinta: sin luces, así cada color se ve exactamente como se eligió. Con luz, el
        /// ambiente y el sol cálidos de la escena tiñen los grises de beige (parecía que el gris "borraba" la pintura).
        /// </summary>
        public static Material FlatPaintedMaterial(Texture tex)
        {
            var shader = Resources.Load<Shader>("Shaders/FlatPainted");       // opaco y sin iluminación (va en Resources: se incluye en la compilación)
            if (shader == null) return PaintedMaterial(tex);
            return new Material(shader) { mainTexture = tex };
        }

        public static Material UnlitMaterial(Color color)
        {
            return new Material(Shader.Find("Sprites/Default")) { color = color };
        }
    }
}
