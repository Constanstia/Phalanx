// SPDX-License-Identifier: GPL-3.0-or-later
// Phalanx. Copyright (C) 2026 the Phalanx contributors.

using System.Diagnostics;
using System.Reflection;

namespace Phalanx;

public sealed class MainForm : Form
{
    private readonly Settings _s = Settings.Load();
    private readonly TextBox _game = new() { Dock = DockStyle.Fill };
    private readonly ComboBox _profile = Choice("Series S (lighter, recommended)", "Series X (heavier)");
    private readonly ComboBox _dlss = Choice("Off", "Quality (sharpest)", "Balanced", "Performance (fastest)");
    private readonly ComboBox _frameGen = Choice("Off (recommended)", "2x (needs an RTX 40 or newer)");
    private readonly ComboBox _fps = Choice("No cap", "30", "60", "120");
    private readonly CheckBox _prebuild = new() { Text = "Prebuild shaders before each start (less stutter in play)", AutoSize = true };
    private readonly CheckBox _showAdvanced = new() { Text = "Advanced", AutoSize = true };
    private readonly TableLayoutPanel _advanced = Grid();
    private readonly TextBox _data = new() { Dock = DockStyle.Fill, PlaceholderText = "Phalanx's own folder" };
    private readonly TextBox _dlssFolder = new() { Dock = DockStyle.Fill, PlaceholderText = "Where the engine looks by itself" };
    private readonly TextBox _extra = new() { Dock = DockStyle.Fill, Multiline = true, AcceptsReturn = true, Height = 70, ScrollBars = ScrollBars.Vertical, PlaceholderText = "VICTORY_NAME=VALUE, one a line" };
    private readonly CheckBox _newer = new() { Text = "Upstream's newer speed switches (more flicker and long frames in our runs)", AutoSize = true };
    private readonly Button _prebuildNow = new() { Text = "Prebuild now", AutoSize = true, Padding = new Padding(10, 4, 10, 4) };
    private readonly Button _play = new() { Text = "Play", AutoSize = true, Padding = new Padding(26, 4, 26, 4) };
    private readonly Label _status = new() { AutoSize = true, MaximumSize = new Size(560, 0) };

    private static readonly string[] Profiles = ["series-s", "series-x"];
    private static readonly string[] DlssModes = ["off", "quality", "balanced", "performance"];
    private static readonly int[] FrameGens = [0, 2];
    private static readonly int[] FpsCaps = [1000, 30, 60, 120];

    public MainForm()
    {
        Text = "Phalanx";
        using (Stream? ico = Assembly.GetExecutingAssembly().GetManifestResourceStream("phalanx.ico"))
            if (ico != null) Icon = new Icon(ico);
        AutoScaleMode = AutoScaleMode.Dpi;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        StartPosition = FormStartPosition.CenterScreen;
        Padding = new Padding(12);
        Font = new Font("Segoe UI", 10f);

        var main = Grid();
        Row(main, "Game", _game, Browse("Browse...", ChooseGame));
        Row(main, "Console profile", _profile);
        Row(main, "DLSS", _dlss);
        Row(main, "Frame generation", _frameGen);
        Row(main, "Frame cap", _fps);
        Row(main, "", _prebuild);
        Row(main, "", _showAdvanced);

        Row(_advanced, "Saves and caches", _data, Browse("Browse...", () => ChooseFolder(_data)));
        Row(_advanced, "DLSS files", _dlssFolder, Browse("Browse...", () => ChooseFolder(_dlssFolder)));
        Row(_advanced, "Extra switches", _extra);
        Row(_advanced, "", _newer);
        _advanced.Visible = false;
        _showAdvanced.CheckedChanged += (_, _) => _advanced.Visible = _showAdvanced.Checked;

        var buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill, Margin = new Padding(0, 10, 0, 0) };
        buttons.Controls.AddRange([_play, _prebuildNow]);
        _play.Font = new Font(Font, FontStyle.Bold);
        AcceptButton = _play;
        _play.Click += (_, _) => Run(Start.Play, "The game is running.", "The game has closed", dlss: true);
        _prebuildNow.Click += (_, _) => Run(Start.Prebuild, "Prebuilding shaders (its own window shows how far it is; the first time takes long).", "Prebuilding has ended");

        var banner = new PictureBox { Dock = DockStyle.Fill, Height = LogicalToDeviceUnits(190), SizeMode = PictureBoxSizeMode.Zoom, Margin = new Padding(0, 0, 0, 8) };
        using (Stream? png = Assembly.GetExecutingAssembly().GetManifestResourceStream("banner.png"))
            if (png != null) banner.Image = new Bitmap(png);

