using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using p5r.accessibility;

namespace P5RAccessInstaller;

/// <summary>One file in the release archive, identified by its path under Mods.</summary>
public sealed record ManifestFile(
    [property: JsonPropertyName("path")] string Path,
    [property: JsonPropertyName("size")] long Size,
    [property: JsonPropertyName("sha256")] string Sha256);

/// <summary>A release: version, notes, the files, each mod folder's version (a player's NEWER copy of a dependency is kept), and
/// the Reloaded II build it was tested with (with its SHA-256).</summary>
public sealed record Manifest(
    [property: JsonPropertyName("version")] string Version,
    [property: JsonPropertyName("notes")] string Notes,
    [property: JsonPropertyName("reloadedUrl")] string ReloadedUrl,
    [property: JsonPropertyName("reloadedVersion")] string ReloadedVersion,
    [property: JsonPropertyName("reloadedSha256")] string? ReloadedSha256,
    [property: JsonPropertyName("mods")] IReadOnlyDictionary<string, string>? Mods,
    [property: JsonPropertyName("files")] IReadOnlyList<ManifestFile> Files,
    [property: JsonPropertyName("packageSize")] long PackageSize = 0)
{
    static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public long TotalBytes => Files.Sum(f => f.Size);

    /// <summary>The release's list, checked: every field there, every hash 64 hex characters (lower-cased); throws when not.</summary>
    public static Manifest Parse(string json)
    {
        var m = JsonSerializer.Deserialize<Manifest>(json, Options) ?? throw new InvalidDataException("The release's file list is empty.");
        if (string.IsNullOrWhiteSpace(m.Version) || string.IsNullOrWhiteSpace(m.ReloadedUrl) || m.Files is null || m.Files.Count == 0)
            throw new InvalidDataException("The release's file list is incomplete.");
        var files = new List<ManifestFile>(m.Files.Count);
        foreach (var f in m.Files)
        {
            if (f is null || string.IsNullOrWhiteSpace(f.Path) || f.Sha256 is not { Length: 64 } h || !h.All(Uri.IsHexDigit) || f.Size < 0)
                throw new InvalidDataException("The release's file list has a broken entry.");
            files.Add(f with { Sha256 = h.ToLowerInvariant() });
        }
        return m with { Notes = m.Notes ?? "", Files = files, ReloadedSha256 = m.ReloadedSha256?.ToLowerInvariant() };
    }

    public string ToJson() => JsonSerializer.Serialize(this, Options);

    /// <summary>"1.2.3", "v1.2.3" or "1.2.3-beta" as a version (the part before a "-"); 0.0 when it is not one.</summary>
    public static System.Version ParseVersion(string? v)
    {
        string s = (v ?? "").Trim().TrimStart('v', 'V');
        int dash = s.IndexOf('-');
        if (dash >= 0) s = s[..dash];
        return System.Version.TryParse(s, out var r) ? r : new System.Version(0, 0);
    }

    public static string Sha256Of(string path)
    {
        using var s = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(s)).ToLowerInvariant();
    }
}

/// <summary>Read the current manifest, then download the archive pinned to that release.</summary>
public sealed class ReleaseSource(string root, HttpClient http)
{
    readonly string _root = root.TrimEnd('/', '\\') + "/";
    bool IsLocal => !_root.StartsWith("http", StringComparison.OrdinalIgnoreCase);
    public string Describe => IsLocal ? "a local folder" : new Uri(_root).Host;

    public Task<Manifest> ManifestAsync(CancellationToken ct) => ListAsync(ReleaseFeed.Stable, ct);

    public async Task<Manifest?> TestingAsync(CancellationToken ct)
    {
        try { return await ListAsync(ReleaseFeed.Testing, ct); }
        catch (Exception) when (!ct.IsCancellationRequested) { return null; }
    }

    async Task<Manifest> ListAsync(string file, CancellationToken ct)
    {
        if (IsLocal) return Manifest.Parse(await File.ReadAllTextAsync(Path.Combine(_root, file), ct));
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(30));
        var release = Manifest.Parse(await http.GetStringAsync(_root + file, cts.Token));
        if (release.PackageSize <= 0) throw new InvalidDataException("The release is missing the download size.");
        return release;
    }

    public async Task<ZipArchive> OpenPackageAsync(Manifest release, IUserInteraction ui, CancellationToken ct)
    {
        if (IsLocal) return ZipFile.OpenRead(Path.Combine(_root, Product.Package));
        string source = _root == ReleaseFeed.Latest
            ? $"{ReleaseFeed.Releases}/download/v{release.Version}/" : _root;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMinutes(10));
        using var stream = await http.GetStreamAsync(source + Product.Package, timeout.Token);
        var zip = new MemoryStream((int)release.PackageSize);
        byte[] buffer = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(buffer, timeout.Token)) > 0)
        {
            zip.Write(buffer, 0, read);
            ui.Progress("Downloading the mod", (int)(zip.Length * 100 / release.PackageSize));
        }
        zip.Position = 0;
        return new ZipArchive(zip, ZipArchiveMode.Read);
    }
}
