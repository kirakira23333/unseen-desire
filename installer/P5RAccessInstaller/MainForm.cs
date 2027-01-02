using System.Windows.Forms.Automation;

namespace P5RAccessInstaller;

/// <summary>Game selection, installation options and a live progress log for screen readers.</summary>
public class MainForm : Form, IUserInteraction
{
    readonly InstallEngine _engine;
    InstallState _state = new(null, null, null, null, null);
    bool _busy;

    readonly TableLayoutPanel _root = new() { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 8, Padding = new Padding(10) };
    readonly TableLayoutPanel _gameRow = new() { Dock = DockStyle.Top, ColumnCount = 4, RowCount = 1, AutoSize = true, Enabled = false };
    readonly ComboBox _game = new() { AccessibleName = "游戏主目录，包含 P5R.exe", Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList };
    readonly Label _summary = new() { AutoSize = true, AccessibleName = "安装状态" };
    readonly GroupBox _versionBox = new() { Text = "选择版本", AccessibleName = "选择版本", AutoSize = true, Dock = DockStyle.Top, Visible = false };
    readonly RadioButton _stable = new() { AutoSize = true, Checked = true };
    readonly RadioButton _testing = new() { AutoSize = true };
    readonly GroupBox _wayBox = new() { Text = "安装方式", AccessibleName = "安装方式", AutoSize = true, Dock = DockStyle.Top };
    readonly RadioButton _with = new() { Text = "单独安装 Reloaded II（推荐，方便管理其他 Mod）", AutoSize = true, Checked = true };
    readonly RadioButton _without = new() { Text = "将 Reloaded II 安装到游戏目录下的 Mod 文件夹中（隐藏运行）", AutoSize = true };
    readonly Label _folderLabel = new() { Text = "Reloaded II 安装目录", AutoSize = true };
    readonly TextBox _folder = new() { AccessibleName = "Reloaded II 安装目录", Width = 520 };
    readonly Button _browse = new() { Text = "浏览…", AccessibleName = "浏览 Reloaded II 安装目录", AutoSize = true };
    readonly GroupBox _optionsBox = new() { Text = "安装选项", AccessibleName = "安装选项", AutoSize = true, Dock = DockStyle.Top };
    readonly CheckBox _steamStart = new() { Text = "从 Steam 启动游戏时自动加载 Mod（推荐）", AutoSize = true };
    readonly CheckBox _hideConsole = new() { Text = "隐藏 Reloaded II 控制台窗口（影响所有使用 Reloaded II 的游戏）", AutoSize = true };
    readonly CheckBox _shortcuts = new() { Text = "在桌面和开始菜单创建快捷方式", AutoSize = true };
    readonly Button _install = new() { Text = "安装", AccessibleName = "安装", AutoSize = true, Enabled = false };
    readonly Button _update = new() { Text = "更新", AccessibleName = "更新", AutoSize = true, Visible = false };
    readonly Button _reinstall = new() { Text = "重新安装", AccessibleName = "重新安装", AutoSize = true, Visible = false };
    readonly ListBox _log = new() { AccessibleName = "安装日志", Dock = DockStyle.Fill, HorizontalScrollbar = true };
    readonly Label _live = new() { AutoSize = true, AccessibleRole = AccessibleRole.StatusBar, AccessibleName = "最新消息", Dock = DockStyle.Fill };
    string _lastWhat = ""; int _lastPct = -100;
    bool _folderTyped;
    bool _versionTouched, _settingVersion;

