using System.IO;
using System.Windows;
using System.Windows.Ink;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using SketchDrill.Core;

namespace SketchDrill.Desktop;

public enum PracticeMode { Line, Silhouette, Color }

public sealed record SessionConfig(PracticeMode Mode, bool Flip, bool Grayscale, int Strictness,
                                   DetailLevel Detail, ReferenceKind Kind, bool SubjectOnly);

/// <summary>Satu gambar latihan; baru dimuat saat gilirannya tiba.</summary>
public sealed record ImageItem(string Name, Func<Task<BitmapSource>> Load, string Credit = "");

/// <summary>Satu baris angka dengan bar di layar hasil.</summary>
public sealed record Metric(string Label, string Text, double Value);

public sealed record LegendItem(Brush Color, string Text);

public static class ImageTools
{
    public static BitmapSource Load(string path)
    {
        using var stream = File.OpenRead(path);
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
        image.StreamSource = stream;
        image.EndInit();
        image.Freeze();
        return image;
    }

    /// <summary>Ubah ukuran sehingga sisi terpanjang = longSide, dalam format BGRA.</summary>
    public static PixelImage ToPixels(BitmapSource source, int longSide)
    {
        double scale = (double)longSide / Math.Max(source.PixelWidth, source.PixelHeight);
        var scaled = new TransformedBitmap(source, new ScaleTransform(scale, scale));
        var converted = new FormatConvertedBitmap(scaled, PixelFormats.Bgra32, null, 0);
        var result = new PixelImage(converted.PixelWidth, converted.PixelHeight);
        converted.CopyPixels(result.Bgra, result.Width * 4, 0);
        return result;
    }

    public static BitmapSource ToBitmap(PixelImage image)
    {
        var bitmap = BitmapSource.Create(image.Width, image.Height, 96, 96, PixelFormats.Bgra32, null,
                                         image.Bgra, image.Width * 4);
        bitmap.Freeze();
        return bitmap;
    }

    public static PixelImage Prepare(BitmapSource source, bool flip, bool grayscale)
    {
        var image = ToPixels(source, 1000);
        if (!flip && !grayscale) return image;
        var result = new PixelImage(image.Width, image.Height);
        for (int y = 0; y < image.Height; y++)
            for (int x = 0; x < image.Width; x++)
            {
                var p = image.Get(flip ? image.Width - 1 - x : x, y);
                if (grayscale)
                {
                    byte v = (byte)Math.Round(0.299 * p.R + 0.587 * p.G + 0.114 * p.B);
                    p = (v, v, v, p.A);
                }
                result.Set(x, y, p.R, p.G, p.B, p.A);
            }
        return result;
    }

    public static SolidColorBrush Brush(Rgb c) => new(Color.FromRgb(c.R, c.G, c.B));
}

/// <summary>Pemisah objek dan latar. Pakai U²-Net (offline); kalau gagal, cara sederhana.</summary>
public sealed class Segmenter : IDisposable
{
    private readonly InferenceSession? _session;
    public string Problem { get; } = "";

    public Segmenter()
    {
        try
        {
            _session = new InferenceSession(Path.Combine(AppContext.BaseDirectory, "Models", "u2netp.onnx"));
        }
        catch (Exception e)
        {
            Problem = "Model pemisah latar tidak bisa dimuat, memakai cara sederhana. " + e.Message;
        }
    }

    public Mask Run(PixelImage image)
    {
        if (_session == null) return SimpleSegmenter.Segment(image);
        var tensor = new DenseTensor<float>(U2Net.MakeInput(image), new[] { 1, 3, U2Net.Size, U2Net.Size });
        var inputs = new[] { NamedOnnxValue.CreateFromTensor(_session.InputMetadata.Keys.First(), tensor) };
        using var outputs = _session.Run(inputs);
        return U2Net.ToMask(outputs.First().AsEnumerable<float>().ToArray(), image.Width, image.Height);
    }

    public void Dispose() => _session?.Dispose();
}

/// <summary>Goresan yang bagian dalamnya terisi, untuk teknik "lasso isi" pada siluet.</summary>
public sealed class LassoStroke : Stroke
{
    public LassoStroke(System.Windows.Input.StylusPointCollection points, DrawingAttributes attributes)
        : base(points, attributes) { }

    protected override void DrawCore(DrawingContext drawingContext, DrawingAttributes drawingAttributes)
    {
        var geometry = new StreamGeometry { FillRule = FillRule.Nonzero };
        using (var context = geometry.Open())
        {
            context.BeginFigure(StylusPoints[0].ToPoint(), true, true);
            var rest = new List<Point>();
            for (int i = 1; i < StylusPoints.Count; i++) rest.Add(StylusPoints[i].ToPoint());
            context.PolyLineTo(rest, true, true);
        }
        geometry.Freeze();
        drawingContext.DrawGeometry(new SolidColorBrush(drawingAttributes.Color), null, geometry);
    }
}
