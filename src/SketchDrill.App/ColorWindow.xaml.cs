using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using SketchDrill.Core;

namespace SketchDrill.Desktop;

public partial class ColorWindow : Window
{
    private const int PointsPerImage = 3;

    private readonly SessionConfig _config;
    private readonly IReadOnlyList<ImageItem> _items;
    private readonly DispatcherTimer _hide = new() { Interval = TimeSpan.FromSeconds(5) };
    private readonly List<int> _scores = new();
    private PixelImage? _image;
    private Rgb _actual;
    private int _imageIndex, _point;
    private bool _closed;

    public ColorWindow(SessionConfig config, IReadOnlyList<ImageItem> items)
    {
        _config = config;
        _items = items;
        InitializeComponent();
        _hide.Tick += (_, _) => { _hide.Stop(); PictureHost.Visibility = Visibility.Hidden; };
        Loaded += async (_, _) => await LoadImageAsync();
        Closed += (_, _) => { _closed = true; _hide.Stop(); };
    }

    private async Task LoadImageAsync()
    {
        GuessButton.IsEnabled = false;
        while (_imageIndex < _items.Count)
        {
            var item = _items[_imageIndex];
            try
            {
                var source = await item.Load();
                if (_closed) return;
                _image = ImageTools.Prepare(source, _config.Flip, _config.Grayscale);
                Picture.Source = ImageTools.ToBitmap(_image);
                Picture.Width = MarkerLayer.Width = _image.Width;
                Picture.Height = MarkerLayer.Height = _image.Height;
                CreditText.Text = item.Credit;
                _point = 0;
                NewPoint();
                return;
            }
            catch (Exception error)
            {
                if (_closed) return;
                MessageBox.Show(this, $"{item.Name} dilewati: {error.Message}", "SketchDrill");
                _imageIndex++;
            }
        }
        var average = _scores.Count == 0 ? 0 : _scores.Average();
        MessageBox.Show(this, $"Selesai. Rata-rata: {average:F0}", "SketchDrill");
        Close();
    }

    private void NewPoint()
    {
        if (_image == null) return;
        int x = Random.Shared.Next(_image.Width / 10, Math.Max(_image.Width / 10 + 1, _image.Width * 9 / 10));
        int y = Random.Shared.Next(_image.Height / 10, Math.Max(_image.Height / 10 + 1, _image.Height * 9 / 10));
        _actual = ColorMath.Sample(_image, x, y);
        foreach (var ring in new[] { OuterRing, InnerRing })
        {
            Canvas.SetLeft(ring, x - ring.Width / 2);
            Canvas.SetTop(ring, y - ring.Height / 2);
        }
        ProgressText.Text = $"Gambar {_imageIndex + 1} dari {_items.Count}, titik {_point + 1} dari {PointsPerImage}";
        Picker.Reset();
        PictureHost.Visibility = Visibility.Visible;
        ResultPanel.Visibility = Visibility.Collapsed;
        GuessButton.IsEnabled = true;
        if (MemoryBox.IsChecked == true) _hide.Start();
    }

    private void OnGuess(object sender, RoutedEventArgs e)
    {
        _hide.Stop();
        PictureHost.Visibility = Visibility.Visible;
        GuessButton.IsEnabled = false;
        var guess = Picker.Value;
        var result = ColorMath.Compare(_actual, guess);
        ActualSwatch.Background = ImageTools.Brush(_actual);
        GuessSwatch.Background = ImageTools.Brush(guess);
        ResultText.Text = $"Selisih warna (ΔE2000): {result.DeltaE:F1}\n" +
                          $"Hue: {result.HueDiff:+0;-0;0}°\nSaturasi: {result.SaturationDiff:+0;-0;0}%\n" +
                          $"Terang-gelap: {result.ValueDiff:+0;-0;0}%";
        ScoreText.Text = result.Score.ToString();
        ResultPanel.Visibility = Visibility.Visible;
        _scores.Add(result.Score);
        App.Store.AddHistory(new HistoryEntry(DateTime.Now, "Warna", result.Score, 0, _items[_imageIndex].Name));
    }

    private async void OnNext(object sender, RoutedEventArgs e)
    {
        ResultPanel.Visibility = Visibility.Collapsed;
        _point++;
        if (_point < PointsPerImage)
        {
            NewPoint();
            return;
        }
        _imageIndex++;
        await LoadImageAsync();
    }
}
