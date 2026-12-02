// SPDX-License-Identifier: GPL-3.0-or-later
// Phalanx Launcher. Copyright (C) 2026 the Phalanx contributors.

using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace PhalanxLauncher;

/// <summary>The launcher's window: a header with the wordmark, and one tab for each job.</summary>
public sealed class MainForm : Form
{
    private static readonly Color Navy = Color.FromArgb(11, 23, 48);
    private static readonly Color Blue = Color.FromArgb(46, 125, 255);
    private static readonly Color Good = Color.FromArgb(22, 130, 60);
    private static readonly Color Bad = Color.FromArgb(190, 40, 40);
    private static readonly Color Warn = Color.FromArgb(170, 100, 0);

    private readonly Settings _s;
    private readonly string? _screenshot;
    private readonly string? _press;
    private readonly Dictionary<string, Button> _named = new();
    private readonly Font _mono = new("Consolas", 9f);
    private readonly Font _bold;
    private readonly System.Windows.Forms.Timer _tick = new() { Interval = 2500 };
    private readonly System.Windows.Forms.Timer _saveSoon = new() { Interval = 600 };
    private readonly ToolTip _tips = new() { AutoPopDelay = 20000 };
    private bool _loading = true;
    private CancellationTokenSource? _work;
    private List<RunInfo> _runs = new();
    private List<(int Pid, string Name)> _games = new();
    private string _newestSeen = "";

    private readonly TabControl _tabs = new() { Dock = DockStyle.Fill };
    private readonly Header _header;

    // Play
    private readonly ComboBox _profile = Combo("Series S", "Series X");
    private readonly ComboBox _resolution = Combo("1440: output and scene 2560x1440", "1080 to 1440: scene 1920x1080", "4K: the stock 3840x2160 output");
    private readonly ComboBox _dlss = Combo("Off", "DLAA", "Quality", "Balanced", "Performance", "Ultra performance");
    private readonly ComboBox _frameGen = Combo("Off", "2x", "3x", "4x", "5x", "6x");
    private readonly NumericUpDown _fps = new() { Minimum = 1, Maximum = 1000, Width = 90 };
    private readonly CheckBox _preload = Check("Preload: make every shader before this start (a while; unticks itself)");
    private readonly CheckBox _rayTracing = Check("The title's own ray tracing (slow; its picture is called broken upstream)");
    private readonly CheckBox _research = Check("Research: ray tracing with the size-copy switch (VICTORY_BVH_SIZE_COPY=1)");
    private readonly CheckBox _modded = Check("Start the modded copy (VIper mods, see the Mods tab)");
    private readonly Label _newest = Wrapping();
    private readonly Label _outcome = Wrapping();
    private readonly TextBox _notes = new() { Multiline = true, ReadOnly = true, BorderStyle = BorderStyle.None, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, TabStop = false };
    private readonly TextBox _command = new() { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, WordWrap = true };
    private readonly Button _play = new() { Text = "Play", Width = 190, Height = 46, FlatStyle = FlatStyle.Flat, BackColor = Blue, ForeColor = Color.White, Margin = new Padding(8, 3, 3, 3) };
    private readonly Label _gameState = new() { AutoSize = true, Margin = new Padding(3, 16, 3, 3) };

    // Switches
    private readonly ListView _defaults = List(true, ("Switch", 250), ("Value", 300), ("Why it is set", 400));
    private readonly TextBox _value = new() { Dock = DockStyle.Fill };
    private readonly Label _why = Wrapping();
    private readonly TextBox _extras = new() { Multiline = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, WordWrap = false, AcceptsReturn = true };
    private readonly Label _extrasProblems = Wrapping();

    // Runs
    private readonly ListView _runList = List(false, ("Started", 140), ("Length", 90), ("How it ended", 380), ("Log size", 80), ("Switches added to the defaults", 500));
    private readonly TextBox _tail = new() { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, Dock = DockStyle.Fill, WordWrap = false };

    // Update
    private readonly Label _repoState = Wrapping();
    private readonly ProgressBar _progress = new() { Width = 220, Height = 18, Style = ProgressBarStyle.Blocks, Margin = new Padding(3, 8, 8, 3) };
    private readonly Label _updateStatus = new() { AutoSize = true, Margin = new Padding(3, 8, 3, 3) };
    private readonly TextBox _updateText = new() { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, Dock = DockStyle.Fill, WordWrap = false };
    private readonly Label _kept = Wrapping();
    private readonly List<Button> _workButtons = new();
    private Button _stop = null!;

    // Mods
    private readonly ListView _modList = List(true, ("Mod", 230), ("State", 60), ("Size", 80), ("Changed", 120), ("Settings file", 200), ("Note", 300));
    private readonly Label _copyState = Wrapping();
    private readonly CheckBox _modded2 = Check("Start the modded copy");
    private readonly TextBox _modText = new() { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, Dock = DockStyle.Fill, WordWrap = false };

    // Paths
    private readonly TextBox _gameExe = Field(), _repository = Field(), _victoryExe = Field(), _home = Field(), _streamline = Field(), _remoteUrl = Field(), _branch = Field(), _viperExe = Field();
    private readonly ComboBox _afterStart = Combo("keep this window open", "minimize this window", "close this window");

    private readonly ConcurrentQueue<(TextBox Box, string Line)> _lines = new();
    private readonly System.Windows.Forms.Timer _drain = new() { Interval = 120 };

