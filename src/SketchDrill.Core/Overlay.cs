namespace SketchDrill.Core;

/// <summary>Menumpuk referensi dan gambar pengguna menjadi satu gambar hasil.</summary>
public static class Overlay
{
    public static PixelImage Lines(PixelImage reference, Mask edges, IReadOnlyList<IReadOnlyList<Vec>> strokes,
                                   Alignment alignment, double tolerance, double referenceOpacity)
    {
        var placed = strokes.Select(s => (IReadOnlyList<Vec>)s.Select(alignment.Apply).ToList()).ToList();
        var user = Rasterizer.Lines(placed, edges.Width, edges.Height);
        var result = Background(reference, referenceOpacity);
        var toUser = DistanceTransform.Compute(user);
        var toEdge = DistanceTransform.Compute(edges);

        for (int y = 0; y < edges.Height; y++)
            for (int x = 0; x < edges.Width; x++)
            {
                if (!edges[x, y]) continue;
                if (toUser[y * edges.Width + x] <= tolerance) result.Set(x, y, 40, 110, 220);   // tertangkap: biru
                else result.Set(x, y, 240, 160, 30);                                             // terlewat: jingga
            }
        for (int y = 0; y < user.Height; y++)
            for (int x = 0; x < user.Width; x++)
            {
                if (!user[x, y]) continue;
                bool good = toEdge[y * user.Width + x] <= tolerance;
                for (int dy = 0; dy <= 1; dy++)
                    for (int dx = 0; dx <= 1; dx++)
                    {
                        if (x + dx >= user.Width || y + dy >= user.Height) continue;
                        if (good) result.Set(x + dx, y + dy, 20, 160, 70);                       // tepat: hijau
                        else result.Set(x + dx, y + dy, 220, 40, 40);                            // meleset: merah
                    }
            }
        return result;
    }

    public static PixelImage Silhouette(PixelImage reference, Mask target, Mask user, Alignment alignment,
                                        double referenceOpacity)
    {
        var placed = SilhouetteScorer.Transform(user, alignment);
        var result = Background(reference, referenceOpacity);
        for (int y = 0; y < target.Height; y++)
            for (int x = 0; x < target.Width; x++)
            {
                bool r = target[x, y], u = placed[x, y];
                if (!r && !u) continue;
                var (cr, cg, cb) = r && u ? (45, 45, 45) : r ? (50, 120, 230) : (225, 55, 55);
                var p = result.Get(x, y);
                result.Set(x, y, (byte)((p.R + 3 * cr) / 4), (byte)((p.G + 3 * cg) / 4), (byte)((p.B + 3 * cb) / 4));
            }
        return result;
    }

    private static PixelImage Background(PixelImage reference, double opacity)
    {
        var result = new PixelImage(reference.Width, reference.Height);
        opacity = Math.Clamp(opacity, 0, 1);
        for (int y = 0; y < reference.Height; y++)
            for (int x = 0; x < reference.Width; x++)
            {
                var p = reference.Get(x, y);
                double a = opacity * p.A / 255.0;
                byte Mix(byte v) => (byte)Math.Round(v * a + 255 * (1 - a));
                result.Set(x, y, Mix(p.R), Mix(p.G), Mix(p.B));
            }
        return result;
    }
}
