using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SketchDrill.Core;

namespace SketchDrill.Desktop;

public partial class SessionWindow : Window
{
    private enum State { Loading, Drawing, Paused, Scoring, Review, Summary }

    private sealed record Round(ImageItem Item, PixelImage Analysis, Mask Target, double CanvasWidth, double CanvasHeight);

    private readonly SessionConfig _config;
    private readonly IReadOnlyList<ImageItem> _items;
    private readonly int[] _durations;
    private readonly Segmenter _segmenter;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly Stopwatch _clock = new();
    private readonly Stack<StrokeCollection> _undo = new();
    private readonly List<Metric> _summary = new();
    private readonly List<int> _scores = new();

    private State _state = State.Loading;
    private Round? _round;
    private Func<bool, double, PixelImage>? _render;
    private int _index, _score;
    private bool _closed;

    private bool IsSilhouette => _config.Mode == PracticeMode.Silhouette;

    public SessionWindow(SessionConfig config, IReadOnlyList<ImageItem> items, int[] durations, Segmenter segmenter)
    {
        _config = config;
        _items = items;
        _durations = durations;
        _segmenter = segmenter;
        InitializeComponent();

        if (IsSilhouette)
        {
            SizeSlider.Maximum = 150;
            SizeSlider.Value = 40;
            Ink.EditingModeInverted = InkCanvasEditingMode.None;
        }
        else
        {
            LassoTool.Visibility = Visibility.Collapsed;
        }
        ApplyTool();

        _timer.Tick += OnTick;
        Loaded += async (_, _) => await LoadRoundAsync();
        Closed += (_, _) => { _closed = true; _timer.Stop(); };
    }

    private async Task LoadRoundAsync()
    {
        _state = State.Loading;
        _timer.Stop();
        PauseButton.Content = "Jeda";
        ShowPanel(null, "Menyiapkan gambar...");
        var item = _items[_index % _items.Count];
        ProgressText.Text = $"Gambar {_index + 1} dari {_durations.Length}";
        CreditText.Text = item.Credit;
        try
        {
            var source = await item.Load();
            var display = ImageTools.Prepare(source, _config.Flip, _config.Grayscale);
            var displayBitmap = ImageTools.ToBitmap(display);
            var analysis = ImageTools.ToPixels(displayBitmap, 500);
            var target = await Task.Run(() => BuildTarget(analysis));
            if (_closed) return;
            if (target.Count() == 0) throw new InvalidOperationException("objek atau garisnya tidak terdeteksi");

            _round = new Round(item, analysis, target, display.Width, display.Height);
            ReferenceImage.Source = displayBitmap;
            ReferenceImage.Width = Ink.Width = display.Width;
            ReferenceImage.Height = Ink.Height = display.Height;
            Ink.Strokes = new StrokeCollection();
            _undo.Clear();
        }
        catch (Exception error)
        {
            if (_closed) return;
            MessageBox.Show(this, $"{item.Name} dilewati: {error.Message}", "SketchDrill");
            await AdvanceAsync();
            return;
        }

        _state = State.Drawing;
        ShowPanel(DrawPanel, "");
        _clock.Restart();
        _timer.Start();
        UpdateTimer();
    }

    /// <summary>Siluet asli, atau garis acuan, pada ukuran analisis.</summary>
    private Mask BuildTarget(PixelImage analysis)
    {
        if (IsSilhouette) return _segmenter.Run(analysis);

        var edges = EdgeDetector.Extract(analysis, _config.Kind, _config.Detail);
        bool lineArt = _config.Kind == ReferenceKind.LineArt ||
                       (_config.Kind == ReferenceKind.Auto && EdgeDetector.LooksLikeLineArt(analysis.ToGray()));
        if (!_config.SubjectOnly || lineArt) return edges;

        var subject = _segmenter.Run(analysis);
        if (subject.Count() < subject.Data.Length / 50) return edges;
        var area = subject.Dilate(6);
        var focused = new Mask(edges.Width, edges.Height);
        for (int i = 0; i < edges.Data.Length; i++) focused.Data[i] = edges.Data[i] && area.Data[i];
        return focused.Count() > 50 ? focused : edges;
    }

