using UnityEngine;

namespace Sandplay.UI
{
    // TMP dropdown options accept sprites but have no per-option tint.
    internal sealed class ColorSwatchSprites : MonoBehaviour
    {
        private Texture2D _texture;
        private Sprite[] _sprites;

        internal Sprite[] Initialize(Color[] presets, Color current)
        {
            _sprites = new Sprite[presets.Length + 1];
            _texture = new Texture2D(_sprites.Length, 1, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp
            };
            for (int i = 0; i < presets.Length; i++)
                _texture.SetPixel(i, 0, Opaque(presets[i]));
            SetCurrent(current);
            for (int i = 0; i < _sprites.Length; i++)
                _sprites[i] = Sprite.Create(_texture, new Rect(i, 0, 1, 1),
                    new Vector2(.5f, .5f), 1f, 0, SpriteMeshType.FullRect);
            return _sprites;
        }

        internal void SetCurrent(Color color)
        {
            _texture.SetPixel(_sprites.Length - 1, 0, Opaque(color));
            _texture.Apply(false);
        }

        private static Color Opaque(Color color) => new Color(color.r, color.g, color.b, 1f);

        private void OnDestroy()
        {
            if (_sprites == null) return;
            foreach (var sprite in _sprites)
                Release(sprite);
            Release(_texture);
        }

        private static void Release(Object asset)
        {
            if (Application.isPlaying) Destroy(asset);
            else DestroyImmediate(asset);
        }
    }
}