    public MainForm(Settings settings, string? screenshot, int tab, string? press = null)
    {
        _s = settings;
        _screenshot = screenshot;
        _press = press;
        Text = "Phalanx Launcher";
        Font = new Font("Segoe UI", 9f);
        _bold = new Font(Font, FontStyle.Bold);
        AutoScaleDimensions = new SizeF(96f, 96f);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(1040, 720);
        MinimumSize = new Size(860, 600);
        StartPosition = FormStartPosition.CenterScreen;
        using (var icon = Resource("phalanx.ico")) Icon = new Icon(icon);

        using (var reader = new StreamReader(Resource("phalanx-wordmark.svg")))
            _header = new Header(SvgArt.Parse(reader.ReadToEnd())) { Dock = DockStyle.Top, Height = 84, BackColor = Navy };

        SuspendLayout();
        _tabs.TabPages.Add(PlayTab());
        _tabs.TabPages.Add(SwitchesTab());
        _tabs.TabPages.Add(RunsTab());
        _tabs.TabPages.Add(UpdateTab());
        _tabs.TabPages.Add(ModsTab());
        _tabs.TabPages.Add(PathsTab());
        _tabs.Padding = new Point(14, 5);
        Controls.Add(_tabs);
        Controls.Add(_header);
        ResumeLayout(true);

        foreach (var box in new[] { _command, _extras, _tail, _updateText, _modText }) box.Font = _mono;
        _play.Font = new Font(Font.FontFamily, 12f, FontStyle.Bold);
        _play.FlatAppearance.BorderSize = 0;
        _outcome.Font = _bold;
        _notes.BackColor = SystemColors.Window;

        ToControls();
        _loading = false;
        Wire();
        _tabs.SelectedIndex = Math.Clamp(tab, 0, _tabs.TabPages.Count - 1);
        RefreshAll();

        _tick.Tick += (_, _) => Watch();
        _tick.Start();
        _saveSoon.Tick += (_, _) =>
        {
            _saveSoon.Stop();
            Save();
        };
        _drain.Tick += (_, _) => Drain();
        _drain.Start();
    }

    private static Stream Resource(string name) =>
        typeof(MainForm).Assembly.GetManifestResourceStream(name) ?? throw new InvalidOperationException($"the program lacks its part {name}");

    // ---- small builders -------------------------------------------------------------------

