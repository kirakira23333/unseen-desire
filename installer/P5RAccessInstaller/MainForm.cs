using System.Windows.Forms.Automation;

namespace P5RAccessInstaller;

/// <summary>
/// The installer's window, ONE page top to bottom, every control a stock Win32 one NVDA reads with no extra work (P4G's window,
/// adapted): the status summary; which version, only while a Testing version is up (Stable or Testing; focus starts here, so a
/// player hears the choice); how to install (with Reloaded II — recommended for more mods — or without it); the folder for
/// Reloaded II with Browse; the options (Steam start, Reloaded's console, the shortcuts: Haru, 2026-12-06); Install; the progress log and
/// the latest line. Every line goes to the log, a status-bar label and
/// a UIA notification that speaks without moving focus. With a Reloaded II already on the PC the way and the folder are hidden:
/// the mod is added to it.
/// </summary>
public class MainForm : Form, IUserInteraction
{
    readonly InstallEngine _engine;
    InstallState _state = new(null, null, null, null, null);
    bool _busy;

    readonly TableLayoutPanel _root = new() { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 7 };
    readonly Label _summary = new() { AutoSize = true, AccessibleName = "安装状态" };
    readonly GroupBox _versionBox = new() { Text = "选择版本", AccessibleName = "选择版本", AutoSize = true, Dock = DockStyle.Top, Visible = false };
    readonly RadioButton _stable = new() { AutoSize = true, Checked = true };
    readonly RadioButton _testing = new() { AutoSize = true };
    readonly GroupBox _wayBox = new() { Text = "安装方式", AccessibleName = "安装方式", AutoSize = true, Dock = DockStyle.Top };
    readonly RadioButton _with = new() { Text = "单独安装 Reloaded II（推荐，方便管理其他 Mod）", AutoSize = true, Checked = true };
    readonly RadioButton _without = new() { Text = "将 Reloaded II 安装到游戏目录下的 Mod 文件夹中（隐藏运行）", AutoSize = true };
    readonly Label _folderLabel = new() { Text = "Reloaded II 安装目录", AutoSize = true };
    readonly TextBox _folder = new() { AccessibleName = "Reloaded II 安装目录", Width = 520 };
    readonly Button _browse = new() { Text = "浏览…", AccessibleName = "浏览文件夹", AutoSize = true };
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
        Text = $"{Product.Name} 中文安装器 · kirakira23333{(opt.Test ? "（测试模式）" : "")}";
        Width = 820; Height = 600; StartPosition = FormStartPosition.CenterScreen;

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
        _root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        _root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _root.Controls.Add(_summary, 0, 0);
        _root.Controls.Add(_versionBox, 0, 1);
        _root.Controls.Add(_wayBox, 0, 2);
        _root.Controls.Add(_optionsBox, 0, 3);
        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, AutoSize = true, WrapContents = false };
        buttons.Controls.Add(_install); buttons.Controls.Add(_update); buttons.Controls.Add(_reinstall);
        _install.TabIndex = 0; _update.TabIndex = 1; _reinstall.TabIndex = 2;
        _root.Controls.Add(buttons, 0, 4);
        _root.Controls.Add(_log, 0, 5);
        _root.Controls.Add(_live, 0, 6);
        _summary.TabIndex = 0; _versionBox.TabIndex = 1; _wayBox.TabIndex = 2; _optionsBox.TabIndex = 3; buttons.TabIndex = 4; _log.TabIndex = 5; _live.TabIndex = 6;
        Controls.Add(_root);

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
            // the TOP of the window first (Haru, 2026-12-06: "take me to the top"): the version while a Testing one is up, else how to install
            // (a new install), else the options - the player reads down to the buttons
            if (_versionBox.Visible) (_testing.Checked ? _testing : _stable).Focus();
            else if (_wayBox.Visible) (_without.Checked ? _without : _with).Focus();
            else _steamStart.Focus();
        };
    }

    InstallMode Mode => _without.Checked ? InstallMode.WithoutReloaded : InstallMode.WithReloaded;

    /// <summary>The version the buttons act on: Stable, or Testing while it is offered and chosen.</summary>
    Manifest? Chosen => _testing.Checked && _state.Testing != null ? _state.Testing : _state.Latest;

    async Task RefreshState()
    {
        Log("正在检查游戏、运行环境和最新版本…");
        _state = await _engine.RefreshAsync(CancellationToken.None);
        if (IsDisposed || !IsHandleCreated) return;
        string reloaded = _state.Reloaded?.RootDir ?? "未安装";
        string versions = _state.Testing != null ? $"稳定版 {_state.Latest!.Version}，测试版 {_state.Testing.Version}。" : $"最新版本 {_state.Latest?.Version ?? "未知"}。";
        _summary.Text = $"游戏路径 {_state.GameExe ?? "未找到"}。Reloaded II {reloaded}。当前版本 {_state.InstalledVersion ?? "未安装"}。{versions}";
        _summary.AccessibleName = "安装状态。" + _summary.Text;
        _wayBox.Visible = _state.Reloaded == null;   // a Reloaded already there: the mod goes into it
        if (!_folderTyped) _folder.Text = InstallEngine.DefaultFolder(Mode, _state.GameExe);
        _versionBox.Visible = _state.Testing != null;
        // the options as the PC is (the defaults the first time they are shown): a shortcut the player deleted stays unchecked
        var o = _state.Options ?? InstallOptions.Defaults;
        _steamStart.Checked = o.SteamStart; _hideConsole.Checked = o.HideConsole; _shortcuts.Checked = o.Shortcuts;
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
        string folder = _folder.Text.Trim();
        // the same check the install makes (InstallEngine.FolderProblem), said before anything starts
        if (_state.Reloaded == null && InstallEngine.FolderProblem(folder, Path.GetDirectoryName(_state.GameExe ?? "")) is { } problem) { Error("请选择其他文件夹", problem); return; }
        _busy = true;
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
            finally { _busy = false; _install.Enabled = _update.Enabled = _reinstall.Enabled = _state.Latest != null; }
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

    public string? BrowseForFile(string title, string filter) => OnUi(() =>
    {
        using var d = new OpenFileDialog { Title = title, Filter = filter, CheckFileExists = true };
        return d.ShowDialog(this) == DialogResult.OK ? d.FileName : null;
    });
}
