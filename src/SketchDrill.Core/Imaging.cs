namespace SketchDrill.Core;

public readonly record struct Vec(double X, double Y);

/// <summary>Gambar BGRA 8-bit (urutan byte sama dengan PixelFormats.Bgra32 di WPF).</summary>
public sealed class PixelImage
{
    public int Width { get; }
    public int Height { get; }
    public byte[] Bgra { get; }

    public PixelImage(int width, int height, byte[]? bgra = null)
    {
        if (width < 1 || height < 1) throw new ArgumentOutOfRangeException(nameof(width));
        Width = width;
        Height = height;
        Bgra = bgra ?? new byte[width * height * 4];
        if (Bgra.Length != width * height * 4) throw new ArgumentException("Ukuran buffer tidak cocok.");
    }

    public (byte R, byte G, byte B, byte A) Get(int x, int y)
    {
        int i = (y * Width + x) * 4;
        return (Bgra[i + 2], Bgra[i + 1], Bgra[i], Bgra[i + 3]);
    }

    public void Set(int x, int y, byte r, byte g, byte b, byte a = 255)
    {
        int i = (y * Width + x) * 4;
        Bgra[i] = b; Bgra[i + 1] = g; Bgra[i + 2] = r; Bgra[i + 3] = a;
    }

    /// <summary>Nilai terang 0..255; bagian transparan dianggap putih.</summary>
    public float[] ToGray()
    {
        var gray = new float[Width * Height];
        for (int p = 0, i = 0; p < gray.Length; p++, i += 4)
        {
            float a = Bgra[i + 3] / 255f;
            float v = 0.114f * Bgra[i] + 0.587f * Bgra[i + 1] + 0.299f * Bgra[i + 2];
            gray[p] = v * a + 255f * (1 - a);
        }
        return gray;
    }
}

public sealed class Mask
{
    public int Width { get; }
    public int Height { get; }
    public bool[] Data { get; }

    public Mask(int width, int height)
    {
        Width = width;
        Height = height;
        Data = new bool[width * height];
    }

    public bool this[int x, int y]
    {
        get => Data[y * Width + x];
        set => Data[y * Width + x] = value;
    }

    public bool Contains(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height && Data[y * Width + x];

    public int Count() => Data.Count(v => v);

    public List<Vec> Points()
    {
        var list = new List<Vec>();
        for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
                if (this[x, y]) list.Add(new Vec(x, y));
        return list;
    }

    public Mask Dilate(int radius)
    {
        var result = new Mask(Width, Height);
        var distance = DistanceTransform.Compute(this);
        for (int i = 0; i < Data.Length; i++) result.Data[i] = distance[i] <= radius;
        return result;
    }

    /// <summary>Hapus gumpalan piksel (8 arah) yang lebih kecil dari minSize.</summary>
    public void RemoveSmallComponents(int minSize)
    {
        foreach (var component in Components())
            if (component.Count < minSize)
                foreach (int i in component) Data[i] = false;
    }

    public List<List<int>> Components()
    {
        var seen = new bool[Data.Length];
        var all = new List<List<int>>();
        var stack = new Stack<int>();
        for (int start = 0; start < Data.Length; start++)
        {
            if (!Data[start] || seen[start]) continue;
            var component = new List<int>();
            seen[start] = true;
            stack.Push(start);
            while (stack.Count > 0)
            {
                int i = stack.Pop();
                component.Add(i);
                int x = i % Width, y = i / Width;
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int nx = x + dx, ny = y + dy;
                        if (nx < 0 || ny < 0 || nx >= Width || ny >= Height) continue;
                        int n = ny * Width + nx;
                        if (Data[n] && !seen[n]) { seen[n] = true; stack.Push(n); }
                    }
            }
            all.Add(component);
        }
        return all;
    }
}

public static class Rasterizer
{
    /// <summary>Gambar garis-garis (kumpulan titik) menjadi mask selebar 1 piksel.</summary>
    public static Mask Lines(IEnumerable<IReadOnlyList<Vec>> strokes, int width, int height)
    {
        var mask = new Mask(width, height);
        foreach (var stroke in strokes)
        {
            if (stroke.Count == 1) Plot(mask, stroke[0].X, stroke[0].Y);
            for (int i = 1; i < stroke.Count; i++)
            {
                Vec a = stroke[i - 1], b = stroke[i];
                int steps = (int)Math.Ceiling(Math.Max(Math.Abs(b.X - a.X), Math.Abs(b.Y - a.Y)));
                steps = Math.Clamp(steps, 1, 4 * (width + height));
                for (int s = 0; s <= steps; s++)
                {
                    double t = (double)s / steps;
                    Plot(mask, a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);
                }
            }
        }
        return mask;
    }

    private static void Plot(Mask mask, double x, double y)
    {
        int ix = (int)Math.Round(x), iy = (int)Math.Round(y);
        if (ix >= 0 && iy >= 0 && ix < mask.Width && iy < mask.Height) mask[ix, iy] = true;
    }
}

/// <summary>Jarak Euclid ke piksel aktif terdekat (Felzenszwalb dan Huttenlocher).</summary>
public static class DistanceTransform
{
    private const double Far = 1e12;

    public static float[] Compute(Mask mask)
    {
        int w = mask.Width, h = mask.Height;
        var grid = new double[w * h];
        for (int i = 0; i < grid.Length; i++) grid[i] = mask.Data[i] ? 0 : Far;

        var line = new double[Math.Max(w, h)];
        for (int x = 0; x < w; x++)
        {
            for (int y = 0; y < h; y++) line[y] = grid[y * w + x];
            var d = OneDimension(line, h);
            for (int y = 0; y < h; y++) grid[y * w + x] = d[y];
        }
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++) line[x] = grid[y * w + x];
            var d = OneDimension(line, w);
            for (int x = 0; x < w; x++) grid[y * w + x] = d[x];
        }

        var result = new float[w * h];
        for (int i = 0; i < result.Length; i++) result[i] = (float)Math.Sqrt(grid[i]);
        return result;
    }

    private static double[] OneDimension(double[] f, int n)
    {
        var d = new double[n];
        var v = new int[n];
        var z = new double[n + 1];
        int k = 0;
        z[0] = double.NegativeInfinity;
        z[1] = double.PositiveInfinity;
        for (int q = 1; q < n; q++)
        {
            double s;
            while (true)
            {
                s = (f[q] + (double)q * q - (f[v[k]] + (double)v[k] * v[k])) / (2.0 * q - 2.0 * v[k]);
                if (s > z[k]) break;
                k--;
            }
            k++;
            v[k] = q;
            z[k] = s;
            z[k + 1] = double.PositiveInfinity;
        }
        k = 0;
        for (int q = 0; q < n; q++)
        {
            while (z[k + 1] < q) k++;
            d[q] = (double)(q - v[k]) * (q - v[k]) + f[v[k]];
        }
        return d;
    }
}
