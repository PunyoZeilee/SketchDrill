namespace SketchDrill.Core;

/// <summary>Persiapan data untuk model U²-Net (u2netp.onnx) dan pembacaan hasilnya.</summary>
public static class U2Net
{
    public const int Size = 320;

    public static float[] MakeInput(PixelImage image)
    {
        var small = new float[3 * Size * Size];
        float max = 1;
        for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
            {
                double sx = (x + 0.5) * image.Width / Size - 0.5, sy = (y + 0.5) * image.Height / Size - 0.5;
                int x0 = Math.Clamp((int)Math.Floor(sx), 0, image.Width - 1), x1 = Math.Min(x0 + 1, image.Width - 1);
                int y0 = Math.Clamp((int)Math.Floor(sy), 0, image.Height - 1), y1 = Math.Min(y0 + 1, image.Height - 1);
                double fx = Math.Clamp(sx - x0, 0, 1), fy = Math.Clamp(sy - y0, 0, 1);
                for (int channel = 0; channel < 3; channel++)
                {
                    int b = 2 - channel; // buffer BGRA, model minta RGB
                    double top = image.Bgra[(y0 * image.Width + x0) * 4 + b] * (1 - fx) + image.Bgra[(y0 * image.Width + x1) * 4 + b] * fx;
                    double bottom = image.Bgra[(y1 * image.Width + x0) * 4 + b] * (1 - fx) + image.Bgra[(y1 * image.Width + x1) * 4 + b] * fx;
                    float v = (float)(top * (1 - fy) + bottom * fy);
                    small[channel * Size * Size + y * Size + x] = v;
                    max = Math.Max(max, v);
                }
            }

        float[] mean = { 0.485f, 0.456f, 0.406f }, std = { 0.229f, 0.224f, 0.225f };
        for (int channel = 0; channel < 3; channel++)
            for (int i = 0; i < Size * Size; i++)
            {
                int k = channel * Size * Size + i;
                small[k] = (small[k] / max - mean[channel]) / std[channel];
            }
        return small;
    }

    public static Mask ToMask(float[] output, int width, int height)
    {
        float min = float.MaxValue, max = float.MinValue;
        for (int i = 0; i < Size * Size; i++) { min = Math.Min(min, output[i]); max = Math.Max(max, output[i]); }
        float range = Math.Max(1e-6f, max - min);
        var mask = new Mask(width, height);
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int sx = Math.Min(Size - 1, x * Size / width), sy = Math.Min(Size - 1, y * Size / height);
                mask[x, y] = (output[sy * Size + sx] - min) / range > 0.5f;
            }
        return mask;
    }
}

/// <summary>Cadangan tanpa model: pakai transparansi, atau buang latar polos dari tepi gambar.</summary>
public static class SimpleSegmenter
{
    public static Mask Segment(PixelImage image, int threshold = 40)
    {
        int w = image.Width, h = image.Height;
        var mask = new Mask(w, h);
        int transparent = 0;
        for (int i = 3; i < image.Bgra.Length; i += 4) if (image.Bgra[i] < 128) transparent++;
        if (transparent > w * h / 100)
        {
            for (int i = 0; i < w * h; i++) mask.Data[i] = image.Bgra[i * 4 + 3] >= 128;
            return mask;
        }

        var border = new List<int>();
        for (int x = 0; x < w; x++) { border.Add(x); border.Add((h - 1) * w + x); }
        for (int y = 0; y < h; y++) { border.Add(y * w); border.Add(y * w + w - 1); }
        int Median(int channel)
        {
            var values = border.Select(i => (int)image.Bgra[i * 4 + channel]).OrderBy(v => v).ToList();
            return values[values.Count / 2];
        }
        int mb = Median(0), mg = Median(1), mr = Median(2);
        bool IsBackground(int i)
        {
            int db = image.Bgra[i * 4] - mb, dg = image.Bgra[i * 4 + 1] - mg, dr = image.Bgra[i * 4 + 2] - mr;
            return db * db + dg * dg + dr * dr <= threshold * threshold;
        }

        var background = new bool[w * h];
        var stack = new Stack<int>();
        foreach (int i in border)
            if (!background[i] && IsBackground(i)) { background[i] = true; stack.Push(i); }
        while (stack.Count > 0)
        {
            int i = stack.Pop();
            int x = i % w, y = i / w;
            void Visit(int n)
            {
                if (!background[n] && IsBackground(n)) { background[n] = true; stack.Push(n); }
            }
            if (x > 0) Visit(i - 1);
            if (x < w - 1) Visit(i + 1);
            if (y > 0) Visit(i - w);
            if (y < h - 1) Visit(i + w);
        }
        for (int i = 0; i < w * h; i++) mask.Data[i] = !background[i];
        mask.RemoveSmallComponents(Math.Max(20, w * h / 500));
        return mask;
    }
}
