using UnityEngine;
using UnityEngine.UI;

namespace LogisticCaptain
{
    /// <summary>
    /// Small factory for the code-built interface, shared by the HUD and the pause
    /// menu so both use the same font, rounded panels and emblem.
    /// </summary>
    public static class UiKit
    {
        private static Font font;
        private static Sprite rounded, circle;

        public static Font Font => font != null ? font : (font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"));
        public static Sprite Rounded => rounded != null ? rounded : (rounded = MakeRounded());
        public static Sprite Circle => circle != null ? circle : (circle = MakeCircle());

        public static RectTransform Canvas(string name, Transform parent, int sortingOrder, bool interactive)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            Canvas canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = sortingOrder;
            CanvasScaler scaler = go.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280f, 720f);
            scaler.matchWidthOrHeight = 0.5f;
            if (interactive) go.AddComponent<GraphicRaycaster>();
            return (RectTransform)go.transform;
        }

        /// <summary>An empty rect. Anchor and pivot are the same point: (0,0) bottom-left to (1,1) top-right.</summary>
        public static RectTransform Rect(string name, Transform parent, Vector2 anchor, Vector2 pos, Vector2 size)
        {
            var rt = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.anchorMin = rt.anchorMax = rt.pivot = anchor;
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            return rt;
        }

        public static void Stretch(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = rt.offsetMax = Vector2.zero;
        }

        public static Image Image(string name, Transform parent, Vector2 anchor, Vector2 pos, Vector2 size, Color color, Sprite sprite = null)
        {
            Image image = Rect(name, parent, anchor, pos, size).gameObject.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = false;
            if (sprite != null)
            {
                image.sprite = sprite;
                if (sprite == Rounded) image.type = UnityEngine.UI.Image.Type.Sliced;
            }
            return image;
        }

        public static RectTransform Panel(string name, Transform parent, Vector2 anchor, Vector2 pos, Vector2 size, Color fill)
        {
            Image bg = Image(name, parent, anchor, pos, size, fill, Rounded);
            Outline border = bg.gameObject.AddComponent<Outline>();
            border.effectColor = Brand.Hairline;
            border.effectDistance = new Vector2(1f, -1f);
            return bg.rectTransform;
        }

        public static Text Text(string name, Transform parent, Vector2 anchor, Vector2 pos, Vector2 size, int fontSize,
            TextAnchor alignment, Color color, bool bold = false)
        {
            Text text = Rect(name, parent, anchor, pos, size).gameObject.AddComponent<Text>();
            text.font = Font;
            text.fontSize = fontSize;
            text.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
            text.alignment = alignment;
            text.color = color;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.supportRichText = true;
            text.raycastTarget = false;
            return text;
        }

        /// <summary>Text drawn straight over the world needs a shadow to stay readable.</summary>
        public static Text Shadowed(Text text)
        {
            Shadow shadow = text.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.7f);
            shadow.effectDistance = new Vector2(1.5f, -1.5f);
            return text;
        }

        public static RawImage Emblem(Transform parent, Vector2 anchor, Vector2 pos, float size, Color tint)
        {
            RawImage image = Rect("Emblem", parent, anchor, pos, new Vector2(size, size)).gameObject.AddComponent<RawImage>();
            image.texture = Brand.EmblemTexture;
            image.color = tint;
            image.raycastTarget = false;
            return image;
        }

        /// <summary>White rounded-rectangle sprite, sliced to any size at runtime.</summary>
        private static Sprite MakeRounded()
        {
            const int S = 64, radius = 10;
            return Paint(S, "UI rounded", (x, y) =>
            {
                float qx = radius - (Mathf.Min(x, S - 1 - x) + 0.5f), qy = radius - (Mathf.Min(y, S - 1 - y) + 0.5f);
                float dist = Mathf.Sqrt(Mathf.Max(qx, 0f) * Mathf.Max(qx, 0f) + Mathf.Max(qy, 0f) * Mathf.Max(qy, 0f))
                           - radius + Mathf.Min(Mathf.Max(qx, qy), 0f);
                return Mathf.Clamp01(0.5f - dist);
            }, new Vector4(radius, radius, radius, radius));
        }

        private static Sprite MakeCircle()
        {
            const int S = 128;
            const float r = S * 0.5f;
            return Paint(S, "UI circle", (x, y) =>
                Mathf.Clamp01(r - Mathf.Sqrt((x + 0.5f - r) * (x + 0.5f - r) + (y + 0.5f - r) * (y + 0.5f - r))), Vector4.zero);
        }

        private static Sprite Paint(int size, string name, System.Func<int, int, float> alpha, Vector4 border)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { name = name, wrapMode = TextureWrapMode.Clamp };
            var pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                    pixels[y * size + x] = new Color(1f, 1f, 1f, alpha(x, y));
            tex.SetPixels(pixels);
            tex.Apply();
            return Sprite.Create(tex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, border);
        }
    }
}
