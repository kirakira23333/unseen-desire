using System.Reflection.PortableExecutable;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace P5RAccessInstaller;

public static class SteamLocator
{
    const string Uninstall = @"Microsoft\Windows\CurrentVersion\Uninstall\Steam App 1687950";
    static readonly Regex PathLine = new(@"""(?:path|\d+)""\s+""([^""]+)""", RegexOptions.IgnoreCase);
    static readonly Regex InstallDir = new(@"""installdir""\s+""([^""]+)""", RegexOptions.IgnoreCase);

    public static string Validate(string? path)
    {
        string value = path?.Trim().Trim('"') ?? "";
        if (value.Length == 0) throw new IOException("请选择包含 P5R.exe 的游戏主目录。");
        string exe = Path.GetFullPath(value);
        if (!Path.GetFileName(exe).Equals(Product.GameExe, StringComparison.OrdinalIgnoreCase))
            exe = Path.Combine(exe, Product.GameExe);
        if (!File.Exists(exe)) throw new IOException("所选目录中没有 P5R.exe，请选择游戏主目录。");
        try
        {
            using var file = File.OpenRead(exe);
            using var pe = new PEReader(file);
            if (pe.PEHeaders.PEHeader == null || pe.PEHeaders.CoffHeader.Machine != Machine.Amd64 || pe.PEHeaders.IsDll)
                throw new BadImageFormatException();
        }
        catch (BadImageFormatException) { throw new IOException("请选择 Windows 64 位版的 P5R.exe。"); }
        return TrueCase(exe);
    }

    static string ReadSteamFile(string path)
    {
        try { return File.ReadAllText(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return ""; }
    }

    internal static IEnumerable<string> SteamFolders(string steam)
    {
        var libraries = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { steam };
        string vdf = ReadSteamFile(Path.Combine(steam, "steamapps", "libraryfolders.vdf"));
        foreach (Match m in PathLine.Matches(vdf))
        {
            string path = m.Groups[1].Value.Replace("\\\\", "\\");
            if (Path.IsPathFullyQualified(path)) libraries.Add(path);
        }
        foreach (string library in libraries)
        {
            string apps = Path.Combine(library, "steamapps");
            string manifest = ReadSteamFile(Path.Combine(apps, "appmanifest_1687950.acf"));
            var folder = InstallDir.Match(manifest);
            if (folder.Success) yield return Path.Combine(apps, "common", folder.Groups[1].Value);
            yield return Path.Combine(apps, "common", Product.SteamFolder);
        }
    }

    public static string[] Detect(string? appsDir)
    {
        var games = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(string? path)
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            try { games.Add(Validate(path)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { }
        }

        if (appsDir != null) Add(AppConfigWriter.GamePath(appsDir));
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            Add(dir.FullName);
        foreach (string prefix in new[] { @"HKEY_LOCAL_MACHINE\SOFTWARE\", @"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\" })
            Add(Registry.GetValue(prefix + Uninstall, "InstallLocation", null) as string);

        string?[] roots = [
            Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string,
            Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath", null) as string,
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam")
        ];
        foreach (var root in roots.Where(Directory.Exists).Select(p => Path.GetFullPath(p!)).Distinct(StringComparer.OrdinalIgnoreCase))
            foreach (string candidate in SteamFolders(root)) Add(candidate);
        return games.Order(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    /// <summary>The path as the drive spells it (the registry and the vdf can differ in case from the folder).</summary>
    public static string TrueCase(string path)
    {
        try
        {
            var di = new DirectoryInfo(path);
            var parent = di.Parent;
            if (parent == null) return di.Name.ToUpperInvariant();
            return Path.Combine(TrueCase(parent.FullName), parent.GetFileSystemInfos(di.Name)[0].Name);
        }
        catch (Exception) { return path; }
    }
}