    private static ComboBox Combo(params string[] items)
    {
        var c = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 210 };
        c.Items.AddRange(items);
        return c;
    }

    private static CheckBox Check(string text) => new() { Text = text, AutoSize = true, Margin = new Padding(3, 4, 3, 2) };

    private static Label Wrapping() => new() { AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(3, 4, 3, 4) };

    private static Label Plain(string text, bool muted = false) =>
        new() { Text = text, AutoSize = true, Margin = new Padding(3, 7, 8, 3), ForeColor = muted ? SystemColors.GrayText : SystemColors.ControlText };

    private static TextBox Field() => new() { Dock = DockStyle.Fill };

    private static ListView List(bool checks, params (string Title, int Width)[] columns)
    {
        var list = new ListView { View = View.Details, FullRowSelect = true, HideSelection = false, CheckBoxes = checks, Dock = DockStyle.Fill, MultiSelect = false, ShowItemToolTips = true };
        foreach (var (title, width) in columns) list.Columns.Add(title, width);
        return list;
    }

    private Button Push(string text, Action click, string? tip = null)
    {
        var b = new Button { Text = text, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(8, 3, 8, 3), Margin = new Padding(3, 3, 6, 3) };
        b.Click += (_, _) => click();
        if (tip is not null) _tips.SetToolTip(b, tip);
        return b;
    }

    private static TableLayoutPanel Table(int columns, params float[] percents)
    {
        var t = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = columns, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
        for (int n = 0; n < columns; n++)
            t.ColumnStyles.Add(n < percents.Length && percents[n] > 0 ? new ColumnStyle(SizeType.Percent, percents[n]) : new ColumnStyle(SizeType.AutoSize));
        return t;
    }

    private static FlowLayoutPanel Row(params Control[] controls)
    {
        var row = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, Dock = DockStyle.Fill, Margin = new Padding(0, 2, 0, 2) };
        row.Controls.AddRange(controls);
        return row;
    }

    private static GroupBox Group(string title, Control content)
    {
        var g = new GroupBox { Text = title, Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(8, 6, 8, 8) };
        g.Controls.Add(content);
        return g;
    }

    private static TabPage Page(string title, Control content)
    {
        var page = new TabPage(title) { Padding = new Padding(10), UseVisualStyleBackColor = true };
        page.Controls.Add(content);
        return page;
    }

    // ---- the tabs -------------------------------------------------------------------------

    private TabPage PlayTab()
    {
        var options = Table(3);
        void Option(string label, Control control, string hint)
        {
            options.Controls.Add(Plain(label));
            options.Controls.Add(control);
            var note = Plain(hint, muted: true);
            note.MaximumSize = new Size(225, 0);
            options.Controls.Add(note);
        }
        Option("Console profile", _profile, "Series S: 1280x720 inside, faster and softer.");
        Option("Picture (Series X)", _resolution, "Only with the Series X profile.");
        Option("DLSS", _dlss, "In place of the title's upscaling. Needs NVIDIA's files.");
        Option("Frame generation", _frameGen, "Frames shown for each one rendered. An RTX 40 card does 2x. Takes 1.5 to 2 GB of the card.");
        Option("Frame cap", _fps, "1000: no cap. 30: the title's own rate.");
        foreach (var box in new[] { _preload, _rayTracing, _research, _modded })
        {
            options.Controls.Add(box);
            options.SetColumnSpan(box, 3);
        }

        var newest = Table(1, 100);
        newest.Controls.Add(_outcome);
        newest.Controls.Add(_newest);
        newest.Controls.Add(Row(Push("All runs", () => _tabs.SelectedIndex = 2), Push("Open the log folder", () => Open(_s.LogsDir))));

        var notes = new GroupBox { Text = "Before this start", Dock = DockStyle.Fill, Padding = new Padding(10, 6, 6, 8) };
        notes.Controls.Add(_notes);

        var right = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2 };
        right.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        right.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        right.Controls.Add(Group("Newest run", newest));
        right.Controls.Add(notes);

        var top = Table(2, 58, 42);
        top.Controls.Add(Group("This start", options));
        top.Controls.Add(right);

        var bottom = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, AutoSize = true };
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bottom.Controls.Add(_gameState);
        var copy = Push("Copy the command", () =>
        {
            Clipboard.SetText(_command.Text);
        }, "The start as PowerShell lines, to paste into a terminal.");
        copy.Margin = new Padding(3, 12, 3, 3);
        bottom.Controls.Add(copy);
        bottom.Controls.Add(_play);

        var all = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4 };
        all.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        all.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        all.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        all.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        all.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        all.Controls.Add(top);
        all.Controls.Add(Plain("What Play runs (the same start as lines for PowerShell):"));
        all.Controls.Add(_command);
        all.Controls.Add(bottom);
        return Page("Play", all);
    }

    private TabPage SwitchesTab()
    {
        var edit = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, AutoSize = true };
        edit.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        edit.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        edit.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        edit.Controls.Add(Plain("Value of the chosen switch"));
        edit.Controls.Add(_value);
        edit.Controls.Add(Push("Back to the launcher's own list", () =>
        {
            _s.Defaults = Settings.BuiltInDefaults();
            FillDefaults();
            Changed();
        }, "Every default switched on again, with the value play-nvidia-test.ps1 sets."));

        var all = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 7 };
        all.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        all.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        all.RowStyles.Add(new RowStyle(SizeType.Percent, 45));
        all.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        all.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        all.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        all.RowStyles.Add(new RowStyle(SizeType.Percent, 55));
        all.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        all.Controls.Add(Plain("Set at every start as --set NAME=VALUE, after the choices of the Play tab. Untick one to leave it out."));
        all.Controls.Add(_defaults);
        all.Controls.Add(edit);
        all.Controls.Add(_why);
        all.Controls.Add(Plain("Extra switches, one NAME=VALUE on a line (a line that begins with # is left out). A name given here wins over a default of the same name."));
        all.Controls.Add(_extras);
        all.Controls.Add(_extrasProblems);
        _extrasProblems.ForeColor = Bad;
        return Page("Switches", all);
    }

    private TabPage RunsTab()
    {
        var all = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4 };
        all.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        all.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        all.RowStyles.Add(new RowStyle(SizeType.Percent, 42));
        all.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        all.RowStyles.Add(new RowStyle(SizeType.Percent, 58));
        all.Controls.Add(Row(
            Push("Read again", () => RefreshRuns(force: true)),
            Push("Open this log", () =>
            {
                if (ChosenRun() is { } run) Open(run.File);
            }, "In the program Windows opens .log files with. The logs are large."),
            Push("Open the log folder", () => Open(_s.LogsDir)),
            Push("Use this run's switches", UseRunSwitches, "Puts the switches this run added to the defaults into the Extra switches list.")));
        all.Controls.Add(_runList);
        all.Controls.Add(Plain("The end of the chosen log:"));
        all.Controls.Add(_tail);
        return Page("Runs", all);
    }

    private TabPage UpdateTab()
    {
        _stop = Push("Stop", () => _work?.Cancel());
        _stop.Enabled = false;
        var buttons = Row(
            Work("read", Push("Read the repository", () => Do(_updateText, async (u, c) =>
            {
                ShowState(await u.ReadState(c));
            }), "Branch, commit and whether there are uncommitted changes. Reads only.")),
            Work("check", Push("Check for updates", () => Do(_updateText, async (u, c) =>
            {
                await u.Check(c);
            }), "Asks the Phalanx branch for its newest commit and compares. Changes nothing.")),
            Work("update", Push("Update and rebuild", () => Do(_updateText, async (u, c) =>
            {
                await u.Run(pull: true, dryRun: false, c);
            }), "Takes the Phalanx branch (only when that needs no merge), renames the exe in use, and builds victory.exe again.")),
            Work("rebuild", Push("Rebuild only", () => Do(_updateText, async (u, c) =>
            {
                await u.Run(pull: false, dryRun: false, c);
            }), "Renames the exe in use and builds victory.exe again from the source as it is.")),
            Work("try", Push("Try it (changes nothing)", () => Do(_updateText, async (u, c) =>
            {
                await u.Run(pull: true, dryRun: true, c);
            }), "Says every step an update would take, and takes none.")),
            _stop);

        var all = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5 };
        all.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        all.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        all.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        all.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        all.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        all.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        all.Controls.Add(_repoState);
        all.Controls.Add(buttons);
        all.Controls.Add(Row(_progress, _updateStatus));
        all.Controls.Add(_updateText);
        all.Controls.Add(Row(_kept, Push("Open the exe's folder", () => Open(Path.GetDirectoryName(_s.VictoryExePath) ?? ""))));
        _kept.Dock = DockStyle.None;
        _kept.Margin = new Padding(3, 8, 8, 3);
        return Page("Update", all);
    }

    private TabPage ModsTab()
    {
        var all = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 6 };
        all.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        all.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        all.RowStyles.Add(new RowStyle(SizeType.Percent, 55));
        all.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        all.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        all.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        all.RowStyles.Add(new RowStyle(SizeType.Percent, 45));
        var intro = Wrapping();
        intro.Text = "These are VIper mods: the DLLs in the game's mods folder. VIper links the ones switched on into a copy of the game's executable (the file ending in .viper; the game's own file is never changed), and Phalanx's victory.exe starts that copy when \"Start the modded copy\" is ticked. Untick a mod to switch it off (its file becomes .dll.disabled, as in VIper's own launcher), then link again.";
        all.Controls.Add(intro);
        all.Controls.Add(_modList);
        all.Controls.Add(Row(
            Push("Add a mod...", AddMod, "Copies a mod's DLL into the mods folder, with the .toml and .ui.html beside it."),
            Push("Edit its settings", EditModSettings, "Opens the chosen mod's .toml in Notepad."),
            Push("Open its log", () =>
            {
                if (ChosenMod()?.Log is { } log) Open(log);
            }),
            Push("Open the mods folder", () => Open(Mods.Folder(_s))),
            Push("Read again", RefreshMods)));
        all.Controls.Add(_copyState);
        all.Controls.Add(Row(
            Work("link", Push("Link the mods (runs viper patch)", () => Do(_modText, async (_, c) =>
            {
                if (await Mods.Link(_s, line => Say(_modText, line), c)) Save();
            }), "Runs VIper's own link step: viper.exe patch <game>. It makes the .viper copy again and starts nothing.")),
            _modded2));
        all.Controls.Add(_modText);
        return Page("Mods", all);
    }

    private TabPage PathsTab()
    {
        var grid = new TableLayoutPanel { Dock = DockStyle.Top, ColumnCount = 3, AutoSize = true };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        void Line(string label, Control field, Control? button, string? hint = null)
        {
            grid.Controls.Add(Plain(label));
            grid.Controls.Add(field);
            grid.Controls.Add(button ?? new Label { AutoSize = true });
            if (hint is not null)
            {
                grid.Controls.Add(new Label { AutoSize = true });
                var h = Plain(hint, muted: true);
                h.Margin = new Padding(3, 0, 3, 8);
                grid.Controls.Add(h);
                grid.Controls.Add(new Label { AutoSize = true });
            }
        }
        Line("The game's executable", _gameExe, Push("Browse...", () => PickFile(_gameExe, "The game's executable|*.exe")));
        Line("Phalanx repository", _repository, Push("Browse...", () => PickFolder(_repository)), "The local copy of the source: updates are pulled into it and victory.exe is built in it.");
        Line("victory.exe", _victoryExe, Push("Browse...", () => PickFile(_victoryExe, "victory.exe|*.exe")), "Empty: target\\release\\victory.exe in the repository.");
        Line("Home folder", _home, Push("Browse...", () => PickFolder(_home)), "VICTORY_HOME: this build's own cache, settings, saves and logs.");
        Line("NVIDIA Streamline folder", _streamline, Push("Browse...", () => PickFolder(_streamline)), "VICTORY_STREAMLINE_DIR: NVIDIA's DLSS files.");
        Line("Update from", _remoteUrl, null);
        Line("Branch", _branch, null);
        Line("VIper's program", _viperExe, Push("Browse...", () => PickFile(_viperExe, "viper.exe|*.exe")), "viper.exe, for the Mods tab's link step only. The launcher never starts the game through it.");
        Line("After the game starts", _afterStart, null);
        _afterStart.Width = 220;
        _afterStart.Dock = DockStyle.Left;

        var about = Wrapping();
        about.Dock = DockStyle.Bottom;
        about.ForeColor = SystemColors.GrayText;
        about.Text = $"Phalanx Launcher {Application.ProductVersion.Split('+')[0]}. Free software under the GNU General Public License, version 3 or later, without any warranty (phalanx-launcher --license).\r\nSettings are kept in {_s.FilePath}";

        var panel = new Panel { Dock = DockStyle.Fill };
        panel.Controls.Add(grid);
        panel.Controls.Add(about);
        return Page("Paths", panel);
    }

    private Button Work(string name, Button b)
    {
        _workButtons.Add(b);
        _named[name] = b;
        return b;
    }

    // ---- settings to controls and back ----------------------------------------------------

    private void ToControls()
    {
        _profile.SelectedIndex = Array.IndexOf(Settings.Profiles, _s.Profile);
        _resolution.SelectedIndex = Array.IndexOf(Settings.Resolutions, _s.Resolution);
        _dlss.SelectedIndex = Array.IndexOf(Settings.DlssModes, _s.Dlss);
        _frameGen.SelectedIndex = Array.IndexOf(Settings.FrameGens, _s.FrameGen);
        _fps.Value = _s.Fps;
        _rayTracing.Checked = _s.RayTracing;
        _research.Checked = _s.Research;
        _modded.Checked = _modded2.Checked = _s.Modded;
        _extras.Text = _s.ExtraSwitches.Replace("\r\n", "\n").Replace("\n", "\r\n");
        _gameExe.Text = _s.GameExe;
        _repository.Text = _s.Repository;
        _victoryExe.Text = _s.VictoryExe;
        _home.Text = _s.Home;
        _streamline.Text = _s.StreamlineDir;
        _remoteUrl.Text = _s.RemoteUrl;
        _branch.Text = _s.Branch;
        _viperExe.Text = _s.ViperExe;
        _afterStart.SelectedIndex = _s.AfterStart switch { "minimize" => 1, "close" => 2, _ => 0 };
        FillDefaults();
    }

    private void FillDefaults()
    {
        bool was = _loading;
        _loading = true;
        _defaults.Items.Clear();
        foreach (var d in _s.Defaults)
        {
            var item = new ListViewItem(new[] { d.Name, d.Value, d.Why }) { Checked = d.On, Tag = d, ToolTipText = d.Why };
            _defaults.Items.Add(item);
        }
        _value.Text = "";
        _why.Text = "Choose a switch to read why it is set and to change its value.";
        _loading = was;
    }

    private void FromControls()
    {
        _s.Profile = Settings.Profiles[Math.Max(0, _profile.SelectedIndex)];
        _s.Resolution = Settings.Resolutions[Math.Max(0, _resolution.SelectedIndex)];
        _s.Dlss = Settings.DlssModes[Math.Max(0, _dlss.SelectedIndex)];
        _s.FrameGen = Settings.FrameGens[Math.Max(0, _frameGen.SelectedIndex)];
        _s.Fps = (int)_fps.Value;
        _s.RayTracing = _rayTracing.Checked;
        _s.Research = _research.Checked;
        _s.Modded = _modded.Checked;
        _s.ExtraSwitches = _extras.Text;
        _s.GameExe = _gameExe.Text.Trim().Trim('"');
        _s.Repository = _repository.Text.Trim().Trim('"');
        _s.VictoryExe = _victoryExe.Text.Trim().Trim('"');
        _s.Home = _home.Text.Trim().Trim('"');
        _s.StreamlineDir = _streamline.Text.Trim().Trim('"');
        _s.RemoteUrl = _remoteUrl.Text.Trim();
        _s.Branch = _branch.Text.Trim();
        _s.ViperExe = _viperExe.Text.Trim().Trim('"');
        _s.AfterStart = _afterStart.SelectedIndex switch { 1 => "minimize", 2 => "close", _ => "stay" };
        foreach (ListViewItem item in _defaults.Items)
            if (item.Tag is DefaultSwitch d)
                d.On = item.Checked;
    }

    private void Wire()
    {
        void On(Control c)
        {
            switch (c)
            {
                case ComboBox combo: combo.SelectedIndexChanged += (_, _) => Changed(); break;
                case CheckBox box: box.CheckedChanged += (_, _) => Changed(); break;
                case NumericUpDown number: number.ValueChanged += (_, _) => Changed(); break;
                case TextBox text: text.TextChanged += (_, _) => Changed(); break;
            }
        }
        foreach (var c in new Control[] { _profile, _resolution, _dlss, _frameGen, _fps, _preload, _rayTracing, _research, _extras,
                     _gameExe, _repository, _victoryExe, _home, _streamline, _remoteUrl, _branch, _viperExe, _afterStart })
            On(c);

        // The two "modded copy" boxes are one setting.
        _modded.CheckedChanged += (_, _) =>
        {
            if (_modded2.Checked != _modded.Checked) _modded2.Checked = _modded.Checked;
            Changed();
        };
        _modded2.CheckedChanged += (_, _) =>
        {
            if (_modded.Checked != _modded2.Checked) _modded.Checked = _modded2.Checked;
        };

        _defaults.ItemChecked += (_, _) => Changed();
        _defaults.SelectedIndexChanged += (_, _) =>
        {
            if (_defaults.SelectedItems.Count == 0) return;
            var d = (DefaultSwitch)_defaults.SelectedItems[0].Tag!;
            bool was = _loading;
            _loading = true;
            _value.Text = d.Value;
            _loading = was;
            _why.Text = $"{d.Name}: {d.Why}";
        };
        _value.TextChanged += (_, _) =>
        {
            if (_loading || _defaults.SelectedItems.Count == 0) return;
            var item = _defaults.SelectedItems[0];
            ((DefaultSwitch)item.Tag!).Value = _value.Text.Trim();
            item.SubItems[1].Text = _value.Text.Trim();
            Changed();
        };

        _play.Click += (_, _) => Play();
        _runList.SelectedIndexChanged += (_, _) => _tail.Text = ChosenRun() is { } run ? RunLog.LastLines(run.File) : "";
        _modList.ItemChecked += (_, e) => SwitchMod(e.Item);
        _tabs.SelectedIndexChanged += (_, _) =>
        {
            if (_tabs.SelectedIndex == 2) RefreshRuns(force: false);
            if (_tabs.SelectedIndex == 4) RefreshMods();
            if (_tabs.SelectedIndex == 3) RefreshKept();
        };
        foreach (var list in new[] { _defaults, _runList, _modList })
        {
            list.Resize += (_, _) => StretchLastColumn(list);
            StretchLastColumn(list);
        }
        Shown += async (_, _) =>
        {
            if (_screenshot is null) return;
            await Task.Delay(900);
            // For tests (with --screenshot only): press a button of the Update or Mods tab by
            // its name and wait for its work to end.
            if (_press is not null && _named.TryGetValue(_press, out var button))
            {
                button.PerformClick();
                while (_work is not null) await Task.Delay(200);
                await Task.Delay(500);
            }
            TakePicture(_screenshot);
            Close();
        };
        FormClosing += (_, _) =>
        {
            _work?.Cancel();
            Save();
        };
    }

    private static void StretchLastColumn(ListView list)
    {
        if (list.Columns.Count == 0) return;
        int others = 0;
        for (int n = 0; n < list.Columns.Count - 1; n++) others += list.Columns[n].Width;
        list.Columns[^1].Width = Math.Max(120, list.ClientSize.Width - others - 4);
    }

    private void Changed()
    {
        if (_loading) return;
        FromControls();
        _saveSoon.Stop();
        _saveSoon.Start();
        RefreshCommand();
    }

    private void Save()
    {
        try
        {
            _s.Save();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _gameState.Text = "The settings could not be saved: " + e.Message;
        }
    }

    // ---- what the window shows ------------------------------------------------------------

    private void RefreshAll()
    {
        Watch();
        RefreshCommand();
        RefreshRuns(force: true);
        RefreshMods();
        RefreshKept();
        _repoState.Text = $"Repository: {_s.Repository}\r\nUpdates come from {_s.RemoteUrl}, branch {_s.Branch}. Press \"Read the repository\" to see its branch and state: git is only run when you press a button here.";
    }

    private void RefreshCommand()
    {
        var command = PlayCommand.Build(_s, _preload.Checked);
        _command.Text = command.AsPowerShell();
        _resolution.Enabled = _s.Profile == "series-x";
        _research.Enabled = true;

        var lines = new List<string>();
        lines.AddRange(command.Errors.Select(e => "Stops the start: " + e));
        lines.AddRange(command.Notes.Select(n => "Note: " + char.ToUpperInvariant(n[0]) + n[1..]));
        string menu = Path.Combine(_s.Home, "victory-settings.txt");
        if (File.Exists(menu))
        {
            try
            {
                var saved = File.ReadLines(menu).Select(l => l.Trim())
                    .Where(l => l.StartsWith("VICTORY_MENU_", StringComparison.OrdinalIgnoreCase) && l.Contains('='))
                    .Select(l => l["VICTORY_MENU_".Length..]).Take(8).ToList();
                if (saved.Count > 0)
                    lines.Add($"Note: the F1 menu has saved settings ({string.Join(", ", saved)}). Saved values win over the choices made here.");
            }
            catch (IOException)
            {
            }
        }
        if (lines.Count == 0) lines.Add("Nothing stands in the way of this start.");
        _notes.Text = string.Join("\r\n\r\n", lines);
        _notes.ForeColor = command.Errors.Count > 0 ? Bad : command.Notes.Count > 0 ? Warn : Good;

        var (_, problems) = _s.Extras();
        _extrasProblems.Text = string.Join("\r\n", problems);
        UpdatePlayButton();
    }

    /// <summary>Every few seconds: whether the game runs, and whether a new log appeared.</summary>
    private void Watch()
    {
        _games = Proc.RunningGames();
        var exe = new FileInfo(_s.VictoryExePath);
        _header.Line1 = exe.Exists
            ? $"victory.exe  built {exe.LastWriteTime:d MMM yyyy HH:mm}  ({exe.Length / 1e6:F1} MB)"
            : "victory.exe is not built yet";
        _header.Line2 = _games.Count == 0
            ? "The game is not running"
            : $"The game is running ({string.Join(", ", _games.Select(g => $"{g.Name}.exe, process {g.Pid}"))})";
        _header.Invalidate();
        _gameState.Text = _games.Count == 0 ? "" : "The game is running: close it before another start or a build.";
        UpdatePlayButton();
        RefreshRuns(force: false);
    }

    private void UpdatePlayButton()
    {
        bool busy = _work is not null;
        _play.Enabled = _games.Count == 0 && !busy;
        _play.BackColor = _play.Enabled ? Blue : Color.FromArgb(150, 160, 175);
        _play.Text = _games.Count > 0 ? "Running" : busy ? "Busy" : "Play";
    }

    private void RefreshRuns(bool force)
    {
        // The newest log's name and size say whether anything changed, without reading the logs.
        string seen = "";
        try
        {
            if (Directory.Exists(_s.LogsDir))
            {
                var newest = new DirectoryInfo(_s.LogsDir).GetFiles(RunLog.Prefix + "*.log").OrderByDescending(f => f.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
                if (newest is not null) seen = $"{newest.Name}|{newest.Length}|{_games.Count}";
            }
        }
        catch (IOException)
        {
        }
        if (!force && seen == _newestSeen) return;
        _newestSeen = seen;
        _runs = RunLog.Scan(_s.LogsDir);

        string? chosen = ChosenRun()?.File;
        _runList.BeginUpdate();
        _runList.Items.Clear();
        foreach (var run in _runs)
        {
            var item = new ListViewItem(new[]
            {
                run.StartedUtc.ToLocalTime().ToString("d MMM HH:mm:ss"), RunLog.Describe(run.Length), run.Outcome, $"{run.Size / 1e6:F1} MB",
                string.Join("  ", ExtrasOf(run)),
            })
            {
                Tag = run, ToolTipText = run.Name, ForeColor = Tone(run.End), Selected = run.File == chosen,
            };
            _runList.Items.Add(item);
        }
        _runList.EndUpdate();
        if (_runList.SelectedItems.Count == 0 && _runList.Items.Count > 0) _runList.Items[0].Selected = true;

        if (_runs.Count == 0)
        {
            _outcome.Text = "No run yet";
            _outcome.ForeColor = SystemColors.GrayText;
            _newest.Text = $"No log in {_s.LogsDir}";
            return;
        }
        var last = _runs[0];
        _outcome.Text = char.ToUpperInvariant(last.Outcome[0]) + last.Outcome[1..];
        _outcome.ForeColor = Tone(last.End);
        _newest.Text = $"Started {last.StartedUtc.ToLocalTime():d MMM HH:mm:ss}{(last.Length is null ? "" : ", went on for " + RunLog.Describe(last.Length))}.\r\n{last.Name}  ({last.Size / 1e6:F1} MB)";
    }

    private static Color Tone(RunEnd end) => end switch
    {
        RunEnd.ClosedNormally or RunEnd.Restarted => Good,
        RunEnd.Running => Color.FromArgb(20, 90, 200),
        RunEnd.DeviceLost or RunEnd.Panicked => Bad,
        _ => Warn,
    };

    /// <summary>The switches a run was given beyond the launcher's default list.</summary>
    private List<string> ExtrasOf(RunInfo run) =>
        run.Switches.Where(sw => !_s.Defaults.Any(d => sw.StartsWith(d.Name + "=", StringComparison.OrdinalIgnoreCase))).ToList();

    private RunInfo? ChosenRun() => _runList.SelectedItems.Count > 0 ? _runList.SelectedItems[0].Tag as RunInfo : null;

    private void UseRunSwitches()
    {
        if (ChosenRun() is not { } run) return;
        _extras.Text = string.Join("\r\n", ExtrasOf(run)) + "\r\n";
        _tabs.SelectedIndex = 1;
    }

    private void RefreshKept()
    {
        var kept = Updater.KeptExes(_s);
        _kept.Text = kept.Count == 0
            ? "No older exe is kept beside victory.exe."
            : $"{kept.Count} older exes are kept beside victory.exe; the newest: {kept[0].Name}.";
    }

    private void ShowState(Updater.RepoState state)
    {
        string text = !state.Usable
            ? state.Problem
            : $"Repository: {_s.Repository}\r\n"
              + $"Branch {(state.Detached ? "(none)" : state.Branch)} at {state.ShortHead}. "
              + (state.InProgress is not null ? $"{char.ToUpperInvariant(state.InProgress[0]) + state.InProgress[1..]} is in progress: an update will not pull. " : "")
              + (state.Changed.Count > 0 ? $"{state.Changed.Count} files have uncommitted changes: an update will not pull. " : "No uncommitted changes. ")
              + $"\r\nUpdates come from {(state.Remote is null ? _s.RemoteUrl : $"the remote \"{state.Remote}\" ({_s.RemoteUrl})")}, branch {_s.Branch}.";
        BeginInvoke(() =>
        {
            _repoState.Text = text;
            _repoState.ForeColor = !state.Usable || !state.Clean ? Warn : SystemColors.ControlText;
        });
    }

    // ---- mods -----------------------------------------------------------------------------

    private void RefreshMods()
    {
        bool was = _loading;
        _loading = true;
        string? chosen = ChosenMod()?.Stem;
        _modList.BeginUpdate();
        _modList.Items.Clear();
        foreach (var mod in Mods.Scan(_s))
        {
            _modList.Items.Add(new ListViewItem(new[]
            {
                mod.Stem, mod.On ? "on" : "off", $"{mod.Size / 1024:N0} KB", mod.ModifiedUtc.ToLocalTime().ToString("d MMM HH:mm"),
                mod.Settings is null ? "none" : Path.GetFileName(mod.Settings), mod.Note,
            })
            {
                Tag = mod, Checked = mod.On, ForeColor = mod.On ? SystemColors.WindowText : SystemColors.GrayText, Selected = mod.Stem == chosen,
            });
        }
        _modList.EndUpdate();
        _loading = was;

        var (state, text) = Mods.Copy(_s);
        if (_modList.Items.Count == 0 && !Directory.Exists(Mods.Folder(_s))) text = $"There is no mods folder yet ({Mods.Folder(_s)}). " + text;
        _copyState.Text = text;
        _copyState.ForeColor = state switch { Mods.CopyState.Current => Good, Mods.CopyState.Stale or Mods.CopyState.Missing => Warn, _ => SystemColors.ControlText };
    }

    private ModEntry? ChosenMod() => _modList.SelectedItems.Count > 0 ? _modList.SelectedItems[0].Tag as ModEntry : null;

    private void SwitchMod(ListViewItem item)
    {
        if (_loading || item.Tag is not ModEntry mod || mod.On == item.Checked) return;
        if (_games.Count > 0)
        {
            MessageBox.Show(this, "The game is running. Switch mods once it is closed.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        else if (Mods.Switch(mod, item.Checked) is { } problem)
        {
            MessageBox.Show(this, problem, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        BeginInvoke(RefreshMods);
        BeginInvoke(RefreshCommand);
    }

    private void AddMod()
    {
        using var pick = new OpenFileDialog { Filter = "VIper mod|*.dll", Title = "A VIper mod's DLL" };
        string dist = Path.Combine(Settings.FindRoot(), "third-party", "viper", "dist");
        if (Directory.Exists(dist)) pick.InitialDirectory = dist;
        if (pick.ShowDialog(this) != DialogResult.OK) return;
        string? problem = Mods.Add(_s, pick.FileName, replace: false);
        if (problem is not null && problem.EndsWith("already in the mods folder.", StringComparison.Ordinal)
            && MessageBox.Show(this, problem + "\r\n\r\nReplace it?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
            problem = Mods.Add(_s, pick.FileName, replace: true);
        else if (problem is not null)
            MessageBox.Show(this, problem, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        RefreshMods();
    }

    private void EditModSettings()
    {
        if (ChosenMod() is not { } mod) return;
        string toml = mod.Settings ?? Path.Combine(Mods.Folder(_s), mod.Stem + ".toml");
        if (!File.Exists(toml))
        {
            if (MessageBox.Show(this, $"{mod.Stem} has no settings file yet. Make an empty {Path.GetFileName(toml)}?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            File.WriteAllText(toml, "");
        }
        try
        {
            Process.Start(new ProcessStartInfo("notepad.exe") { ArgumentList = { toml }, UseShellExecute = false })?.Dispose();
        }
        catch (Win32Exception e)
        {
            MessageBox.Show(this, e.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    // ---- work in the background (git, cargo, VIper's link step) ---------------------------

    private async void Do(TextBox output, Func<Updater, CancellationToken, Task> work)
    {
        if (_work is not null) return;
        FromControls();
        _work = new CancellationTokenSource();
        SetBusy(true);
        Say(output, $"---- {DateTime.Now:HH:mm:ss} ----");
        var updater = new Updater(_s, line => Say(output, line), text => BeginInvoke(() => _updateStatus.Text = text));
        try
        {
            var token = _work.Token;
            await Task.Run(() => work(updater, token));
        }
        catch (OperationCanceledException)
        {
            Say(output, "Stopped.");
        }
        catch (Exception e)
        {
            Say(output, "Went wrong: " + e.Message);
        }
        finally
        {
            _work.Dispose();
            _work = null;
            SetBusy(false);
            Watch();
            RefreshCommand();
            RefreshKept();
            RefreshMods();
        }
    }

    private void SetBusy(bool busy)
    {
        foreach (var b in _workButtons) b.Enabled = !busy;
        _stop.Enabled = busy;
        _progress.Style = busy ? ProgressBarStyle.Marquee : ProgressBarStyle.Blocks;
        _progress.MarqueeAnimationSpeed = busy ? 30 : 0;
        if (!busy && _updateStatus.Text.EndsWith("...", StringComparison.Ordinal)) _updateStatus.Text = "";
        UpdatePlayButton();
    }

    /// <summary>A line for one of the output boxes, from any thread.</summary>
    private void Say(TextBox box, string line) => _lines.Enqueue((box, line));

    private void Drain()
    {
        if (_lines.IsEmpty) return;
        var parts = new Dictionary<TextBox, System.Text.StringBuilder>();
        while (_lines.TryDequeue(out var entry))
        {
            if (!parts.TryGetValue(entry.Box, out var text)) parts[entry.Box] = text = new System.Text.StringBuilder();
            text.Append(entry.Line).Append("\r\n");
        }
        foreach (var (box, text) in parts)
        {
            if (box.TextLength > 600_000) box.Text = box.Text[^300_000..];
            box.AppendText(text.ToString());
        }
    }

    // ---- the start ------------------------------------------------------------------------

    private void Play()
    {
        FromControls();
        var command = PlayCommand.Build(_s, _preload.Checked);
        if (command.Errors.Count > 0)
        {
            MessageBox.Show(this, "The game was not started:\r\n\r\n" + string.Join("\r\n", command.Errors), Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        _games = Proc.RunningGames();
        if (_games.Count > 0 || _work is not null)
        {
            UpdatePlayButton();
            return;
        }
        if (Program.NoLaunch)
        {
            MessageBox.Show(this, "Started with --no-launch, so nothing was started. Play would run:\r\n\r\n" + command.AsPowerShell(), Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        try
        {
            Process.Start(command.StartInfo())?.Dispose();
        }
        catch (Win32Exception e)
        {
            MessageBox.Show(this, $"victory.exe could not be started: {e.Message}", Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }
        _preload.Checked = false;
        Save();
        if (_s.AfterStart == "close") Close();
        else if (_s.AfterStart == "minimize") WindowState = FormWindowState.Minimized;
        else Watch();
    }

    // ---- odds and ends --------------------------------------------------------------------

    private void Open(string path)
    {
        if (!File.Exists(path) && !Directory.Exists(path))
        {
            MessageBox.Show(this, $"Not there: {path}", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();
        }
        catch (Win32Exception e)
        {
            MessageBox.Show(this, e.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void PickFile(TextBox field, string filter)
    {
        using var pick = new OpenFileDialog { Filter = filter + "|All files|*.*", CheckFileExists = true };
        try
        {
            if (Path.GetDirectoryName(field.Text) is { Length: > 0 } dir && Directory.Exists(dir)) pick.InitialDirectory = dir;
        }
        catch (ArgumentException)
        {
        }
        if (pick.ShowDialog(this) == DialogResult.OK) field.Text = pick.FileName;
    }

    private void PickFolder(TextBox field)
    {
        using var pick = new FolderBrowserDialog { UseDescriptionForTitle = true };
        if (Directory.Exists(field.Text)) pick.SelectedPath = field.Text;
        if (pick.ShowDialog(this) == DialogResult.OK) field.Text = pick.SelectedPath;
    }

    [DllImport("user32.dll")]
    private static extern bool PrintWindow(IntPtr window, IntPtr deviceContext, uint flags);

    /// <summary>A picture of this window as it is drawn, for the notes (--screenshot).</summary>
    private void TakePicture(string file)
    {
        Drain();
        Refresh();
        using var picture = new Bitmap(Width, Height);
        using (var g = Graphics.FromImage(picture))
        {
            IntPtr dc = g.GetHdc();
            bool drawn = PrintWindow(Handle, dc, 2);
            g.ReleaseHdc(dc);
            if (!drawn) DrawToBitmap(picture, new Rectangle(Point.Empty, Size));
        }
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
        picture.Save(file, System.Drawing.Imaging.ImageFormat.Png);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _tick.Dispose();
            _saveSoon.Dispose();
            _drain.Dispose();
            _tips.Dispose();
            _mono.Dispose();
            _bold.Dispose();
        }
        base.Dispose(disposing);
    }

    /// <summary>The band at the top: the wordmark at the left, two lines of state at the right.</summary>
    private sealed class Header : Panel
    {
        private readonly SvgArt _wordmark;
        public string Line1 = "", Line2 = "";

        public Header(SvgArt wordmark)
        {
            _wordmark = wordmark;
            DoubleBuffered = true;
            ResizeRedraw = true;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            int pad = Height / 7;
            float height = Height - 2 * pad;
            float width = height * _wordmark.ViewBox.Width / _wordmark.ViewBox.Height;
            _wordmark.Draw(e.Graphics, new RectangleF(pad, pad, width, height));

            using var small = new Font(Font.FontFamily, 9f);
            var right = new Rectangle((int)(pad + width), 0, Width - (int)(pad + width) - 2 * pad, Height);
            var flags = TextFormatFlags.Right | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
            int line = TextRenderer.MeasureText(e.Graphics, "Xg", small).Height;
            int top = (Height - 2 * line - 4) / 2;
            TextRenderer.DrawText(e.Graphics, Line1, small, new Rectangle(right.X, top, right.Width, line), Color.FromArgb(200, 214, 240), flags);
            TextRenderer.DrawText(e.Graphics, Line2, small, new Rectangle(right.X, top + line + 4, right.Width, line),
                Line2.Contains("is running", StringComparison.Ordinal) ? Color.FromArgb(120, 220, 150) : Color.FromArgb(140, 158, 190), flags);
        }
    }
}