        var all = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1, Dock = DockStyle.Fill };
        all.Controls.AddRange([banner, main, _advanced, buttons, _status]);
        Controls.Add(all);
        Style(this);
        _play.BackColor = Accent;
        _play.ForeColor = Ground; // white on the gold would be hard to read

        Show(_s);
        FormClosing += (_, _) => { Read(); TrySave(); };
    }

    // The colours of the logo: its charcoal ground, a lighter charcoal for fields, its gold, its silver.
    private static readonly Color Ground = Color.FromArgb(26, 30, 31), Field = Color.FromArgb(40, 45, 47),
        Accent = Color.FromArgb(184, 150, 98), Ink = Color.FromArgb(232, 228, 220);

    private static void Style(Control c)
    {
        c.ForeColor = Ink;
        c.BackColor = c is TextBox or ComboBox or Button ? Field : Ground;
        switch (c)
        {
            case TextBox t: t.BorderStyle = BorderStyle.FixedSingle; break;
            case ComboBox b: b.FlatStyle = FlatStyle.Flat; break;
            case CheckBox k: k.FlatStyle = FlatStyle.Flat; break;            case Button b:
                b.FlatStyle = FlatStyle.Flat;
                b.FlatAppearance.BorderColor = Accent;
                b.Cursor = Cursors.Hand;
                break;
        }
        foreach (Control child in c.Controls) Style(child);
    }

    private static ComboBox Choice(params string[] items)
    {
        var c = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 300 };
        c.Items.AddRange(items);
        return c;
    }

    private static TableLayoutPanel Grid()
    {
        var g = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 3, Dock = DockStyle.Fill };
        g.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 140));
        g.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 420));
        g.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        return g;
    }

    private static void Row(TableLayoutPanel g, string label, Control what, Control? beside = null)
    {
        int row = g.RowCount++;
        g.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 6, 6) }, 0, row);
        what.Margin = new Padding(3, 4, 3, 4);
        g.Controls.Add(what, 1, row);
        if (beside != null) g.Controls.Add(beside, 2, row);
    }

    private static Button Browse(string text, Action click)
    {
        var b = new Button { Text = text, AutoSize = true };
        b.Click += (_, _) => click();
        return b;
    }

    private void ChooseGame()
    {
        using var d = new OpenFileDialog { Title = "Choose the game's exe", Filter = "Game (*.exe)|*.exe|All files|*.*", CheckFileExists = true };
        if (File.Exists(_game.Text)) d.InitialDirectory = Path.GetDirectoryName(_game.Text);
        if (d.ShowDialog(this) == DialogResult.OK) _game.Text = d.FileName;
    }

    private void ChooseFolder(TextBox into)
    {
        using var d = new FolderBrowserDialog();
        if (Directory.Exists(into.Text)) d.SelectedPath = into.Text;
        if (d.ShowDialog(this) == DialogResult.OK) into.Text = d.SelectedPath;
    }

    private void Show(Settings s)
    {
        _game.Text = s.GameExe;
        _profile.SelectedIndex = Math.Max(0, Array.IndexOf(Profiles, s.Profile));
        int dlss = Array.IndexOf(DlssModes, s.Dlss);
        _dlss.SelectedIndex = dlss >= 0 ? dlss : 1;
        _frameGen.SelectedIndex = Math.Max(0, Array.IndexOf(FrameGens, s.FrameGen));
        _fps.SelectedIndex = Math.Max(0, Array.IndexOf(FpsCaps, s.Fps));
        _prebuild.Checked = s.PrebuildAtStart;
        _data.Text = s.DataFolder;
        _dlssFolder.Text = s.DlssFolder;
        _extra.Text = s.ExtraSwitches;
        _newer.Checked = s.NewerSpeedSwitches;
    }

    private void Read()
    {
        _s.GameExe = _game.Text.Trim().Trim('"');
        _s.Profile = Profiles[_profile.SelectedIndex];
        _s.Dlss = DlssModes[_dlss.SelectedIndex];
        _s.FrameGen = FrameGens[_frameGen.SelectedIndex];
        _s.Fps = FpsCaps[_fps.SelectedIndex];
        _s.PrebuildAtStart = _prebuild.Checked;
        _s.DataFolder = _data.Text;
        _s.DlssFolder = _dlssFolder.Text;
        _s.ExtraSwitches = _extra.Text;
        _s.NewerSpeedSwitches = _newer.Checked;
    }

    private bool TrySave()
    {
        try { _s.Save(); return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _status.Text = "The settings could not be saved: " + e.Message; return false; }
    }

    private void Run(Func<Settings, string, int, Start> make, string running, string ended, bool dlss = false)
    {
        Read();
        TrySave();
        try
        {
            _status.Text = "Unpacking the engine...";
            _status.Refresh();
            var start = make(_s, Engine.Unpack(), Environment.ProcessorCount);
            if (start.Errors.Count > 0) { _status.Text = string.Join("\r\n", start.Errors); return; }
            Directory.CreateDirectory(_s.Home);
            void Ended(int code) => _status.Text = code == 0 ? ended + "." : $"{ended} with an error (code {code}). Logs: {Path.Combine(_s.Home, "logs")}";
            if (!dlss || !Start.NeedsDlssFiles(_s)) { Launch(start, running, Ended); return; }
            // The engine fetches them itself (`get-dlss`): NVIDIA's own files, from NVIDIA's GitHub, once.
            Launch(Start.GetDlss(_s, start.Program), "Downloading NVIDIA's DLSS files from github.com/NVIDIA-RTX/Streamline (about 70 MB, once)...", code =>
            {
                if (code == 0 && !Start.NeedsDlssFiles(_s)) Launch(start, running, Ended);
                else _status.Text = "NVIDIA's DLSS files did not arrive. Check the connection and press Play again, or set DLSS and frame generation to Off.";
            });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _status.Text = e.Message;
        }
    }

    /// <summary>Starts the engine and calls <paramref name="exited"/> with its exit code, in the window's thread.</summary>
    private void Launch(Start start, string running, Action<int> exited)
    {
        try
        {
            var p = Process.Start(start.Info()) ?? throw new InvalidOperationException("The engine did not start.");
            _play.Enabled = _prebuildNow.Enabled = false;
            _status.Text = running;
            p.EnableRaisingEvents = true;
            p.Exited += (_, _) =>
            {
                int code = p.ExitCode;
                p.Dispose();
                if (IsDisposed) return;
                BeginInvoke(() =>
                {
                    _play.Enabled = _prebuildNow.Enabled = true;
                    exited(code);
                });
            };
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            _status.Text = e.Message;
        }
    }
}
