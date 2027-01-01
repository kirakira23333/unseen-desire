using System.Diagnostics;

namespace P5RAccessInstaller;

/// <summary>What the window shows before anything is done.</summary>
/// <param name="Latest">The Stable version.</param>
/// <param name="Testing">The Testing version, only when it is newer than Stable.</param>
public sealed record InstallState(string? GameExe, ReloadedInfo? Reloaded, string? InstalledVersion, Manifest? Latest, string? Problem, Manifest? Testing = null,
                                  InstallOptions? Options = null);

/// <summary>The window's three options (Haru, 2026-12-06; plans\2026-12-06-installer-options.md): the mod when the game is started from Steam,
/// Reloaded's console hidden, the shortcuts.</summary>
public sealed record InstallOptions(bool SteamStart, bool HideConsole, bool Shortcuts)
{
    /// <summary>The first time the options are shown: Steam start and the hidden console on, no shortcuts (Haru: "let's make the shortcut off by
    /// default, since making the game start from steam then the steam shortcut will work").</summary>
    public static readonly InstallOptions Defaults = new(true, true, false);
}

/// <summary>How the player chose to install (Haru, 2026-10-29: "download use reloaded or without … reloaded recommended if you want to
/// use more mods with the game").</summary>
public enum InstallMode
{
    /// <summary>Reloaded II in a folder of the player's choosing, with a Start menu shortcut to open it for more mods.</summary>
    WithReloaded,
    /// <summary>Reloaded II kept inside the mod's own folder in the game's folder, never shown: only the game shortcut.</summary>
    WithoutReloaded,
}

/// <summary>What the player asked for (Haru, 2026-10-29: "a choice for updates and a choice for installing / reinstalling").</summary>
public enum InstallKind
{
    /// <summary>Not installed yet: everything.</summary>
    Install,
    /// <summary>Install changed files and extract missing game data.</summary>
    Update,
    /// <summary>Every file downloaded again and the game data extracted again (a broken install).</summary>
    Reinstall,
}

/// <summary>The install / update, step by step, every step a line in the window's log.</summary>
public sealed class InstallEngine
{
    readonly IUserInteraction _ui;
    readonly Options _opt;
    readonly HttpClient _http = new() { Timeout = TimeSpan.FromMinutes(10) };
    readonly ReleaseSource _source;

    public InstallEngine(IUserInteraction ui, Options opt)
    {
        _ui = ui; _opt = opt;
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("P5RAccessInstaller/1.1");
        _source = new ReleaseSource(opt.Source, _http);
        if (opt.TestDir != null) { _testDir = opt.TestDir; ReloadedSetup.ConfigOverride = Path.Combine(opt.TestDir, "ReloadedII.json"); }
    }

    static string? _testDir;

