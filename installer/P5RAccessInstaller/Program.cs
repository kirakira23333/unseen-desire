namespace P5RAccessInstaller;

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        System.Globalization.CultureInfo.DefaultThreadCurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo("zh-CN");
        // --extract-to <mod folder> [game folder]: only the game data, no window — a support step and the extraction's own test
        if (args.Length >= 2 && args[0] == "--extract-to")
        {
            var ui = new FileLog(Path.Combine(args[1], "extract_log.txt"));
            try
            {
                string game = args.Length >= 3 ? args[2] : SteamLocator.Detect(null) is [var exe] ? Path.GetDirectoryName(exe)!
                    : throw new IOException("请在 --extract-to 的输出目录后指定游戏主目录。");
                ui.Log($"已提取 {GameDataExtractor.Extract(args[1], game, ui, CancellationToken.None)} 个文件。");
            }
            catch (Exception ex) { ui.Error("提取失败", ex.ToString()); Environment.ExitCode = 1; }
            return;
        }
        // --unattended --mode with|without --folder <path> [--source …] [--game …] [--channel stable|testing] [--steam on|off] [--console hide|show]
        // [--shortcuts on|off]: the whole install with no window, every question answered yes, the log in the folder — the install's own end-to-end
        // test; an option not given starts as the window's box would
        if (args.Contains("--unattended"))
        {
            var opt = Options.Parse(args);
            string folder = ArgAfter(args, "--folder") ?? throw new ArgumentException("使用 --unattended 时需要指定 --folder");
            var mode = ArgAfter(args, "--mode") == "without" ? InstallMode.WithoutReloaded : InstallMode.WithReloaded;
            var ui = new FileLog(Path.Combine(Path.GetTempPath(), "P5RAccessInstaller_unattended.txt"));
            var engine = new InstallEngine(ui, opt);
            var state = engine.RefreshAsync(CancellationToken.None).GetAwaiter().GetResult();
            ui.Log($"游戏 {state.GameExe}，Reloaded II 目录 {state.Reloaded?.RootDir}，已安装版本 {state.InstalledVersion}，稳定版 {state.Latest?.Version}，测试版 {state.Testing?.Version}，错误信息 {state.Problem}");
            var kind = ArgAfter(args, "--kind") switch { "update" => InstallKind.Update, "reinstall" => InstallKind.Reinstall, _ => InstallKind.Install };
            bool wantsTesting = ArgAfter(args, "--channel") == "testing";
            if (wantsTesting && state.Testing == null) { ui.Error("暂无测试版", "目前没有比稳定版更新的测试版。"); Environment.ExitCode = 1; return; }
            var o = state.Options ?? InstallOptions.Defaults;
            var options = new InstallOptions(ArgAfter(args, "--steam") is { } st ? st == "on" : o.SteamStart,
                                             ArgAfter(args, "--console") is { } co ? co == "hide" : o.HideConsole,
                                             ArgAfter(args, "--shortcuts") is { } sc ? sc == "on" : o.Shortcuts);
            ui.Log($"安装选项。Steam 自动加载{(options.SteamStart ? "开启" : "关闭")}，控制台{(options.HideConsole ? "隐藏" : "显示")}，快捷方式{(options.Shortcuts ? "创建" : "不创建")}。");
            Environment.ExitCode = engine.InstallAsync(state, mode, folder, CancellationToken.None, kind, wantsTesting ? state.Testing : state.Latest, options).GetAwaiter().GetResult() ? 0 : 1;
            return;
        }
        ApplicationConfiguration.Initialize();
#pragma warning disable WFO5001
        Application.SetColorMode(SystemColorMode.System);
#pragma warning restore WFO5001
        // one readable sentence instead of the WinForms crash dialog's stack trace
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) =>
            MessageBox.Show("发生意外错误。" + e.Exception.Message, $"{Product.Name} 中文安装器", MessageBoxButtons.OK, MessageBoxIcon.Error);
        Application.Run(new MainForm(Options.Parse(args)));
    }

    static string? ArgAfter(string[] args, string name) => Array.IndexOf(args, name) is var i and >= 0 && i + 1 < args.Length ? args[i + 1] : null;
}

/// <summary>The headless steps' log: a text file.</summary>
sealed class FileLog : IUserInteraction
{
    readonly string _path;
    public FileLog(string path) { _path = path; Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllText(path, ""); }
    public void Log(string line) => File.AppendAllText(_path, line + Environment.NewLine);
    public bool AskYesNo(string title, string question) { Log(title + "。" + question); return true; }
    public void Error(string title, string message) => Log("错误。" + title + "。" + message);
    public void Progress(string what, int percent) { if (percent % 25 == 0) Log($"{what}，{percent}%"); }
}
