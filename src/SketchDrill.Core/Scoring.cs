namespace SketchDrill.Core;

/// <summary>Perbesaran terhadap titik pusat (Cx, Cy) lalu digeser (Dx, Dy).</summary>
public readonly record struct Alignment(double Scale, double Dx, double Dy, double Cx, double Cy)
{
    public static readonly Alignment Identity = new(1, 0, 0, 0, 0);
    public Vec Apply(Vec p) => new((p.X - Cx) * Scale + Cx + Dx, (p.Y - Cy) * Scale + Cy + Dy);
    public Vec Invert(Vec p) => new((p.X - Dx - Cx) / Scale + Cx, (p.Y - Dy - Cy) / Scale + Cy);
}

/// <param name="Score">0..100</param>
/// <param name="Precision">Persentase garismu yang dekat dengan garis acuan.</param>
/// <param name="Coverage">Persentase garis acuan yang tertangkap.</param>
public sealed record LineResult(int Score, double Precision, double Coverage, Alignment Alignment);

public static class LineScorer
{
    public static double Tolerance(int width, int height, int strictness) =>
        Math.Sqrt((double)width * width + (double)height * height) *
        (strictness switch { 0 => 0.02, 2 => 0.007, _ => 0.012 });

    public static LineResult Score(Mask reference, IReadOnlyList<IReadOnlyList<Vec>> strokes,
                                   double tolerance, bool align)
    {
        var user = Rasterizer.Lines(strokes, reference.Width, reference.Height);
        // Kanvas seukuran acuan, jadi koordinat titiknya sama.
        var userPoints = user.Points();
        var refPoints = reference.Points();
        if (userPoints.Count == 0 || refPoints.Count == 0)
            return new LineResult(0, 0, 0, Alignment.Identity);

        var refDistance = DistanceTransform.Compute(reference);
        var userDistance = DistanceTransform.Compute(user);
        var userSample = Sample(userPoints, 2000);
        var refSample = Sample(refPoints, 2000);
        int w = reference.Width, h = reference.Height;

        (double P, double R, double F) Evaluate(Alignment a, double tol, List<Vec> us, List<Vec> rs)
        {
            double p = 0, r = 0;
            foreach (var point in us) p += Credit(Lookup(refDistance, w, h, a.Apply(point)), tol);
            foreach (var point in rs) r += Credit(Lookup(userDistance, w, h, a.Invert(point)) * a.Scale, tol);
            p /= us.Count;
            r /= rs.Count;
            return (p, r, p + r > 0 ? 2 * p * r / (p + r) : 0);
        }

        var best = Alignment.Identity;
        if (align)
        {
            var (ucx, ucy, uw, uh) = Box(userPoints);
            var (rcx, rcy, rw, rh) = Box(refPoints);
            double boxScale = Math.Clamp(Math.Sqrt(rw * rh / (uw * uh)), 0.5, 2.0);
            var starts = new[]
            {
                new Alignment(1, 0, 0, ucx, ucy),
                new Alignment(1, rcx - ucx, rcy - ucy, ucx, ucy),
                new Alignment(boxScale, rcx - ucx, rcy - ucy, ucx, ucy),
            };
            double bestValue = -1;
            foreach (var start in starts)
            {
                var found = Search(start, a => Evaluate(a, tolerance * 3, userSample, refSample).F, tolerance * 4);
                found = Search(found, a => Evaluate(a, tolerance, userSample, refSample).F, tolerance);
                double value = Evaluate(found, tolerance, userSample, refSample).F;
                if (value > bestValue) { bestValue = value; best = found; }
            }
        }

        var final = Evaluate(best, tolerance, userPoints, refPoints);
        if (align)
        {
            // Penyejajaran tidak boleh menurunkan nilai.
            var raw = Evaluate(Alignment.Identity, tolerance, userPoints, refPoints);
            if (raw.F > final.F) { final = raw; best = Alignment.Identity; }
        }
        return new LineResult((int)Math.Round(final.F * 100), final.P * 100, final.R * 100, best);
    }

    private static Alignment Search(Alignment start, Func<Alignment, double> value, double firstStep)
    {
        var current = start;
        double currentValue = value(current);
        double move = firstStep, zoom = 0.08;
        while (move >= 0.75)
        {
            bool improved = false;
            Alignment[] next =
            {
                current with { Dx = current.Dx + move }, current with { Dx = current.Dx - move },
                current with { Dy = current.Dy + move }, current with { Dy = current.Dy - move },
                current with { Scale = Math.Min(2.0, current.Scale * (1 + zoom)) },
                current with { Scale = Math.Max(0.5, current.Scale / (1 + zoom)) },
            };
            foreach (var candidate in next)
            {
                double v = value(candidate);
                if (v > currentValue + 1e-9) { current = candidate; currentValue = v; improved = true; }
            }
            if (!improved) { move /= 2; zoom /= 2; }
        }
        return current;
    }