    public MainForm(Options opt)
    {
        _engine = new InstallEngine(this, opt);
        Text = $"{Product.Name} 中文安装器 {typeof(MainForm).Assembly.GetName().Version!.ToString(3)} · kirakira23333{(opt.Test ? "（测试模式）" : "")}";
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(850, 640);
        MinimumSize = new Size(810, 580);

        var browseGame = new Button { Text = "浏览游戏目录…", AutoSize = true, TabIndex = 1 };
        var detect = new Button { Text = "重新检测", AccessibleName = "重新检测游戏目录", AutoSize = true, TabIndex = 2 };
        _gameRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _gameRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        _gameRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _gameRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _gameRow.Controls.Add(new Label { Text = "游戏主目录", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 0);
        _gameRow.Controls.Add(_game, 1, 0);
        _gameRow.Controls.Add(browseGame, 2, 0);
        _gameRow.Controls.Add(detect, 3, 0);
        _game.TabIndex = 0;
        _game.SelectedIndexChanged += (_, _) => SelectGame();
        browseGame.Click += (_, _) => BrowseGame();
        detect.Click += (_, _) => ShowGames(SteamLocator.Detect(_state.Reloaded?.AppsDir), _state.GameExe);

        var way = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, Dock = DockStyle.Fill, WrapContents = false };
        way.Controls.Add(_with); way.Controls.Add(_without);
        var folderRow = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, AutoSize = true, WrapContents = false };
        folderRow.Controls.Add(_folderLabel); folderRow.Controls.Add(_folder); folderRow.Controls.Add(_browse);
        way.Controls.Add(folderRow);
        _with.TabIndex = 0; _without.TabIndex = 1; folderRow.TabIndex = 2; _folder.TabIndex = 0; _browse.TabIndex = 1;
        _wayBox.Controls.Add(way);
        var versions = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, Dock = DockStyle.Fill, WrapContents = false };
        versions.Controls.Add(_stable); versions.Controls.Add(_testing);
        _stable.TabIndex = 0; _testing.TabIndex = 1;
        _versionBox.Controls.Add(versions);
        var options = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, Dock = DockStyle.Fill, WrapContents = false };
        foreach (var c in new[] { _steamStart, _hideConsole, _shortcuts }) { c.AccessibleName = c.Text; options.Controls.Add(c); }
        _steamStart.TabIndex = 0; _hideConsole.TabIndex = 1; _shortcuts.TabIndex = 2;
        _optionsBox.Controls.Add(options);

        _root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (int row = 0; row < 6; row++) _root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        _root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _root.Controls.Add(_summary, 0, 0);
        _root.Controls.Add(_gameRow, 0, 1);
        _root.Controls.Add(_versionBox, 0, 2);
        _root.Controls.Add(_wayBox, 0, 3);
        _root.Controls.Add(_optionsBox, 0, 4);
        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, AutoSize = true, WrapContents = false };
        buttons.Controls.Add(_install); buttons.Controls.Add(_update); buttons.Controls.Add(_reinstall);
        _install.TabIndex = 0; _update.TabIndex = 1; _reinstall.TabIndex = 2;
        _root.Controls.Add(buttons, 0, 5);
        _root.Controls.Add(_log, 0, 6);
        _root.Controls.Add(_live, 0, 7);
        foreach (Control c in _root.Controls) c.TabIndex = _root.GetRow(c);
        Controls.Add(_root);
        if (!SystemInformation.HighContrast &&
            Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", null) is 0)
            ApplyDarkColors(this);

        // the folder follows the way chosen until the player types or browses one
        _with.CheckedChanged += (_, _) => { if (!_folderTyped) _folder.Text = InstallEngine.DefaultFolder(Mode, _state.GameExe); };
        _folder.TextChanged += (_, _) => { if (_folder.Focused) _folderTyped = true; };
        _stable.CheckedChanged += (_, _) => { if (!_settingVersion) { _versionTouched = true; ShowButtons(); } };
        _browse.Click += (_, _) =>
        {
            using var d = new FolderBrowserDialog { Description = "选择 Reloaded II 的安装目录", UseDescriptionForTitle = true, SelectedPath = _folder.Text };
            if (d.ShowDialog(this) == DialogResult.OK) { _folder.Text = d.SelectedPath; _folderTyped = true; Log($"已选择 Reloaded II 安装目录 {d.SelectedPath}"); }
        };
        _install.Click += async (_, _) => await RunInstall(InstallKind.Install);
        _update.Click += async (_, _) => await RunInstall(InstallKind.Update);
        _reinstall.Click += async (_, _) => await RunInstall(InstallKind.Reinstall);
        FormClosing += (_, e) =>
        {
            if (!_busy) return;
            e.Cancel = true;
            MessageBox.Show(this, "安装尚未完成。现在关闭会导致 Mod 安装不完整，请等待安装完成。", "正在安装", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        };
        Shown += async (_, _) =>
        {
            try { await RefreshState(); }
            catch (Exception ex) { Log("检查运行环境失败。" + ex.Message); }
            if (IsDisposed || !IsHandleCreated) return;
            _game.Focus();
        };
    }

    // Keep button text legible on light visual styles and cover Windows 10's client area.
    static void ApplyDarkColors(Control control)
    {
        control.ForeColor = Color.WhiteSmoke;
        control.BackColor = control is TextBox or ListBox or ComboBox or Button ? Color.FromArgb(54, 54, 54) : Color.FromArgb(32, 32, 32);
        if (control is Button button)
        {
            button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderColor = Color.Gray;
            button.FlatAppearance.MouseOverBackColor = Color.FromArgb(70, 70, 70);
        }
        if (control is ComboBox combo) combo.FlatStyle = FlatStyle.Flat;
        foreach (Control child in control.Controls) ApplyDarkColors(child);
    }

    void ShowGames(string[] games, string? selected)
    {
        if (selected != null && !games.Contains(selected, StringComparer.OrdinalIgnoreCase) && File.Exists(selected))
            games = [..games, selected];
        _game.Items.Clear();
        foreach (string exe in games) _game.Items.Add(Path.GetDirectoryName(exe)!);
        _game.SelectedIndex = games.Length == 1 ? 0 :
            Array.FindIndex(games, p => string.Equals(p, selected, StringComparison.OrdinalIgnoreCase));
        if (_game.SelectedIndex < 0)
        {
            SelectGame();
            Log(games.Length == 0 ? "没有找到游戏，请浏览并选择包含 P5R.exe 的主目录。"
                : $"找到 {games.Length} 个游戏目录，请从列表中选择实际启动游戏的位置。");
        }
    }

    void SelectGame()
    {
        string? game = _game.SelectedItem is string dir ? Path.Combine(dir, Product.GameExe) : null;
        _state = _state with { GameExe = game };
        if (!_folderTyped) _folder.Text = InstallEngine.DefaultFolder(Mode, game);
        if (game != null)
        {
            _steamStart.Checked = _engine.CurrentOptions(game, _state.Reloaded).SteamStart;
            Log($"游戏程序 {game}");
        }
    }

    void BrowseGame()
    {
        using var dialog = new FolderBrowserDialog { Description = "选择包含 P5R.exe 的游戏主目录", UseDescriptionForTitle = true,
            SelectedPath = _game.Text, ShowNewFolderButton = false };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            string dir = Path.GetDirectoryName(SteamLocator.Validate(dialog.SelectedPath))!;
            if (!_game.Items.Contains(dir)) _game.Items.Add(dir);
            _game.SelectedItem = dir;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            Error("游戏目录无效", ex.Message);
        }
    }

    InstallMode Mode => _without.Checked ? InstallMode.WithoutReloaded : InstallMode.WithReloaded;

    /// <summary>The version the buttons act on: Stable, or Testing while it is offered and chosen.</summary>
    Manifest? Chosen => _testing.Checked && _state.Testing != null ? _state.Testing : _state.Latest;

    async Task RefreshState()
    {
        Log("正在检查游戏、运行环境和最新版本…");
        string? selected = _state.GameExe;
        _state = await _engine.RefreshAsync(CancellationToken.None);
        if (IsDisposed || !IsHandleCreated) return;
        string reloaded = _state.Reloaded?.RootDir ?? "未安装";
        string versions = _state.Testing != null ? $"稳定版 {_state.Latest!.Version}，测试版 {_state.Testing.Version}。" : $"最新版本 {_state.Latest?.Version ?? "未知"}。";
        _summary.Text = $"当前版本 {_state.InstalledVersion ?? "未安装"}。{versions}Reloaded II {reloaded}。";
        _summary.AccessibleName = "安装状态。" + _summary.Text;
        _wayBox.Visible = _state.Reloaded == null;
        _versionBox.Visible = _state.Testing != null;
        // the options as the PC is (the defaults the first time they are shown): a shortcut the player deleted stays unchecked
        var o = _state.Options ?? InstallOptions.Defaults;
        _hideConsole.Checked = o.HideConsole; _shortcuts.Checked = o.Shortcuts;
        ShowGames(_state.GameExes, selected);
        _gameRow.Enabled = !_busy;
        _settingVersion = true;
        if (_state.Testing != null)
        {
            _stable.Text = _stable.AccessibleName = $"稳定版 {_state.Latest!.Version}（推荐）";
            _testing.Text = _testing.AccessibleName = $"测试版 {_state.Testing.Version}（包含最新修复和功能，遇到问题可切回稳定版）";
        }
        // a player already on Testing finds it chosen; everyone else finds Stable
        bool onTesting = _state.Testing != null && Manifest.ParseVersion(_state.InstalledVersion ?? "0") > Manifest.ParseVersion(_state.Latest!.Version);
        if (_state.Testing == null) _stable.Checked = true;
        else if (!_versionTouched) { _testing.Checked = onTesting; _stable.Checked = !onTesting; }
        _settingVersion = false;
        ShowButtons();
        Log(_summary.Text);
        if (_state.Reloaded != null) Log($"已在 {_state.Reloaded.RootDir} 找到 Reloaded II，Mod 将安装到该目录。");
        if (_state.Problem != null) Error("无法获取 Mod 文件", _state.Problem);
    }

    /// <summary>The buttons say what they would do with the version chosen.</summary>
    void ShowButtons()
    {
        var latest = Chosen;
        bool installed = _state.InstalledVersion != null;
        _install.Visible = !installed;
        _update.Visible = _reinstall.Visible = installed;
        _install.Enabled = _update.Enabled = _reinstall.Enabled = !_busy && latest != null;
        _install.Text = latest == null ? "安装（无法获取 Mod 文件）" : $"安装 {Product.Name} {latest.Version}";
        var have = Manifest.ParseVersion(_state.InstalledVersion ?? "0");
        _update.Text = latest == null ? "更新（无法获取 Mod 文件）"
            : have < Manifest.ParseVersion(latest.Version) ? $"更新到 {latest.Version}"
            : have > Manifest.ParseVersion(latest.Version) ? $"回退到 {latest.Version}"
            : $"检查更新（当前版本 {latest.Version}，仅替换损坏或缺失的文件）";
        _reinstall.Text = latest == null ? "重新安装（无法获取 Mod 文件）" : $"重新安装 {latest.Version}（重新下载并提取游戏数据）";
        foreach (var b in new[] { _install, _update, _reinstall }) b.AccessibleName = b.Text;
    }

    async Task RunInstall(InstallKind kind)
    {
        if (_busy) { Log("正在安装，请稍候。"); return; }
        if (_state.GameExe == null)
        {
            Error("请选择游戏目录", "请从列表中选择游戏，或浏览包含 P5R.exe 的主目录。");
            _game.Focus();
            return;
        }
        string folder = _folder.Text.Trim();
        // the same check the install makes (InstallEngine.FolderProblem), said before anything starts
        if (_state.Reloaded == null && InstallEngine.FolderProblem(folder, Path.GetDirectoryName(_state.GameExe ?? "")) is { } problem) { Error("请选择其他文件夹", problem); return; }
        _busy = true;
        _gameRow.Enabled = false;
        _install.Enabled = _update.Enabled = _reinstall.Enabled = false;
        try
        {
            var mode = Mode;
            var chosen = Chosen;
            bool back = kind == InstallKind.Update && chosen != null && Manifest.ParseVersion(_state.InstalledVersion ?? "0") > Manifest.ParseVersion(chosen.Version);
            var options = new InstallOptions(_steamStart.Checked, _hideConsole.Checked, _shortcuts.Checked);
            var ok = await Task.Run(() => _engine.InstallAsync(_state, mode, folder, CancellationToken.None, kind, chosen, options));
            string done = back ? $"已回退到 {chosen!.Version}。" : kind == InstallKind.Update ? "更新完成。" : kind == InstallKind.Reinstall ? "重新安装完成。" : "安装完成。";
            if (ok) MessageBox.Show(this, $"{done}{_engine.HowToPlay}以后需要更新或切换版本时，请再次运行本安装器。", "完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        finally
        {
            try { await RefreshState(); }
            finally { _busy = false; _gameRow.Enabled = true; ShowButtons(); }
        }
    }

    // ---- IUserInteraction (any thread) ----
    void OnUi(Action a) { if (IsDisposed || !IsHandleCreated) return; if (InvokeRequired) Invoke(a); else a(); }
    T OnUi<T>(Func<T> f) { if (IsDisposed || !IsHandleCreated) return default!; return InvokeRequired ? Invoke(f) : f(); }

    public void Log(string line) => OnUi(() =>
    {
        _log.Items.Add(line); _log.TopIndex = _log.Items.Count - 1;
        if (!_log.Focused) _log.SelectedIndex = _log.Items.Count - 1;
        _live.Text = line;
        _live.AccessibleName = "最新消息。" + line;
        _live.AccessibilityObject.RaiseAutomationNotification(AutomationNotificationKind.ActionCompleted, AutomationNotificationProcessing.All, line);
    });

    public void Progress(string what, int percent)
    {
        if (what != _lastWhat) { _lastWhat = what; _lastPct = -100; }
        if (percent < _lastPct + 20 && percent != 100) return;
        _lastPct = percent;
        Log($"{what}，{percent}%");
    }

    public bool AskYesNo(string title, string q) => OnUi(() =>
    {
        Log(q.Replace("\n", " "));   // the question stays in the log once the box is gone
        return MessageBox.Show(this, q, title, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;
    });

    public void Error(string title, string m) => OnUi(() =>
    {
        Log("错误。" + title); Log(m);
        MessageBox.Show(this, m, title, MessageBoxButtons.OK, MessageBoxIcon.Error);
    });

}
