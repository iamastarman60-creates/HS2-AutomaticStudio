using UnityEngine;

namespace AutomaticStudio.UI
{
    internal static class IconFactory
    {
        public static Texture2D CreateCameraIcon()
        {
            const int size = 32;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var bg = new Color(0.14f, 0.17f, 0.22f, 0.95f);
            var border = new Color(0.45f, 0.72f, 0.95f, 1f);
            var fg = new Color(0.90f, 0.96f, 1f, 1f);

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    bool isBorder = x == 0 || y == 0 || x == size - 1 || y == size - 1;
                    tex.SetPixel(x, y, isBorder ? border : bg);
                }
            }

            // Camera body (x: 5..20, y: 7..19)
            FillRect(tex, 5, 7, 16, 13, fg);
            FillRect(tex, 7, 9, 12, 9, bg);

            // Top film reels (two circles at (9,23) and (17,23))
            DrawCircle(tex, 9, 23, 3, fg);
            DrawCircle(tex, 17, 23, 3, fg);

            // Lens cone on the right (x: 21..26)
            for (int x = 21; x <= 26; x++)
            {
                int spread = (x - 20) / 2;
                for (int y = 11 - spread; y <= 15 + spread; y++)
                    tex.SetPixel(x, y, fg);
            }

            tex.Apply();
            return tex;
        }

        private static void FillRect(Texture2D tex, int x0, int y0, int w, int h, Color c)
        {
            for (int y = y0; y < y0 + h; y++)
                for (int x = x0; x < x0 + w; x++)
                    tex.SetPixel(x, y, c);
        }

        private static void DrawCircle(Texture2D tex, int cx, int cy, int r, Color c)
        {
            for (int y = cy - r; y <= cy + r; y++)
                for (int x = cx - r; x <= cx + r; x++)
                    if ((x - cx) * (x - cx) + (y - cy) * (y - cy) <= r * r)
                        tex.SetPixel(x, y, c);
        }
    }
}