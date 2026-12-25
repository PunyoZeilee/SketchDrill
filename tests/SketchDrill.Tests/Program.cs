// Tes tanpa paket tambahan: dotnet run --project tests/SketchDrill.Tests
using SketchDrill.Core;

int failed = 0;
void Check(string name, bool ok, string detail = "")
{
    Console.WriteLine($"{(ok ? "LULUS" : "GAGAL")}  {name} {detail}");
    if (!ok) failed++;
}

// Warna: data uji CIEDE2000 (Sharma dkk.)
foreach (var (a, b, expected) in new[]
{
    (new Lab(50, 2.6772, -79.7751), new Lab(50, 0, -82.7485), 2.0425),
    (new Lab(50, 3.1571, -77.2803), new Lab(50, 0, -82.7485), 2.8615),
    (new Lab(50, 2.5, 0), new Lab(73, 25, -18), 27.1492),
    (new Lab(50, 2.5, 0), new Lab(50, 3.1736, 0.5854), 1.0000),
    (new Lab(2.0776, 0.0795, -1.1350), new Lab(0.9033, -0.0636, -0.5514), 0.9082),
})
{
    double got = ColorMath.DeltaE2000(a, b);
    Check("CIEDE2000", Math.Abs(got - expected) < 0.0001, $"{got:F4} / {expected:F4}");
}
var red = new Rgb(220, 30, 40);
Check("HSV bolak-balik", ColorMath.FromHsv(ColorMath.ToHsv(red)) == red);
Check("Warna sama = 100", ColorMath.Compare(red, red).Score == 100);
Check("Warna berlawanan = 0", ColorMath.Compare(red, new Rgb(20, 220, 200)).Score == 0);

// Jarak: dibandingkan dengan hitungan langsung
var dots = new Mask(31, 23);
dots[3, 4] = dots[25, 20] = dots[17, 2] = true;
var distance = DistanceTransform.Compute(dots);
bool exact = true;
for (int y = 0; y < 23; y++)
    for (int x = 0; x < 31; x++)
        exact &= Math.Abs(distance[y * 31 + x] - dots.Points().Min(p => Math.Sqrt((p.X - x) * (p.X - x) + (p.Y - y) * (p.Y - y)))) < 0.001;
Check("Transformasi jarak", exact);

// Garis: referensi line art = lingkaran dan garis
List<Vec> Circle(double cx, double cy, double r) =>
    Enumerable.Range(0, 181).Select(i => new Vec(cx + r * Math.Cos(i * Math.PI / 90), cy + r * Math.Sin(i * Math.PI / 90))).ToList();
var shape = new List<IReadOnlyList<Vec>> { Circle(200, 150, 90), new List<Vec> { new(200, 240), new(230, 380) }, new List<Vec> { new(140, 300), new(260, 280) } };
var art = new PixelImage(400, 420);
Array.Fill(art.Bgra, (byte)255);
var thick = Rasterizer.Lines(shape, 400, 420).Dilate(2);
for (int i = 0; i < thick.Data.Length; i++)
    if (thick.Data[i]) { art.Bgra[i * 4] = art.Bgra[i * 4 + 1] = art.Bgra[i * 4 + 2] = 0; }
var edges = EdgeDetector.Extract(art);
double tolerance = LineScorer.Tolerance(400, 420, 1);

var same = LineScorer.Score(edges, shape, tolerance, false);
Check("Jiplakan tepat", same.Score >= 95, $"nilai {same.Score}");

List<IReadOnlyList<Vec>> Move(double scale, double dx, double dy) =>
    shape.Select(s => (IReadOnlyList<Vec>)s.Select(p => new Vec(p.X * scale + dx, p.Y * scale + dy)).ToList()).ToList();