    private void ShowPanel(UIElement? panel, string message)
    {
        DrawPanel.Visibility = panel == DrawPanel ? Visibility.Visible : Visibility.Hidden;
        ReviewPanel.Visibility = panel == ReviewPanel ? Visibility.Visible : Visibility.Collapsed;
        SummaryPanel.Visibility = panel == SummaryPanel ? Visibility.Visible : Visibility.Collapsed;
        TimeButtons.IsEnabled = panel == DrawPanel || _state == State.Paused;
        MessageText.Text = message;
    }

    private double Remaining => _durations[_index] - _clock.Elapsed.TotalSeconds;

    private void UpdateTimer()
    {
        var left = TimeSpan.FromSeconds(Math.Max(0, Math.Ceiling(Remaining)));
        TimerText.Text = $"{(int)left.TotalMinutes}:{left.Seconds:00}";
        TimerBar.Value = Math.Clamp(Remaining / _durations[_index], 0, 1);
        TimerText.Foreground = (Brush)FindResource(Remaining <= 10 ? "NoticeBrush" : "TextBrush");
    }

    private async void OnTick(object? sender, EventArgs e)
    {
        if (_state != State.Drawing) return;
        UpdateTimer();
        // Tunggu pena diangkat supaya goresan terakhir ikut dinilai.
        if (Remaining <= 0 && Mouse.LeftButton == MouseButtonState.Released) await FinishAsync();
    }

    private async Task FinishAsync()
    {
        if (_state is not (State.Drawing or State.Paused) || _round == null) return;
        _state = State.Scoring;
        _timer.Stop();
        _clock.Stop();
        ShowPanel(null, "Menilai...");
        var round = _round;
        double tolerance = LineScorer.Tolerance(round.Analysis.Width, round.Analysis.Height, _config.Strictness);

        if (IsSilhouette)
        {
            var user = RenderSilhouette(round.Analysis.Width, round.Analysis.Height);
            var (raw, aligned) = await Task.Run(() =>
                (SilhouetteScorer.Score(round.Target, user, false), SilhouetteScorer.Score(round.Target, user, true)));
            _score = aligned.Score;
            ShowResult(new[]
                {
                    new Metric("Posisi apa adanya", raw.Score.ToString(), raw.Score),
                    new Metric("Kurang terisi", $"{aligned.Missing:F0}%", aligned.Missing),
                    new Metric("Kelebihan", $"{aligned.Excess:F0}%", aligned.Excess),
                },
                Legend(95, 95, 95, "Tepat"), Legend(50, 120, 230, "Kurang"), Legend(225, 55, 55, "Kelebihan"));
            _render = (align, opacity) => Overlay.Silhouette(round.Analysis, round.Target, user,
                align ? aligned.Alignment : Alignment.Identity, opacity);
        }
        else
        {
            var strokes = StrokePoints(round.Analysis.Width / round.CanvasWidth, round.Analysis.Height / round.CanvasHeight);
            var (raw, aligned) = await Task.Run(() =>
                (LineScorer.Score(round.Target, strokes, tolerance, false), LineScorer.Score(round.Target, strokes, tolerance, true)));
            _score = aligned.Score;
            ShowResult(new[]
                {
                    new Metric("Posisi apa adanya", raw.Score.ToString(), raw.Score),
                    new Metric("Ketepatan garismu", $"{aligned.Precision:F0}%", aligned.Precision),
                    new Metric("Garis acuan tertangkap", $"{aligned.Coverage:F0}%", aligned.Coverage),
                },
                Legend(20, 160, 70, "Garismu tepat"), Legend(220, 40, 40, "Garismu meleset"),
                Legend(40, 110, 220, "Acuan tertangkap"), Legend(240, 160, 30, "Acuan terlewat"));
            _render = (align, opacity) => Overlay.Lines(round.Analysis, round.Target, strokes,
                align ? aligned.Alignment : Alignment.Identity, tolerance, opacity);
        }

        if (_closed) return;
        _state = State.Review;
        Redraw();
        ShowPanel(ReviewPanel, "");
    }

