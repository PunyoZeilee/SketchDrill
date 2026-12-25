using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using SketchDrill.Core;

namespace SketchDrill.Desktop;

public partial class MainWindow : Window
{
    private readonly List<ImageItem> _dropped = new();
    private readonly Segmenter _segmenter = new();

    public MainWindow()
    {
        InitializeComponent();
        var settings = App.Store.LoadSettings();
        KeyBox.Password = settings.PixabayKey;
        SetFolder(settings.Folder);
        StatusText.Text = _segmenter.Problem;
        ShowHistory();
        Closed += (_, _) => _segmenter.Dispose();
    }

    private void SetFolder(string folder)
    {
        CategoryBox.Items.Clear();
        CategoryBox.Items.Add("Semua");
        CategoryBox.SelectedIndex = 0;
        if (!Directory.Exists(folder)) return;
        FolderBox.Text = folder;
        foreach (var sub in Directory.GetDirectories(folder)) CategoryBox.Items.Add(Path.GetFileName(sub));
    }

    private void OnPickFolder(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Pilih folder gambar referensi" };
        if (dialog.ShowDialog(this) != true) return;
        SetFolder(dialog.FolderName);
        SourceFolder.IsChecked = true;
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] paths)
        {
            StatusText.Text = "Tidak bisa dibaca. Di browser, klik kanan gambar, pilih Salin gambar, lalu Ctrl+V di sini.";
            return;
        }
        if (paths.Length == 1 && Directory.Exists(paths[0]))
        {
            SetFolder(paths[0]);
            SourceFolder.IsChecked = true;
            return;
        }
        foreach (var path in paths.Where(ImageFolder.IsImage))
            _dropped.Add(new ImageItem(Path.GetFileName(path), () => Task.FromResult(ImageTools.Load(path))));
        UpdateDropped();
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.V || Keyboard.Modifiers != ModifierKeys.Control || !Clipboard.ContainsImage()) return;
        var clip = Clipboard.GetImage();
        if (clip == null) return;
        // Sebagian browser mengirim kanal transparansi kosong, jadi kanal itu dibuang.
        var opaque = new FormatConvertedBitmap(clip, PixelFormats.Bgr32, null, 0);
        opaque.Freeze();
        _dropped.Add(new ImageItem($"tempelan {_dropped.Count + 1}", () => Task.FromResult<BitmapSource>(opaque)));
        UpdateDropped();
        e.Handled = true;
    }

    private void UpdateDropped()
    {
        DroppedInfo.Text = _dropped.Count == 0 ? "Belum ada gambar." : $"{_dropped.Count} gambar siap.";
        if (_dropped.Count > 0) SourceDropped.IsChecked = true;
        StatusText.Text = "";
    }

    private void OnClearDropped(object sender, RoutedEventArgs e)
    {
        _dropped.Clear();
        UpdateDropped();
    }

    private async void OnStart(object sender, RoutedEventArgs e)
    {
        StartButton.IsEnabled = false;
        StatusText.Text = "";
        try
        {
            var mode = ModeSilhouette.IsChecked == true ? PracticeMode.Silhouette
                     : ModeColor.IsChecked == true ? PracticeMode.Color : PracticeMode.Line;
            var config = new SessionConfig(mode, FlipBox.IsChecked == true, GrayBox.IsChecked == true,
                StrictBox.SelectedIndex, (DetailLevel)DetailBox.SelectedIndex, (ReferenceKind)KindBox.SelectedIndex,
                SubjectBox.IsChecked == true);

            int count = int.TryParse(CountBox.Text, out var n) ? Math.Clamp(n, 1, 100) : 5;
            var tag = (string)((ListBoxItem)(PlanBox.SelectedItem ?? PlanBox.Items[2])).Tag;
            bool isClass = tag.StartsWith("class");
            var durations = isClass ? SessionPlan.Classes[int.Parse(tag[5..])].Durations
                                    : SessionPlan.Fixed(count, int.Parse(tag));

            var items = await CollectAsync(mode == PracticeMode.Color || !isClass ? count : durations.Length);
            if (items.Count == 0)
            {
                StatusText.Text = "Tidak ada gambar. Pilih folder yang berisi gambar atau sumber lain.";
                return;
            }
            if (!isClass && items.Count < durations.Length) durations = durations.Take(items.Count).ToArray();

            var settings = App.Store.LoadSettings();
            settings.Folder = FolderBox.Text;
            settings.PixabayKey = KeyBox.Password;
            App.Store.SaveSettings(settings);

            Window window = mode == PracticeMode.Color
                ? new ColorWindow(config, items.Take(count).ToList())
                : new SessionWindow(config, items, durations, _segmenter);
            window.Owner = this;
            window.ShowDialog();
            ShowHistory();
        }
        catch (Exception error)
        {
            StatusText.Text = error.Message;
        }
        finally
        {
            StartButton.IsEnabled = true;
        }
    }

    private async Task<List<ImageItem>> CollectAsync(int wanted)
    {
        if (SourceDropped.IsChecked == true) return ImageFolder.Shuffle(_dropped);

        if (SourcePixabay.IsChecked == true)
        {
            if (string.IsNullOrWhiteSpace(KeyBox.Password))
                throw new InvalidOperationException("Isi dulu kunci API Pixabay (gratis, lihat README).");
            StatusText.Text = "Mencari di Pixabay...";
            var client = new PixabayClient(KeyBox.Password, Path.Combine(App.DataFolder, "cache"));
            var found = await client.SearchAsync(QueryBox.Text, wanted);
            StatusText.Text = "";
            return found.Select(image => new ImageItem($"pixabay {image.Id}",
                async () => ImageTools.Load(await client.DownloadAsync(image)),
                $"Sumber: Pixabay, oleh {image.Author}. {image.PageUrl}")).ToList();
        }

        var folder = FolderBox.Text;
        if (CategoryBox.SelectedIndex > 0) folder = Path.Combine(folder, (string)CategoryBox.SelectedItem);
        if (!Directory.Exists(folder)) return new();
        return ImageFolder.Shuffle(ImageFolder.Find(folder))
            .Select(path => new ImageItem(Path.GetFileName(path), () => Task.FromResult(ImageTools.Load(path))))
            .ToList();
    }

    private void ShowHistory()
    {
        var history = App.Store.LoadHistory();
        ShowStat(history, "Garis", LineAverage, LineMeter, LineNote);
        ShowStat(history, "Siluet", SilhouetteAverage, SilhouetteMeter, SilhouetteNote);
        ShowStat(history, "Warna", ColorAverage, ColorMeter, ColorNote);
    }

    private static void ShowStat(List<HistoryEntry> history, string mode, TextBlock average, ProgressBar meter, TextBlock note)
    {
        var all = history.Where(h => h.Mode == mode).ToList();
        var last = all.TakeLast(10).ToList();
        double value = last.Count == 0 ? 0 : last.Average(h => h.Score);
        average.Text = last.Count == 0 ? "-" : value.ToString("F0");
        meter.Value = value;
        note.Text = all.Count == 0 ? "Belum ada latihan" : $"Terbaik {all.Max(h => h.Score)}, {all.Count} latihan";
    }
}
