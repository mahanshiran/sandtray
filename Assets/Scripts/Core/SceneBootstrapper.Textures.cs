using UnityEngine;

namespace Sandplay.Core
{
    /// <summary>
    /// SceneBootstrapper partial — Procedural texture generation
    /// (sand grain, sand detail, sand normal, and the room floor).
    /// Pure functions; no field dependencies.
    /// </summary>
    public partial class SceneBootstrapper : MonoBehaviour
    {
        // Blend opposite edges so repeating tiles do not leave visible seams.
        private static float SandTileNoise(int x, int y, int w, int h, float frequency, float seed)
        {
            float u = x / (float)w, v = y / (float)h;
            float a = Mathf.PerlinNoise(x * frequency + seed, y * frequency + seed);
            float b = Mathf.PerlinNoise((x - w) * frequency + seed, y * frequency + seed);
            float c = Mathf.PerlinNoise(x * frequency + seed, (y - h) * frequency + seed);
            float d = Mathf.PerlinNoise((x - w) * frequency + seed, (y - h) * frequency + seed);
            return Mathf.Lerp(Mathf.Lerp(a, b, u), Mathf.Lerp(c, d, u), v);
        }

        private static Texture2D FinishTiledTexture(Texture2D texture, Color[] pixels)
        {
            texture.SetPixels(pixels); texture.Apply(true);
            texture.wrapMode = TextureWrapMode.Repeat;
            texture.filterMode = FilterMode.Trilinear;
            texture.anisoLevel = 4;
            return texture;
        }

        private Texture2D GenerateSandGrainTexture(int w, int h)
        {
            var pixels = new Color[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    float grain = SandTileNoise(x, y, w, h, .24f, 77f);
                    float variation = SandTileNoise(x, y, w, h, .028f, 200f);
                    float value = .95f + (grain - .5f) * .14f + (variation - .5f) * .17f;
                    // Nearly neutral: the selected sand colour supplies the tint.
                    pixels[y * w + x] = new Color(value, value * .995f, value * .98f);
                }
            return FinishTiledTexture(new Texture2D(w, h, TextureFormat.RGB24, true), pixels);
        }

        private Texture2D GenerateSandDetailTexture(int w, int h)
        {
            var pixels = new Color[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    float grain = SandTileNoise(x, y, w, h, .55f, 22f);
                    float value = .5f + (grain - .5f) * .10f;
                    pixels[y * w + x] = new Color(value, value, value);
                }
            // Both Standard and SandSplat multiply detail by two. Linear 0.5 is
            // neutral; a bright detail map washes out the terrain's lighting.
            return FinishTiledTexture(new Texture2D(w, h, TextureFormat.RGB24, true, true), pixels);
        }

        private Texture2D GenerateSandNormalMap(int w, int h)
        {
            var heights = new float[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    heights[y * w + x] = SandTileNoise(x, y, w, h, .24f, 44f) * .7f
                        + SandTileNoise(x, y, w, h, .55f, 12f) * .3f;
            var pixels = new Color[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    float dx = heights[y * w + (x - 1 + w) % w] - heights[y * w + (x + 1) % w];
                    float dy = heights[((y - 1 + h) % h) * w + x] - heights[((y + 1) % h) * w + x];
                    var normal = new Vector3(dx * 1.5f, dy * 1.5f, 1f).normalized;
                    pixels[y * w + x] = new Color(normal.x * .5f + .5f, normal.y * .5f + .5f, normal.z * .5f + .5f, 1f);
                }
            return FinishTiledTexture(new Texture2D(w, h, TextureFormat.RGBA32, true, true), pixels);
        }

        private static Texture2D GenerateWoodFloorTexture(int size)
        {
            const int rows = 12;
            var texture = new Texture2D(size, size, TextureFormat.RGB24, true)
            {
                name = "Staggered Oak Floor"
            };
            var pixels = new Color[size * size];
            var random = new System.Random(314);
            var lightOak = new Color(.60f, .43f, .30f);
            var darkOak = new Color(.50f, .35f, .22f);

            for (int row = 0; row < rows; row++)
            {
                int startX = row * size / rows;
                int endX = (row + 1) * size / rows;
                int startY = random.Next(size);

                int shortLength = random.Next(size / 4, size * 3 / 8);
                int middleLength = random.Next(size / 4, size * 3 / 8);
                int[] lengths = { shortLength, middleLength, size - shortLength - middleLength };

                // Vary board lengths and wrap each row at a different point.
                foreach (int length in lengths)
                {
                    float seed = random.Next(1000) + 1f;
                    float tone = .25f + .5f * (float)random.NextDouble();
                    Color oak = Color.Lerp(darkOak, lightOak, tone);

                    for (int y = 0; y < length; y++)
                    {
                        int tileY = (startY + y) % size;
                        for (int x = startX; x < endX; x++)
                        {
                            float across = x - startX;
                            float curve = Mathf.PerlinNoise(across * .035f + seed, y * .015f) - .5f;
                            float grainX = across + curve * 6f;
                            float grain = Mathf.PerlinNoise(grainX * .23f + seed, y * .018f) - .5f;
                            float figure = Mathf.PerlinNoise(grainX * .07f, y * .025f + seed) - .5f;
                            float shading = 1f + grain * .12f + figure * .10f;

                            // A narrow join stays visible without outlining every board.
                            if (x == startX || y == 0)
                                shading *= .86f;
                            pixels[tileY * size + x] = oak * shading;
                        }
                    }

                    startY += length;
                }
            }

            return FinishTiledTexture(texture, pixels);
        }
    }
}
