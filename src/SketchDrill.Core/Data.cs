using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace SketchDrill.Core;

public static class SessionPlan
{
    public static readonly (string Name, int[] Durations)[] Classes =
    {
        ("Kelas 15 menit", Build((6, 30), (4, 60), (1, 180), (1, 300))),
        ("Kelas 30 menit", Build((10, 30), (5, 60), (2, 300), (1, 600))),
    };

    public static int[] Fixed(int count, int seconds) => Build((Math.Max(1, count), seconds));

    private static int[] Build(params (int Count, int Seconds)[] parts) =>
        parts.SelectMany(p => Enumerable.Repeat(p.Seconds, p.Count)).ToArray();
}

public static class ImageFolder
{
    private static readonly string[] Extensions = { ".jpg", ".jpeg", ".png", ".bmp", ".webp", ".gif" };

    public static bool IsImage(string path) => Extensions.Contains(Path.GetExtension(path).ToLowerInvariant());

    public static List<string> Find(string folder) =>
        Directory.EnumerateFiles(folder, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true })
                 .Where(IsImage).ToList();

    public static List<T> Shuffle<T>(IEnumerable<T> items) => items.OrderBy(_ => Random.Shared.Next()).ToList();
}

public sealed class Settings
{
    public string Folder { get; set; } = "";
    public string PixabayKey { get; set; } = "";
}

public sealed record HistoryEntry(DateTime Time, string Mode, int Score, int Seconds, string Image);

/// <summary>Pengaturan dan riwayat disimpan di %AppData%, di luar folder proyek.</summary>
public sealed class Store
{
    private readonly string _folder;
    public Store(string folder) { _folder = folder; Directory.CreateDirectory(folder); }

    public Settings LoadSettings() => Read<Settings>("settings.json") ?? new Settings();
    public void SaveSettings(Settings s) => Write("settings.json", s);
    public List<HistoryEntry> LoadHistory() => Read<List<HistoryEntry>>("history.json") ?? new();

    public void AddHistory(HistoryEntry entry)
    {
        var all = LoadHistory();
        all.Add(entry);
        if (all.Count > 2000) all.RemoveRange(0, all.Count - 2000);
        Write("history.json", all);
    }

    private T? Read<T>(string name) where T : class
    {
        try
        {
            var path = Path.Combine(_folder, name);
            return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path)) : null;
        }
        catch (Exception e) when (e is JsonException or IOException) { return null; }
    }

    private void Write<T>(string name, T value) =>
        File.WriteAllText(Path.Combine(_folder, name), JsonSerializer.Serialize(value));
}

public sealed record OnlineImage(long Id, string ImageUrl, string PageUrl, string Author);

/// <summary>Pixabay: jawaban disimpan 24 jam, sesuai aturan API mereka.</summary>
public sealed class PixabayClient
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };
    private readonly string _key, _cache;

    public PixabayClient(string key, string cacheFolder)
    {
        _key = key.Trim();
        _cache = cacheFolder;
        Directory.CreateDirectory(_cache);
    }

    public async Task<List<OnlineImage>> SearchAsync(string query, int count)
    {
        var q = query.Length > 100 ? query[..100] : query;
        var parameters = $"q={Uri.EscapeDataString(q)}&image_type=photo&safesearch=true&per_page={Math.Clamp(count * 3, 30, 200)}";
        var file = Path.Combine(_cache, Hash(parameters) + ".json");
        string json;
        if (File.Exists(file) && DateTime.UtcNow - File.GetLastWriteTimeUtc(file) < TimeSpan.FromHours(24))
            json = await File.ReadAllTextAsync(file);
        else
        {
            using var response = await Http.GetAsync($"https://pixabay.com/api/?key={Uri.EscapeDataString(_key)}&{parameters}");
            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException($"Pixabay menolak permintaan ({(int)response.StatusCode}). Periksa kunci API.");
            json = await response.Content.ReadAsStringAsync();
            await File.WriteAllTextAsync(file, json);
        }
        return ImageFolder.Shuffle(Parse(json)).Take(count).ToList();
    }

    public static List<OnlineImage> Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.GetProperty("hits").EnumerateArray().Select(h => new OnlineImage(
            h.GetProperty("id").GetInt64(),
            h.GetProperty("largeImageURL").GetString()!,
            h.GetProperty("pageURL").GetString()!,
            h.GetProperty("user").GetString()!)).ToList();
    }

    public async Task<string> DownloadAsync(OnlineImage image)
    {
        var file = Path.Combine(_cache, image.Id + ".jpg");
        if (!File.Exists(file))
            await File.WriteAllBytesAsync(file, await Http.GetByteArrayAsync(image.ImageUrl));
        return file;
    }

    private static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..32];
}