    /// <summary>Why this folder cannot take Reloaded II, or null. Not a drive's root, the game's own folder, a system or user folder
    /// itself, a network path or a partial path (review, 2026-10-29: Reloaded's zip is unpacked with overwrite into it).</summary>
    public static string? FolderProblem(string folder, string? gameDir)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Path.IsPathFullyQualified(folder)) return "请输入完整的文件夹路径，例如 D:\\Reloaded-II。";
        if (folder.StartsWith(@"\\", StringComparison.Ordinal)) return "请选择本机硬盘上的文件夹，不能使用网络文件夹。";
        string full = Path.GetFullPath(folder).TrimEnd('\\');
        if (full.Length <= 2 || string.Equals(full + "\\", Path.GetPathRoot(full), StringComparison.OrdinalIgnoreCase)) return "请选择一个文件夹，不能直接安装到盘符根目录。";
        if (gameDir != null && string.Equals(full, Path.GetFullPath(gameDir).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
            return "请为 Reloaded II 选择单独的文件夹，不能直接安装到游戏根目录。";
        foreach (var sf in new[] { Environment.SpecialFolder.Windows, Environment.SpecialFolder.System, Environment.SpecialFolder.ProgramFiles,
                                   Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.UserProfile, Environment.SpecialFolder.Desktop,
                                   Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.ApplicationData,
                                   Environment.SpecialFolder.LocalApplicationData })
        {
            string p = Environment.GetFolderPath(sf);
            if (p.Length > 0 && string.Equals(full, p.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                return $"请在此目录下新建一个文件夹，例如 {Path.Combine(p, "Reloaded-II")}。";
        }
        return null;
    }

    public static string DefaultFolder(InstallMode mode, string? gameExe)
    {
        if (_testDir != null) return Path.Combine(_testDir, mode == InstallMode.WithoutReloaded ? Product.Name : "Reloaded-II");
        string game = gameExe != null ? Path.GetDirectoryName(gameExe)! : Path.Combine(@"C:\", Product.SteamFolder);
        return mode == InstallMode.WithoutReloaded
            ? Path.Combine(game, Product.Name)                                   // inside the game's folder, out of the way
            : Path.Combine(Path.GetPathRoot(game) ?? @"C:\", "Reloaded-II");     // the game's drive, easy to find and open
    }

    public async Task<InstallState> RefreshAsync(CancellationToken ct)
    {
        string? game = _opt.GameExe ?? SteamLocator.FindGameExe();
        var reloaded = ReloadedSetup.FindExisting();
        string? installed = reloaded != null ? PackageSync.Installed(reloaded.ModsDir)?.Version : null;
        Manifest? latest = null, testing = null;
        string? problem = null;
        try
        {
            latest = await _source.ManifestAsync(ct);
            testing = await _source.TestingAsync(ct);
            if (testing != null && Manifest.ParseVersion(testing.Version) <= Manifest.ParseVersion(latest.Version)) testing = null;
        }
        catch (Exception ex) { problem = $"无法从 {_source.Describe} 获取 Mod 版本信息。请检查网络连接后重新打开安装器。\n{ex.Message}"; }
        return new InstallState(game, reloaded, installed, latest, problem, testing, CurrentOptions(game, reloaded));
    }

    /// <summary>Written into the mod's folder after a run: the options have been shown once, so from then on the boxes start as the PC is.</summary>
    const string OptionsMarker = "installer_options.json";

    static string DesktopShortcut => Path.Combine(ShortcutWriter.DesktopDir, Product.ShortcutName + ".lnk");
    static string StartMenuShortcut => Path.Combine(ShortcutWriter.StartMenuDir, Product.ShortcutName + ".lnk");

    /// <summary>The boxes as the PC is: the bootstrapper in the game's folder, Reloaded's console off, a shortcut there — so a shortcut the
    /// player deleted stays deleted (Haru, 2026-12-06: "whenever we update ... a new shortcut will be made, we want to remove that"). The
    /// defaults only the first time the options are shown (no marker in the mod's folder).</summary>
    InstallOptions CurrentOptions(string? game, ReloadedInfo? reloaded)
    {
        if (reloaded == null || !File.Exists(Path.Combine(reloaded.ModsDir, Product.ModId, OptionsMarker))) return InstallOptions.Defaults;
        bool steam = game != null && File.Exists(game) && SteamStart.IsOn(Path.GetDirectoryName(game)!);
        bool hidden = ReloadedSetup.ShowConsole == false;
        bool shortcuts = !_opt.Test && (File.Exists(DesktopShortcut) || File.Exists(StartMenuShortcut));
        return new InstallOptions(steam, hidden, shortcuts);
    }

    bool HasShortcuts => !_opt.Test && (File.Exists(DesktopShortcut) || File.Exists(StartMenuShortcut));

    /// <summary>A folder inside the test install's folder: the only game folder a test install may write.</summary>
    static bool InTestDir(string dir) => _testDir != null
        && Path.GetFullPath(dir).TrimEnd('\\').StartsWith(Path.GetFullPath(_testDir).TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);

    /// <summary>How the player starts the mod after the last run, for the done message.</summary>
    public string HowToPlay { get; private set; } = $"双击桌面上的“{Product.ShortcutName}”即可开始游戏。";

    /// <param name="version">The version to bring the mod to, older than the installed one too; Stable when null.</param>
    public async Task<bool> InstallAsync(InstallState state, InstallMode mode, string folder, CancellationToken ct, InstallKind kind = InstallKind.Install, Manifest? version = null,
                                         InstallOptions? options = null)
    {
        try { return await Run(state, mode, folder, kind, version, options ?? state.Options ?? InstallOptions.Defaults, ct); }
        catch (OperationCanceledException) { _ui.Log("已取消安装。"); return false; }
        catch (Exception ex) { _ui.Error("安装已中止", ex.Message); return false; }
    }

    async Task<bool> Run(InstallState state, InstallMode mode, string folder, InstallKind kind, Manifest? chosen, InstallOptions options, CancellationToken ct)
    {
        // 1. the game
        string? game = state.GameExe;
        if (game == null || !File.Exists(game))
        {
            _ui.Log("在 Steam 库中找不到《女神异闻录 5 皇家版》，请手动选择 P5R.exe。");
            game = _ui.BrowseForFile($"选择游戏程序 {Product.GameExe}", $"{Product.GameExe}|{Product.GameExe}");
            if (game == null) { _ui.Log("未选择游戏，已取消安装。"); return false; }
        }
        string gameDir = Path.GetDirectoryName(game)!;
        _ui.Log($"游戏路径 {game}");
        if (Process.GetProcessesByName(Path.GetFileNameWithoutExtension(Product.GameExe)).Length > 0)
        {
            _ui.Error("游戏正在运行", "请先保存并退出《女神异闻录 5 皇家版》，再重试。");
            return false;
        }
        var release = chosen ?? state.Latest ?? await _source.ManifestAsync(ct);
        bool back = kind != InstallKind.Reinstall && state.InstalledVersion != null && Manifest.ParseVersion(state.InstalledVersion) > Manifest.ParseVersion(release.Version);

        // 2. where Reloaded is or goes
        var reloaded = state.Reloaded ?? ReloadedSetup.FindExisting();
        bool newReloaded = reloaded == null;
        if (newReloaded && FolderProblem(folder, gameDir) is { } problem) { _ui.Error("请选择其他文件夹", problem); return false; }
        if (newReloaded && Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any() && !File.Exists(Path.Combine(folder, "Reloaded-II.exe"))
            && !_ui.AskYesNo("文件夹中已有其他文件", $"{folder} 中已有其他文件。安装 Reloaded II 会覆盖同名文件。\n\n确定要使用这个文件夹吗？"))
        { _ui.Log("已取消安装。请选择空文件夹或新建文件夹。"); return false; }
        string modsDir = reloaded?.ModsDir ?? Path.Combine(folder, "Mods");
        if (newReloaded && ReloadedSetup.ConfigExists
            && !_ui.AskYesNo("Reloaded II 设置", $"找到了配置文件 {ReloadedSetup.ConfigPath}，但其中指定的 Reloaded II 已不存在。\n\n要改用 {folder} 中的新版 Reloaded II 吗？"))
        { _ui.Log("已取消安装，保留原有的 Reloaded II 设置。"); return false; }

        // 3. what will happen, before anything is written (Haru: say the size and where the files go)
        var (todo, keptNewer) = new PackageSync(_ui, _source).Plan(release, modsDir, force: kind == InstallKind.Reinstall);
        long download = (todo.Count == 0 ? 0 : release.PackageSize) + (newReloaded ? 25_000_000 : 0);
        string modDir = Path.Combine(modsDir, Product.ModId), dataDir = Path.Combine(modDir, GameDataExtractor.Folder);
        bool extract = GameDataExtractor.CanExtract(modDir) && (kind == InstallKind.Reinstall || !GameDataExtractor.Ready(modDir, gameDir));
        long need = todo.Sum(t => t.File.Size) + (newReloaded ? 120_000_000 : 0) + (extract ? GameDataExtractor.ApproxBytes : 0);
        var drive = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(modsDir))!);   // a network folder was refused above
        string runtimes = Runtimes.HasDesktopRuntime9() && Runtimes.HasVcRuntime() ? "" : " · 将为本机安装缺少的 .NET 9 或 Visual C++ 运行库，Windows 会请求授权。\n";
        string summary =
            $"{(kind == InstallKind.Reinstall ? "重新安装" : state.InstalledVersion == null ? "安装" : back ? "回退到" : "更新到")} {Product.Name} {release.Version}。\n\n" +
            (back ? "将保留你的设置和存档。\n\n" : string.IsNullOrWhiteSpace(release.Notes) ? "" : $"本次更新\n{release.Notes.Trim()}\n\n") +
            (download == 0 ? "所有文件均为最新，无需下载。\n"
                : $"需下载约 {Mb(download)}{(newReloaded ? "（含 Reloaded II）" : "")}。共 {release.Files.Count} 个文件，本次安装 {todo.Count} 个。\n") +
            $"{drive.Name.TrimEnd('\\', ':')} 盘需要约 {Mb(need)} 空间，当前可用 {Mb(drive.AvailableFreeSpace)}。\n\n安装位置和选项\n" +
            (newReloaded ? $" · Reloaded II 安装目录 {folder}\n" : $" · 使用现有的 Reloaded II 目录 {reloaded!.RootDir}\n") +
            $" · Mod 安装目录 {modDir}\n" +
            (extract ? $" · 将从本机游戏提取约 {Mb(GameDataExtractor.ApproxBytes)} 的数据到 {dataDir}\n" : "") +
            (newReloaded ? $" · Reloaded II 配置目录 {Path.GetDirectoryName(ReloadedSetup.ConfigPath)}\n" : "") +
            (options.SteamStart ? $" · 从 Steam 启动游戏时自动加载 Mod。将把 Reloaded II 引导程序和 Ultimate ASI Loader 安装到 {gameDir}\n"
                : SteamStart.IsOn(gameDir) ? " · 将移除游戏目录中的 Reloaded II 引导程序，从 Steam 启动游戏时不再加载 Mod。\n" : "") +
            (options.HideConsole ? " · 所有使用 Reloaded II 的游戏都将隐藏控制台窗口。\n" : " · 显示 Reloaded II 控制台窗口。\n") +
            (options.Shortcuts ? $" · 在桌面和开始菜单创建“{Product.ShortcutName}”快捷方式。\n"
                : HasShortcuts ? $" · 移除桌面和开始菜单中的“{Product.ShortcutName}”快捷方式。\n" : "") +
            (!options.SteamStart && !options.Shortcuts ? " · 未启用 Steam 自动加载，也未创建快捷方式。请从 Reloaded II 启动游戏以使用 Mod。\n" : "") +
            runtimes + "\n是否继续？";
        if (need > drive.AvailableFreeSpace) { _ui.Error("磁盘空间不足", summary.Replace("\n\n是否继续？", "") + "\n\n请释放磁盘空间或选择其他文件夹。"); return false; }
        if (!_ui.AskYesNo($"{Product.Name} {release.Version}", summary)) { _ui.Log("已取消安装。"); return false; }

        // 4. Windows' runtimes, then Reloaded
        await Runtimes.EnsureAsync(_http, _ui, ct);
        if (newReloaded) reloaded = await ReloadedSetup.InstallPortableAsync(folder, release, _http, _ui, ct);
        else _ui.Log($"正在使用 {reloaded!.RootDir} 中的 Reloaded II。");

        foreach (var (folder2, version) in keptNewer) _ui.Log($"已保留较新的 {folder2} {version}，其他 Mod 可能需要它。");
        // the game started while the steps above ran: its files would be locked half-way
        if (Process.GetProcessesByName(Path.GetFileNameWithoutExtension(Product.GameExe)).Length > 0)
        { _ui.Error("游戏正在运行", "请先保存并退出《女神异闻录 5 皇家版》，再重试。"); return false; }

        // 5. the mod's files: only the ones that differ
        _ui.Log(todo.Count == 0 ? "Mod 文件已是最新。" : $"正在下载 Mod（{Mb(release.PackageSize)}），将安装 {todo.Count} 个文件"
                + (todo.Count <= 10 ? "，包括 " + string.Join("、", todo.Select(t => t.File.Path.Split('/').Last())) : "") + "…");
        int removed = await new PackageSync(_ui, _source).ApplyAsync(release, reloaded!.ModsDir, todo, ct);
        if (removed > 0) _ui.Log($"已移除当前版本不再使用的 {removed} 个文件。");

        // 6. starting from Steam (SteamStart): set up or taken out. A test install touches only a game folder inside its test folder
        //    A step that fails (a locked file, a folder that needs administrator rights) is said and the install goes on: the mod is still
        //    turned on below, and the shortcuts are made when Steam start was asked for and is not there (review 28)
        bool steamOn = SteamStart.IsOn(gameDir);
        if (_opt.Test && !InTestDir(gameDir)) _ui.Log("测试安装，保留原游戏目录。");
        else
        {
            string loader = Path.Combine(reloaded.ModsDir, Product.ModId, SteamStart.LoaderInMod);
            try
            {
                if (options.SteamStart)
                {
                    if (!SteamStart.Enable(game, ReloadedSetup.Bootstrapper64 ?? Path.Combine(reloaded.RootDir, "Loader", "x64", "Bootstrapper",
                                           "Reloaded.Mod.Loader.Bootstrapper.dll"), loader, _ui))
                        SteamStart.RemoveBootstrapper(gameDir);   // not set up: nothing of ours half-set
                }
                else if (steamOn) SteamStart.Disable(game, loader, _ui);
            }
            catch (Exception ex)
            {
                _ui.Log($"无法{(options.SteamStart ? "启用" : "关闭")} Steam 自动加载。{ex.Message}");
                if (options.SteamStart) try { SteamStart.RemoveBootstrapper(gameDir); } catch (Exception) { }
            }
            steamOn = SteamStart.IsOn(gameDir);
        }

        // 7. the game's entry in Reloaded, the mod enabled; Reloaded does not load itself a second time while the game loads it (DontInject)
        if (AppConfigWriter.Write(reloaded.AppsDir, game, dontInject: steamOn))
            _ui.Log("无法读取 Reloaded II 的游戏配置，已重新创建。旧配置已保存为 AppConfig.json.bak。");
        _ui.Log("已为《女神异闻录 5 皇家版》启用 Mod。");

        // 8. Reloaded's console window (its own setting, the whole PC's)
        if (ReloadedSetup.SetShowConsole(!options.HideConsole))
            _ui.Log(options.HideConsole ? "已隐藏 Reloaded II 控制台窗口。" : "已显示 Reloaded II 控制台窗口。");
        else _ui.Log("无法读写 Reloaded II 的配置文件，控制台设置未更改。");

        // 9. the shortcuts, BEFORE the game data: an extraction that fails leaves a playable install (the mod extracts it on its
        //    first start; review, 2026-10-29). Made when chosen, and when Steam start was asked for and could not be set up: the
        //    player is never left with no way to start the mod. A test install makes none: its Reloaded is not the PC's.
        bool shortcuts = options.Shortcuts || options.SteamStart && !steamOn;
        try
        {
            if (_opt.Test) _ui.Log("测试安装，跳过快捷方式设置。");
            else if (shortcuts)
            {
                string args = $"--launch \"{game}\"";
                ShortcutWriter.Create(DesktopShortcut, reloaded.LauncherPath, args, reloaded.RootDir, game, Product.ShortcutTitle);
                ShortcutWriter.Create(StartMenuShortcut, reloaded.LauncherPath, args, reloaded.RootDir, game, Product.ShortcutTitle);
                _ui.Log($"{(options.Shortcuts ? "" : "无法启用 Steam 自动加载。")}已在桌面和开始菜单创建“{Product.ShortcutName}”快捷方式。");
            }
            else if (HasShortcuts)
            {
                // only OURS: a shortcut of that name that starts Reloaded II (a player's own of the same name stays; review 28)
                foreach (var lnk in new[] { DesktopShortcut, StartMenuShortcut })
                    if (File.Exists(lnk) && ShortcutWriter.TargetOf(lnk)?.EndsWith("Reloaded-II.exe", StringComparison.OrdinalIgnoreCase) == true) File.Delete(lnk);
                _ui.Log($"已移除“{Product.ShortcutName}”快捷方式。");
            }
        }
        catch (Exception ex) { _ui.Log($"无法{(shortcuts ? "创建" : "移除")}快捷方式。{ex.Message}"); }
        // no copy of the installer and no shortcut to it (Haru, 2026-10-29: "we don't want to put the mod exe in the start menu for
        // players"): an update is the downloaded installer run again. Reloaded's own, to add more mods: once, with a new Reloaded
        if (!_opt.Test && newReloaded && mode == InstallMode.WithReloaded)
        {
            ShortcutWriter.Create(Path.Combine(ShortcutWriter.StartMenuDir, "Reloaded II.lnk"), reloaded.LauncherPath, "", reloaded.RootDir, reloaded.LauncherPath);
            _ui.Log("已在开始菜单创建 Reloaded II 快捷方式。");
        }
        try
        {
            File.WriteAllText(Path.Combine(reloaded.ModsDir, Product.ModId, OptionsMarker),
            $"{{\n  \"note\": \"下次打开安装器时，将根据本机当前配置显示各选项。\",\n" +
            $"  \"steam_start\": {(steamOn ? "true" : "false")},\n  \"hide_console\": {(options.HideConsole ? "true" : "false")},\n" +
            $"  \"shortcuts\": {(shortcuts ? "true" : "false")}\n}}\n");
        }
        catch (Exception ex) { _ui.Log($"无法保存安装选项。{ex.Message}"); }
        HowToPlay = steamOn ? "从 Steam 启动《女神异闻录 5 皇家版》即可使用 Mod。"
                  : shortcuts ? $"双击桌面上的“{Product.ShortcutName}”即可开始游戏。"
                  : "请从 Reloaded II 启动《女神异闻录 5 皇家版》。";

        // 10. the game data
        if (extract)
        {
            _ui.Log($"正在从本机游戏提取 Mod 所需的数据到 {dataDir}，大约需要一到两分钟。");
            try
            {
                int n = await Task.Run(() => GameDataExtractor.Extract(modDir, gameDir, _ui, ct), ct);
                _ui.Log($"已提取 {n} 个游戏文件。");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _ui.Log($"提取游戏数据失败。{ex.Message} Mod 将在首次启动时自动提取。");
            }
        }
        else _ui.Log(GameDataExtractor.CanExtract(modDir) ? "游戏数据已提取。" : "游戏数据目录是指向其他文件夹的链接，已保留原状。");

        _ui.Log($"已将 {Product.Name} {release.Version} 安装到{(_opt.Test ? "测试目录" : modDir)}。");
        return true;
    }

    static string Mb(long bytes) => bytes >= 1L << 30 ? $"{bytes / (double)(1L << 30):0.0} GB" : $"{Math.Max(1, bytes >> 20)} MB";
}
