namespace SketchDrill.Core;

public readonly record struct Rgb(byte R, byte G, byte B);
public readonly record struct Hsv(double H, double S, double V);
public readonly record struct Lab(double L, double A, double B);

/// <param name="Score">0..100</param>
/// <param name="HueDiff">Positif = tebakan bergeser searah roda warna (derajat).</param>
public sealed record ColorResult(int Score, double DeltaE, double HueDiff, double SaturationDiff, double ValueDiff);

public static class ColorMath
{
    public static ColorResult Compare(Rgb actual, Rgb guess)
    {
        double de = DeltaE2000(ToLab(actual), ToLab(guess));
        Hsv a = ToHsv(actual), g = ToHsv(guess);
        double hue = ((g.H - a.H + 540) % 360) - 180;
        // Warna abu-abu tidak punya hue yang berarti.
        if (a.S < 0.08 || g.S < 0.08) hue = 0;
        return new ColorResult((int)Math.Round(Math.Clamp(100 - 2 * de, 0, 100)), de, hue,
            (g.S - a.S) * 100, (g.V - a.V) * 100);
    }

    /// <summary>Rata-rata warna di sekitar titik, supaya noise foto tidak mengganggu.</summary>
    public static Rgb Sample(PixelImage image, int x, int y, int radius = 3)
    {
        long r = 0, g = 0, b = 0, n = 0;
        for (int yy = Math.Max(0, y - radius); yy <= Math.Min(image.Height - 1, y + radius); yy++)
            for (int xx = Math.Max(0, x - radius); xx <= Math.Min(image.Width - 1, x + radius); xx++)
            {
                var p = image.Get(xx, yy);
                r += p.R; g += p.G; b += p.B; n++;
            }
        return new Rgb((byte)(r / n), (byte)(g / n), (byte)(b / n));
    }

    public static Hsv ToHsv(Rgb c)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
        double h = 0;
        if (d > 0)
        {
            if (max == r) h = 60 * ((g - b) / d % 6);
            else if (max == g) h = 60 * ((b - r) / d + 2);
            else h = 60 * ((r - g) / d + 4);
        }
        if (h < 0) h += 360;
        return new Hsv(h, max == 0 ? 0 : d / max, max);
    }

    public static Rgb FromHsv(Hsv hsv)
    {
        double h = ((hsv.H % 360) + 360) % 360;
        double c = hsv.V * hsv.S;
        double x = c * (1 - Math.Abs(h / 60 % 2 - 1));
        double m = hsv.V - c;
        var (r, g, b) = ((int)(h / 60)) switch
        {
            0 => (c, x, 0.0),
            1 => (x, c, 0.0),
            2 => (0.0, c, x),
            3 => (0.0, x, c),
            4 => (x, 0.0, c),
            _ => (c, 0.0, x),
        };
        static byte To(double v) => (byte)Math.Round(Math.Clamp(v, 0, 1) * 255);
        return new Rgb(To(r + m), To(g + m), To(b + m));
    }

    public static Lab ToLab(Rgb c)
    {
        static double Linear(byte v)
        {
            double s = v / 255.0;
            return s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }
        double r = Linear(c.R), g = Linear(c.G), b = Linear(c.B);
        double x = (0.4124564 * r + 0.3575761 * g + 0.1804375 * b) / 0.95047;
        double y = 0.2126729 * r + 0.7151522 * g + 0.0721750 * b;
        double z = (0.0193339 * r + 0.1191920 * g + 0.9503041 * b) / 1.08883;
        static double F(double t) => t > 216.0 / 24389 ? Math.Cbrt(t) : (24389.0 / 27 * t + 16) / 116;
        return new Lab(116 * F(y) - 16, 500 * (F(x) - F(y)), 200 * (F(y) - F(z)));
    }

    public static double DeltaE2000(Lab p, Lab q)
    {
        static double Rad(double d) => d * Math.PI / 180;
        static double Pow7(double v) => Math.Pow(v, 7);
        const double k25 = 6103515625.0; // 25^7

        double c1 = Math.Sqrt(p.A * p.A + p.B * p.B), c2 = Math.Sqrt(q.A * q.A + q.B * q.B);
        double cBar = (c1 + c2) / 2;
        double g = 0.5 * (1 - Math.Sqrt(Pow7(cBar) / (Pow7(cBar) + k25)));
        double a1 = (1 + g) * p.A, a2 = (1 + g) * q.A;
        double cp1 = Math.Sqrt(a1 * a1 + p.B * p.B), cp2 = Math.Sqrt(a2 * a2 + q.B * q.B);
        static double Hue(double a, double b)
        {
            if (a == 0 && b == 0) return 0;
            double h = Math.Atan2(b, a) * 180 / Math.PI;
            return h < 0 ? h + 360 : h;
        }
        double h1 = Hue(a1, p.B), h2 = Hue(a2, q.B);

        double dL = q.L - p.L, dC = cp2 - cp1, dh = 0;
        if (cp1 * cp2 != 0)
        {
            dh = h2 - h1;
            if (dh > 180) dh -= 360;
            else if (dh < -180) dh += 360;
        }
        double dH = 2 * Math.Sqrt(cp1 * cp2) * Math.Sin(Rad(dh / 2));

        double lBar = (p.L + q.L) / 2, cpBar = (cp1 + cp2) / 2, hBar = h1 + h2;
        if (cp1 * cp2 != 0)
        {
            if (Math.Abs(h1 - h2) > 180) hBar += hBar < 360 ? 360 : -360;
            hBar /= 2;
        }

        double t = 1 - 0.17 * Math.Cos(Rad(hBar - 30)) + 0.24 * Math.Cos(Rad(2 * hBar))
                     + 0.32 * Math.Cos(Rad(3 * hBar + 6)) - 0.20 * Math.Cos(Rad(4 * hBar - 63));
        double dTheta = 30 * Math.Exp(-Math.Pow((hBar - 275) / 25, 2));
        double rc = 2 * Math.Sqrt(Pow7(cpBar) / (Pow7(cpBar) + k25));
        double sl = 1 + 0.015 * Math.Pow(lBar - 50, 2) / Math.Sqrt(20 + Math.Pow(lBar - 50, 2));
        double sc = 1 + 0.045 * cpBar;
        double sh = 1 + 0.015 * cpBar * t;
        double rt = -Math.Sin(Rad(2 * dTheta)) * rc;

        double l = dL / sl, c = dC / sc, h = dH / sh;
        return Math.Sqrt(l * l + c * c + h * h + rt * c * h);
    }
}