    internal static double Credit(double distance, double tolerance) =>
        distance <= tolerance ? 1 : distance >= 2 * tolerance ? 0 : (2 * tolerance - distance) / tolerance;

    private static double Lookup(float[] distance, int w, int h, Vec p)
    {
        int x = Math.Clamp((int)Math.Round(p.X), 0, w - 1);
        int y = Math.Clamp((int)Math.Round(p.Y), 0, h - 1);
        double outX = p.X - Math.Clamp(p.X, 0, w - 1), outY = p.Y - Math.Clamp(p.Y, 0, h - 1);
        return distance[y * w + x] + Math.Sqrt(outX * outX + outY * outY);
    }

    private static (double Cx, double Cy, double W, double H) Box(List<Vec> points)
    {
        double minX = points.Min(p => p.X), maxX = points.Max(p => p.X);
        double minY = points.Min(p => p.Y), maxY = points.Max(p => p.Y);
        return ((minX + maxX) / 2, (minY + maxY) / 2, Math.Max(1, maxX - minX), Math.Max(1, maxY - minY));
    }

    private static List<Vec> Sample(List<Vec> points, int max)
    {
        if (points.Count <= max) return points;
        double step = (double)points.Count / max;
        return Enumerable.Range(0, max).Select(i => points[(int)(i * step)]).ToList();
    }
}

public sealed record SilhouetteResult(int Score, double Missing, double Excess, Alignment Alignment);

public static class SilhouetteScorer
{
    public static SilhouetteResult Score(Mask reference, Mask user, bool align)
    {
        if (reference.Width != user.Width || reference.Height != user.Height)
            throw new ArgumentException("Ukuran mask harus sama.");
        if (user.Count() == 0 || reference.Count() == 0)
            return new SilhouetteResult(0, 100, 0, Alignment.Identity);

        var best = Alignment.Identity;
        if (align)
        {
            var (ux, uy, uArea) = Centre(user);
            var (rx, ry, rArea) = Centre(reference);
            double scale = Math.Clamp(Math.Sqrt(rArea / uArea), 0.5, 2.0);
            var current = new Alignment(scale, rx - ux, ry - uy, ux, uy);
            double value = Iou(reference, user, current, 2);
            double move = 8, zoom = 0.08;
            while (move >= 1)
            {
                bool improved = false;
                Alignment[] next =
                {
                    current with { Dx = current.Dx + move }, current with { Dx = current.Dx - move },
                    current with { Dy = current.Dy + move }, current with { Dy = current.Dy - move },
                    current with { Scale = Math.Min(2.0, current.Scale * (1 + zoom)) },
                    current with { Scale = Math.Max(0.5, current.Scale / (1 + zoom)) },
                };
                foreach (var candidate in next)
                {
                    double v = Iou(reference, user, candidate, 2);
                    if (v > value + 1e-9) { current = candidate; value = v; improved = true; }
                }
                if (!improved) { move /= 2; zoom /= 2; }
            }
            if (Iou(reference, user, current, 1) > Iou(reference, user, Alignment.Identity, 1)) best = current;
        }

        var placed = Transform(user, best);
        int both = 0, onlyRef = 0, onlyUser = 0, refCount = 0;
        for (int i = 0; i < placed.Data.Length; i++)
        {
            bool r = reference.Data[i], u = placed.Data[i];
            if (r) refCount++;
            if (r && u) both++;
            else if (r) onlyRef++;
            else if (u) onlyUser++;
        }
        double iou = (double)both / Math.Max(1, both + onlyRef + onlyUser);
        return new SilhouetteResult((int)Math.Round(iou * 100),
            100.0 * onlyRef / refCount, 100.0 * onlyUser / refCount, best);
    }

    public static Mask Transform(Mask source, Alignment a)
    {
        var result = new Mask(source.Width, source.Height);
        for (int y = 0; y < source.Height; y++)
            for (int x = 0; x < source.Width; x++)
            {
                var p = a.Invert(new Vec(x, y));
                result[x, y] = source.Contains((int)Math.Round(p.X), (int)Math.Round(p.Y));
            }
        return result;
    }

    private static double Iou(Mask reference, Mask user, Alignment a, int step)
    {
        int both = 0, any = 0;
        for (int y = 0; y < reference.Height; y += step)
            for (int x = 0; x < reference.Width; x += step)
            {
                var p = a.Invert(new Vec(x, y));
                bool r = reference[x, y], u = user.Contains((int)Math.Round(p.X), (int)Math.Round(p.Y));
                if (r && u) both++;
                if (r || u) any++;
            }
        return any == 0 ? 0 : (double)both / any;
    }

    private static (double X, double Y, double Area) Centre(Mask m)
    {
        var points = m.Points();
        return (points.Average(p => p.X), points.Average(p => p.Y), points.Count);
    }
}
