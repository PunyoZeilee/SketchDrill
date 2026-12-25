namespace SketchDrill.Core;

public enum ReferenceKind { Auto, Photo, LineArt }
public enum DetailLevel { Low, Medium, High }

/// <summary>Mengubah gambar referensi menjadi "garis acuan" yang akan dinilai.</summary>
public static class EdgeDetector
{
    public static Mask Extract(PixelImage image, ReferenceKind kind = ReferenceKind.Auto,
                               DetailLevel detail = DetailLevel.Medium)
    {
        var gray = image.ToGray();
        if (kind == ReferenceKind.Auto) kind = LooksLikeLineArt(gray) ? ReferenceKind.LineArt : ReferenceKind.Photo;
        return kind == ReferenceKind.LineArt
            ? LineArt(gray, image.Width, image.Height)
            : Canny(gray, image.Width, image.Height, detail);
    }

    public static bool LooksLikeLineArt(float[] gray)
    {
        int white = gray.Count(v => v > 225), dark = gray.Count(v => v < 128);
        return white > gray.Length * 0.7 && dark < gray.Length * 0.2 && dark > gray.Length * 0.002;
    }

    private static Mask LineArt(float[] gray, int w, int h)
    {
        var mask = new Mask(w, h);
        for (int i = 0; i < gray.Length; i++) mask.Data[i] = gray[i] < 170;
        Thin(mask);
        mask.RemoveSmallComponents(6);
        return mask;
    }

    private static Mask Canny(float[] gray, int w, int h, DetailLevel detail)
    {
        var smooth = Blur(gray, w, h, 1.4);
        var magnitude = new float[w * h];
        var direction = new byte[w * h];
        for (int y = 1; y < h - 1; y++)
            for (int x = 1; x < w - 1; x++)
            {
                int i = y * w + x;
                float gx = smooth[i - w + 1] + 2 * smooth[i + 1] + smooth[i + w + 1]
                         - smooth[i - w - 1] - 2 * smooth[i - 1] - smooth[i + w - 1];
                float gy = smooth[i + w - 1] + 2 * smooth[i + w] + smooth[i + w + 1]
                         - smooth[i - w - 1] - 2 * smooth[i - w] - smooth[i - w + 1];
                magnitude[i] = MathF.Sqrt(gx * gx + gy * gy);
                double angle = Math.Atan2(gy, gx) * 180 / Math.PI;
                if (angle < 0) angle += 180;
                direction[i] = (byte)(angle < 22.5 || angle >= 157.5 ? 0 : angle < 67.5 ? 1 : angle < 112.5 ? 2 : 3);
            }

        var thin = new float[w * h];
        int[] offsets = { 1, w + 1, w, w - 1 };
        for (int y = 1; y < h - 1; y++)
            for (int x = 1; x < w - 1; x++)
            {
                int i = y * w + x;
                int o = offsets[direction[i]];
                if (magnitude[i] >= magnitude[i - o] && magnitude[i] > magnitude[i + o]) thin[i] = magnitude[i];
            }

        var candidates = thin.Where(v => v > 8).ToArray();
        var result = new Mask(w, h);
        if (candidates.Length == 0) return result;
        Array.Sort(candidates);
        double percentile = detail switch { DetailLevel.Low => 0.85, DetailLevel.High => 0.55, _ => 0.72 };
        float high = Math.Max(30, candidates[(int)(percentile * (candidates.Length - 1))]);
        float low = high * 0.4f;

        var stack = new Stack<int>();
        for (int i = 0; i < thin.Length; i++)
            if (thin[i] >= high) { result.Data[i] = true; stack.Push(i); }
        while (stack.Count > 0)
        {
            int i = stack.Pop();
            int x = i % w, y = i / w;
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int nx = x + dx, ny = y + dy;
                    if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                    int n = ny * w + nx;
                    if (!result.Data[n] && thin[n] >= low) { result.Data[n] = true; stack.Push(n); }
                }
        }
        result.RemoveSmallComponents(detail == DetailLevel.High ? 8 : 16);
        return result;
    }

    private static float[] Blur(float[] src, int w, int h, double sigma)
    {
        int radius = (int)Math.Ceiling(2 * sigma);
        var kernel = new float[2 * radius + 1];
        float sum = 0;
        for (int i = -radius; i <= radius; i++)
            sum += kernel[i + radius] = (float)Math.Exp(-i * i / (2 * sigma * sigma));
        for (int i = 0; i < kernel.Length; i++) kernel[i] /= sum;

        var tmp = new float[src.Length];
        var dst = new float[src.Length];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                for (int k = -radius; k <= radius; k++)
                    tmp[y * w + x] += kernel[k + radius] * src[y * w + Math.Clamp(x + k, 0, w - 1)];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                for (int k = -radius; k <= radius; k++)
                    dst[y * w + x] += kernel[k + radius] * tmp[Math.Clamp(y + k, 0, h - 1) * w + x];
        return dst;
    }

    /// <summary>Penipisan Zhang-Suen: garis tebal menjadi selebar 1 piksel.</summary>
    private static void Thin(Mask m)
    {
        var remove = new List<int>();
        bool changed = true;
        while (changed)
        {
            changed = false;
            for (int step = 0; step < 2; step++)
            {
                remove.Clear();
                for (int y = 1; y < m.Height - 1; y++)
                    for (int x = 1; x < m.Width - 1; x++)
                    {
                        if (!m[x, y]) continue;
                        bool p2 = m[x, y - 1], p3 = m[x + 1, y - 1], p4 = m[x + 1, y], p5 = m[x + 1, y + 1];
                        bool p6 = m[x, y + 1], p7 = m[x - 1, y + 1], p8 = m[x - 1, y], p9 = m[x - 1, y - 1];
                        bool[] ring = { p2, p3, p4, p5, p6, p7, p8, p9 };
                        int neighbours = 0, transitions = 0;
                        for (int i = 0; i < 8; i++)
                        {
                            if (ring[i]) neighbours++;
                            if (!ring[i] && ring[(i + 1) % 8]) transitions++;
                        }
                        if (neighbours < 2 || neighbours > 6 || transitions != 1) continue;
                        if (step == 0 ? (p2 && p4 && p6) || (p4 && p6 && p8) : (p2 && p4 && p8) || (p2 && p6 && p8)) continue;
                        remove.Add(y * m.Width + x);
                    }
                foreach (int i in remove) m.Data[i] = false;
                changed |= remove.Count > 0;
            }
        }
    }
}