var shiftedRaw = LineScorer.Score(edges, Move(1, 35, 20), tolerance, false);
var shiftedFixed = LineScorer.Score(edges, Move(1, 35, 20), tolerance, true);
Check("Gambar bergeser: disejajarkan", shiftedRaw.Score < 60 && shiftedFixed.Score >= 92, $"apa adanya {shiftedRaw.Score}, sejajar {shiftedFixed.Score}");
var small = LineScorer.Score(edges, Move(0.75, 30, 10), tolerance, true);
Check("Gambar lebih kecil: disejajarkan", small.Score >= 90, $"nilai {small.Score}");

var random = new Random(1);
var scribble = new List<IReadOnlyList<Vec>> { Enumerable.Range(0, 150).Select(_ => new Vec(random.Next(400), random.Next(420))).ToList() };
var bad = LineScorer.Score(edges, scribble, tolerance, true);
Check("Coretan asal bernilai rendah", bad.Score < 40, $"nilai {bad.Score}");
var half = LineScorer.Score(edges, new List<IReadOnlyList<Vec>> { shape[0] }, tolerance, false);
Check("Gambar setengah: tepat tapi kurang lengkap", half.Precision > 95 && half.Coverage < 80, $"tepat {half.Precision:F0}, lengkap {half.Coverage:F0}");
Check("Kanvas kosong = 0", LineScorer.Score(edges, new List<IReadOnlyList<Vec>>(), tolerance, true).Score == 0);

// Foto sintetis: cakram gelap di latar terang
var photo = new PixelImage(300, 300);
for (int y = 0; y < 300; y++)
    for (int x = 0; x < 300; x++)
    {
        bool inside = (x - 150) * (x - 150) + (y - 150) * (y - 150) < 80 * 80;
        byte v = (byte)(inside ? 60 : 210);
        photo.Set(x, y, v, v, v);
    }
var outline = EdgeDetector.Extract(photo, ReferenceKind.Photo);
Check("Deteksi tepi foto", LineScorer.Score(outline, new List<IReadOnlyList<Vec>> { Circle(150, 150, 80) }, 5, false).Score >= 95);

// Siluet
var target = SimpleSegmenter.Segment(photo);
Check("Pemisah latar sederhana", Math.Abs(target.Count() - Math.PI * 80 * 80) < 600, $"{target.Count()} piksel");
Check("Siluet sama = 100", SilhouetteScorer.Score(target, target, false).Score == 100);
var moved = SilhouetteScorer.Transform(target, new Alignment(0.8, 30, -20, 150, 150));
var moveRaw = SilhouetteScorer.Score(target, moved, false);
var moveFixed = SilhouetteScorer.Score(target, moved, true);
Check("Siluet bergeser: disejajarkan", moveRaw.Score < 65 && moveFixed.Score >= 95, $"apa adanya {moveRaw.Score}, sejajar {moveFixed.Score}");
Check("Siluet kosong = 0", SilhouetteScorer.Score(target, new Mask(300, 300), true).Score == 0);

// Sesi, penyimpanan, Pixabay
Check("Kelas 15 menit", SessionPlan.Classes[0].Durations.Sum() == 900);
Check("Kelas 30 menit", SessionPlan.Classes[1].Durations.Sum() == 1800);
var temp = Path.Combine(Path.GetTempPath(), "sketchdrill-" + Guid.NewGuid());
var store = new Store(temp);
store.AddHistory(new HistoryEntry(DateTime.Now, "Garis", 80, 60, "a.jpg"));
store.SaveSettings(new Settings { Folder = "x" });
Check("Simpan dan baca", store.LoadHistory().Single().Score == 80 && store.LoadSettings().Folder == "x");
Directory.Delete(temp, true);
var hits = PixabayClient.Parse("""{"hits":[{"id":1,"largeImageURL":"https://a/b.jpg","pageURL":"https://a","user":"u"}]}""");
Check("Baca jawaban Pixabay", hits.Single().Author == "u");

Console.WriteLine(failed == 0 ? "Semua tes lulus." : $"{failed} tes gagal.");
return failed == 0 ? 0 : 1;