    private void ShowResult(Metric[] metrics, params LegendItem[] legend)
    {
        ScoreText.Text = _score.ToString();
        // StrokeDashArray dihitung dalam satuan tebal garis.
        double circle = Math.PI * (ScoreRing.Width - ScoreRing.StrokeThickness) / ScoreRing.StrokeThickness;
        ScoreRing.StrokeDashArray = new DoubleCollection { circle * _score / 100.0, 1000 };
        MetricList.ItemsSource = metrics;
        LegendList.ItemsSource = legend;
    }

    private static LegendItem Legend(byte r, byte g, byte b, string text) =>
        new(new SolidColorBrush(Color.FromRgb(r, g, b)), text);

    private List<IReadOnlyList<Vec>> StrokePoints(double scaleX, double scaleY) =>
        Ink.Strokes.Select(stroke =>
        {
            var points = stroke.DrawingAttributes.FitToCurve ? stroke.GetBezierStylusPoints() : stroke.StylusPoints;
            return (IReadOnlyList<Vec>)points.Select(p => new Vec(p.X * scaleX, p.Y * scaleY)).ToList();
        }).ToList();

    private Mask RenderSilhouette(int width, int height)
    {
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            context.DrawRectangle(Brushes.White, null, new Rect(0, 0, width, height));
            context.PushTransform(new ScaleTransform(width / Ink.Width, height / Ink.Height));
            Ink.Strokes.Draw(context);
            context.Pop();
        }
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var pixels = new byte[width * height * 4];
        bitmap.CopyPixels(pixels, width * 4, 0);
        var mask = new Mask(width, height);
        for (int i = 0; i < mask.Data.Length; i++) mask.Data[i] = pixels[i * 4 + 2] < 128;
        return mask;
    }

    private void Redraw()
    {
        if (_render == null || _state != State.Review) return;
        var image = _render(AlignBox.IsChecked == true, OpacitySlider.Value);
        ResultImage.Source = ImageTools.ToBitmap(image);
    }

    private void OnViewChanged(object sender, RoutedEventArgs e) => Redraw();
    private void OnOpacityChanged(object sender, RoutedPropertyChangedEventArgs<double> e) => Redraw();

    private async void OnNext(object sender, RoutedEventArgs e) => await NextAsync();

    private async Task NextAsync()
    {
        if (_state != State.Review || _round == null) return;
        _state = State.Loading;
        string mode = IsSilhouette ? "Siluet" : "Garis";
        App.Store.AddHistory(new HistoryEntry(DateTime.Now, mode, _score, _durations[_index], _round.Item.Name));
        _scores.Add(_score);
        _summary.Add(new Metric($"{_index + 1}. {_round.Item.Name}", _score.ToString(), _score));
        await AdvanceAsync();
    }

    private async Task AdvanceAsync()
    {
        _index++;
        if (_index < _durations.Length)
        {
            await LoadRoundAsync();
            return;
        }
        _state = State.Summary;
        _timer.Stop();
        TimerText.Text = "";
        ProgressText.Text = "Sesi selesai";
        TimerBar.Value = 0;
        SummaryText.Text = _scores.Count == 0 ? "-" : _scores.Average().ToString("F0");
        SummaryList.ItemsSource = _summary.ToList();
        ShowPanel(SummaryPanel, "");
    }

    private void TogglePause()
    {
        if (_state == State.Drawing)
        {
            _state = State.Paused;
            _clock.Stop();
            PauseButton.Content = "Lanjut";
            ShowPanel(null, "Dijeda");
        }
        else if (_state == State.Paused)
        {
            _state = State.Drawing;
            _clock.Start();
            PauseButton.Content = "Jeda";
            ShowPanel(DrawPanel, "");
        }
    }

    private void OnPause(object sender, RoutedEventArgs e) => TogglePause();
    private async void OnFinish(object sender, RoutedEventArgs e) => await FinishAsync();

    private async void OnSkip(object sender, RoutedEventArgs e)
    {
        if (_state is not (State.Drawing or State.Paused)) return;
        _state = State.Loading;
        PauseButton.Content = "Jeda";
        await AdvanceAsync();
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    private void ApplyTool()
    {
        // Dipanggil juga saat XAML masih dimuat, ketika sebagian kontrol belum ada.
        if (Ink == null || SizeSlider == null || PenTool == null || LassoTool == null || EraserTool == null) return;
        double size = SizeSlider.Value;
        bool lasso = LassoTool.IsChecked == true;
        bool eraser = EraserTool.IsChecked == true;

        Ink.DefaultDrawingAttributes = new DrawingAttributes
        {
            // Pada siluet, penghapus adalah kuas putih.
            Color = eraser && IsSilhouette ? Colors.White : Colors.Black,
            Width = lasso ? 2 : size,
            Height = lasso ? 2 : size,
            FitToCurve = !lasso,
            IgnorePressure = lasso,
        };
        if (eraser && !IsSilhouette)
        {
            Ink.EraserShape = new EllipseStylusShape(size * 5, size * 5);
            Ink.EditingMode = InkCanvasEditingMode.None;
            Ink.EditingMode = InkCanvasEditingMode.EraseByPoint;
        }
        else
        {
            Ink.EditingMode = InkCanvasEditingMode.Ink;
        }
    }

    private void OnToolChanged(object sender, RoutedEventArgs e) => ApplyTool();
    private void OnSizeChanged(object sender, RoutedPropertyChangedEventArgs<double> e) => ApplyTool();

    private void OnStrokeCollected(object sender, InkCanvasStrokeCollectedEventArgs e)
    {
        if (LassoTool.IsChecked != true) return;
        Ink.Strokes.Remove(e.Stroke);
        Ink.Strokes.Add(new LassoStroke(e.Stroke.StylusPoints, e.Stroke.DrawingAttributes));
    }

    private void Snapshot()
    {
        if (_undo.Count == 0 || !_undo.Peek().SequenceEqual(Ink.Strokes))
            _undo.Push(new StrokeCollection(Ink.Strokes));
    }

    private void OnMouseDownOnInk(object sender, MouseButtonEventArgs e) => Snapshot();
    private void OnStylusDownOnInk(object sender, StylusDownEventArgs e) => Snapshot();

    private void Undo()
    {
        while (_undo.Count > 0)
        {
            var previous = _undo.Pop();
            if (previous.SequenceEqual(Ink.Strokes)) continue;
            Ink.Strokes = new StrokeCollection(previous);
            return;
        }
    }

    private void OnUndo(object sender, RoutedEventArgs e) => Undo();

    private void OnClear(object sender, RoutedEventArgs e)
    {
        Snapshot();
        Ink.Strokes.Clear();
    }

    private async void OnKeyDown(object sender, KeyEventArgs e)
    {
        bool handled = true;
        if (e.Key == Key.Enter && _state == State.Review) { e.Handled = true; await NextAsync(); return; }
        if (e.Key == Key.Enter && _state == State.Drawing) { e.Handled = true; await FinishAsync(); return; }

        if (e.Key == Key.Space && _state is State.Drawing or State.Paused) TogglePause();
        else if (_state != State.Drawing) handled = false;
        else if (e.Key == Key.Z && Keyboard.Modifiers == ModifierKeys.Control) Undo();
        else if (e.Key == Key.B) PenTool.IsChecked = true;
        else if (e.Key == Key.E) EraserTool.IsChecked = true;
        else if (e.Key == Key.L && IsSilhouette) LassoTool.IsChecked = true;
        else if (e.Key == Key.OemOpenBrackets) SizeSlider.Value -= IsSilhouette ? 8 : 1;
        else if (e.Key == Key.OemCloseBrackets) SizeSlider.Value += IsSilhouette ? 8 : 1;
        else handled = false;
        e.Handled = handled;
    }
}
