using DuneLauncher.Core;
using MenuItem = DuneLauncher.Core.MenuItem;

namespace DuneLauncher;

sealed class MainForm : Form
{
    static readonly Color Back = Color.FromArgb(28, 28, 32);
    static readonly Color Panel2 = Color.FromArgb(40, 40, 46);
    static readonly Color ButtonBack = Color.FromArgb(58, 58, 68);
    static readonly Color Accent = Color.FromArgb(196, 140, 52);
    static readonly Color Fore = Color.FromArgb(232, 232, 236);
    static readonly Color Dim = Color.FromArgb(160, 160, 170);
    static readonly Color Bad = Color.FromArgb(232, 112, 100);

    readonly LoaderPaths paths;
    readonly LoaderState state;
    string? gameDir;
    CatalogResult catalog = new() { Mods = Array.Empty<ModInfo>(), Order = Array.Empty<ModInfo>() };
    bool running;
    MenuChannel? channel;
    Installer? installer;
    List<string> sessionFolders = new();
    DateTime sessionStart;
    readonly Dictionary<string, System.Windows.Forms.Button> toggles = new();
    int analyzing;

    readonly Label lblGame = new() { AutoSize = true, ForeColor = Fore };
    readonly Label lblUe4ss = new() { AutoSize = true, ForeColor = Dim };
    readonly Label lblStatus = new() { AutoSize = true, ForeColor = Fore };
    readonly DataGridView grid = new();
    readonly System.Windows.Forms.Button btnBrowse = new() { Text = "Browse" };
    readonly System.Windows.Forms.Button btnOpen = new() { Text = "Open Mods folder" };
    readonly System.Windows.Forms.Button btnRefresh = new() { Text = "Refresh" };
    readonly System.Windows.Forms.Button btnLaunch = new() { Text = "Launch" };
    readonly System.Windows.Forms.Button btnClean = new() { Text = "Clean up" };
    readonly System.Windows.Forms.Button btnRestore = new() { Text = "Restore a save" };
    readonly FlowLayoutPanel menuPanel = new() { Dock = DockStyle.Fill, AutoScroll = true, WrapContents = false, FlowDirection = FlowDirection.TopDown };
    readonly ListBox results = new() { Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, IntegralHeight = false };
    readonly TextBox findings = new() { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.None };
    readonly TableLayoutPanel sessionPanel = new() { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 2, Visible = false };
    readonly System.Windows.Forms.Timer doctorTimer = new() { Interval = 2000 };
    readonly ContextMenuStrip restoreMenu = new();

    public MainForm(LoaderPaths paths)
    {
        this.paths = paths;
        state = LoaderState.Load(paths.StateFile);
        Text = Branding.ProductName + (paths.IsDev ? " (dev)" : "");
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96F, 96F);
        Font = new Font("Segoe UI", 9.5F);
        BackColor = Back;
        ForeColor = Fore;
        MinimumSize = new Size(760, 560);
        Size = new Size(980, 720);
        StartPosition = FormStartPosition.CenterScreen;

        BuildLayout();
        WireEvents();
        RestoreWindow();

        gameDir = state.GameDir is { } g && Installer.IsGameDir(g) ? g : Installer.FindGame();
        ShowGame();
        Reload();
    }

    void BuildLayout()
    {
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, Padding = new Padding(12) };
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 55));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 45));

        var header = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 3, RowCount = 2 };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var gameRow = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = false };
        gameRow.Controls.Add(new Label { Text = "Game folder:", AutoSize = true, ForeColor = Dim, Margin = new Padding(0, 6, 8, 0) });
        lblGame.Margin = new Padding(0, 6, 0, 0);
        gameRow.Controls.Add(lblGame);
        header.Controls.Add(gameRow, 0, 0);
        header.SetColumnSpan(gameRow, 2);
        header.Controls.Add(btnBrowse, 2, 0);
        lblUe4ss.Margin = new Padding(0, 6, 12, 6);
        header.Controls.Add(lblUe4ss, 0, 1);
        lblStatus.Margin = new Padding(0, 6, 0, 6);
        header.Controls.Add(lblStatus, 1, 1);
        root.Controls.Add(header, 0, 0);

        StyleGrid();
        root.Controls.Add(grid, 0, 1);

        var bar1 = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 8, 0, 0) };
        bar1.Controls.AddRange(new Control[] { btnOpen, btnRefresh });
        root.Controls.Add(bar1, 0, 2);

        var bar2 = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 4, 0, 8) };
        bar2.Controls.AddRange(new Control[] { btnLaunch, btnClean, btnRestore });
        root.Controls.Add(bar2, 0, 3);

        sessionPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42));
        sessionPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 22));
        sessionPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 36));
        sessionPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        sessionPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        sessionPanel.Controls.Add(new Label { Text = "Mod menu", AutoSize = true, ForeColor = Dim }, 0, 0);
        sessionPanel.Controls.Add(new Label { Text = "Last results", AutoSize = true, ForeColor = Dim }, 1, 0);
        sessionPanel.Controls.Add(new Label { Text = "Log doctor", AutoSize = true, ForeColor = Dim }, 2, 0);
        results.BackColor = Panel2; results.ForeColor = Fore;
        findings.BackColor = Panel2; findings.ForeColor = Fore; findings.Font = new Font("Consolas", 9F);
        menuPanel.BackColor = Panel2;
        sessionPanel.Controls.Add(menuPanel, 0, 1);
        sessionPanel.Controls.Add(results, 1, 1);
        sessionPanel.Controls.Add(findings, 2, 1);
        root.Controls.Add(sessionPanel, 0, 4);

        foreach (var b in new[] { btnBrowse, btnOpen, btnRefresh, btnLaunch, btnClean, btnRestore }) StyleButton(b);
        btnLaunch.BackColor = Accent;
        btnLaunch.ForeColor = Color.Black;
        btnLaunch.Font = new Font(Font, FontStyle.Bold);
        Controls.Add(root);

        restoreMenu.BackColor = Panel2;
        restoreMenu.ForeColor = Fore;
    }

    static void StyleButton(System.Windows.Forms.Button b)
    {
        b.AutoSize = true;
        b.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        b.Padding = new Padding(10, 4, 10, 4);
        b.FlatStyle = FlatStyle.Flat;
        b.FlatAppearance.BorderColor = Color.FromArgb(90, 90, 104);
        b.BackColor = ButtonBack;
        b.ForeColor = Fore;
        b.UseVisualStyleBackColor = false;
    }

    void StyleGrid()
    {
        grid.Dock = DockStyle.Fill;
        grid.BackgroundColor = Panel2;
        grid.BorderStyle = BorderStyle.None;
        grid.GridColor = Back;
        grid.EnableHeadersVisualStyles = false;
        grid.ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle { BackColor = ButtonBack, ForeColor = Fore, SelectionBackColor = ButtonBack, SelectionForeColor = Fore };
        grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single;
        grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize;
        grid.DefaultCellStyle = new DataGridViewCellStyle { BackColor = Panel2, ForeColor = Fore, SelectionBackColor = Color.FromArgb(70, 60, 40), SelectionForeColor = Fore };
        grid.RowHeadersVisible = false;
        grid.AllowUserToAddRows = false;
        grid.AllowUserToDeleteRows = false;
        grid.AllowUserToResizeRows = false;
        grid.AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells;
        grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        grid.MultiSelect = false;
        grid.Columns.Add(new DataGridViewCheckBoxColumn { Name = "Run", HeaderText = "Run", AutoSizeMode = DataGridViewAutoSizeColumnMode.ColumnHeader });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Mod", HeaderText = "Mod", ReadOnly = true, AutoSizeMode = DataGridViewAutoSizeColumnMode.AllCells });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Version", HeaderText = "Version", ReadOnly = true, AutoSizeMode = DataGridViewAutoSizeColumnMode.AllCells });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Author", HeaderText = "Author", ReadOnly = true, AutoSizeMode = DataGridViewAutoSizeColumnMode.AllCells });
        grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "Status", HeaderText = "Status", ReadOnly = true, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill,
            DefaultCellStyle = new DataGridViewCellStyle { WrapMode = DataGridViewTriState.True },
        });
    }

    void WireEvents()
    {
        btnBrowse.Click += (_, _) => Browse();
        btnOpen.Click += (_, _) =>
        {
            Directory.CreateDirectory(paths.Mods);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(paths.Mods) { UseShellExecute = true });
        };
        btnRefresh.Click += (_, _) => Reload();
        btnLaunch.Click += (_, _) => Launch();
        btnClean.Click += (_, _) => CleanUp();
        btnRestore.Click += (_, _) => ShowRestoreMenu();
        grid.CurrentCellDirtyStateChanged += (_, _) => { if (grid.IsCurrentCellDirty) grid.CommitEdit(DataGridViewDataErrorContexts.Commit); };
        grid.CellValueChanged += OnTick;
        doctorTimer.Tick += (_, _) => RefreshDoctor();
        FormClosing += OnClosing;
    }

    void OnTick(object? sender, DataGridViewCellEventArgs e)
    {
        if (e.RowIndex < 0 || e.ColumnIndex != 0 || reloading) return;
        var mod = (ModInfo)grid.Rows[e.RowIndex].Tag!;
        state.Enabled[mod.Id] = (bool)grid.Rows[e.RowIndex].Cells[0].Value!;
        state.Save(paths.StateFile);
        Reload(false);
    }

    bool reloading;

    // Rescan the Mods folder and redraw. rescan false keeps the folder listing and only re-judges the ticks.
    void Reload(bool rescan = true)
    {
        if (running) return;
        reloading = true;
        try
        {
            var all = ModCatalog.Scan(paths.Mods, null);
            catalog = ModCatalog.Scan(paths.Mods, state.EnabledIds(all.Mods));
            var selected = grid.CurrentRow?.Index ?? -1;
            grid.Rows.Clear();
            foreach (var m in catalog.Mods)
            {
                var i = grid.Rows.Add(m.Enabled, m.DisplayName, m.Version, m.Author, m.IsReady ? "Ready" : "Blocked: " + m.Reason);
                var row = grid.Rows[i];
                row.Tag = m;
                row.Cells[0].ReadOnly = false;
                row.Cells[4].Style.ForeColor = m.IsReady ? Color.FromArgb(120, 200, 120) : Bad;
                if (m.Description.Length > 0) row.Cells[1].ToolTipText = m.Description;
            }
            if (selected >= 0 && selected < grid.Rows.Count) grid.CurrentCell = grid.Rows[selected].Cells[1];
        }
        finally { reloading = false; }

        var ready = catalog.Order.Count;
        SetStatus(catalog.Mods.Count == 0
            ? $"No mods found. Drop mod folders into {paths.Mods} and press Refresh."
            : $"{ready} mod{(ready == 1 ? "" : "s")} will run" + (catalog.Mods.Any(m => m.Problems.Count > 0) ? ". Some menu files have problems, see the mod list." : "."));
        UpdateButtons();
    }

    void ShowGame()
    {
        lblGame.Text = gameDir ?? "not found, press Browse";
        lblGame.ForeColor = gameDir == null ? Bad : Fore;
        var ok = File.Exists(paths.ProxySource);
        lblUe4ss.Text = $"UE4SS {Branding.Ue4ssVersion}" + (ok ? "" : " missing");
        lblUe4ss.ForeColor = ok ? Dim : Bad;
    }

    void UpdateButtons()
    {
        btnLaunch.Enabled = !running && gameDir != null && File.Exists(paths.ProxySource);
        btnClean.Enabled = !running && gameDir != null;
        btnRestore.Enabled = !running;
        btnBrowse.Enabled = !running;
        btnRefresh.Enabled = !running;
        grid.Enabled = !running;
    }

    void SetStatus(string text) => lblStatus.Text = text;

    void Browse()
    {
        using var dlg = new FolderBrowserDialog { Description = "Pick the folder that holds DuneSandbox.exe", UseDescriptionForTitle = true, InitialDirectory = gameDir ?? "" };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        if (!Installer.IsGameDir(dlg.SelectedPath))
        {
            MessageBox.Show(this, "DuneSandbox.exe is not in that folder.", Branding.ProductName, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }
        gameDir = dlg.SelectedPath;
        state.GameDir = gameDir;
        state.Save(paths.StateFile);
        ShowGame();
        UpdateButtons();
    }

    void CleanUp()
    {
        var err = new Installer(paths, gameDir!).Clean();
        if (err != null) MessageBox.Show(this, err, Branding.ProductName, MessageBoxButtons.OK, MessageBoxIcon.Error);
        else SetStatus("Clean up done: UE4SS is not in the game folder.");
    }

    void ShowRestoreMenu()
    {
        var backups = new SaveBackups(paths.Saves).List();
        restoreMenu.Items.Clear();
        if (backups.Count == 0) restoreMenu.Items.Add(new ToolStripMenuItem("No save backups yet") { Enabled = false });
        foreach (var b in backups.Take(30))
        {
            var item = new ToolStripMenuItem($"{b.Account}   {b.Time:yyyy-MM-dd HH:mm:ss}   {b.Name}") { ForeColor = Fore, BackColor = Panel2 };
            item.Click += (_, _) => Restore(b);
            restoreMenu.Items.Add(item);
        }
        restoreMenu.Show(btnRestore, new Point(0, btnRestore.Height));
    }

    void Restore(BackupFile b)
    {
        try
        {
            new SaveBackups(paths.Saves).Restore(b);
            SetStatus($"Restored {b.Name}. The save you had before is kept as before-restore-*.db.");
        }
        catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, e.Message, Branding.ProductName, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    async void Launch()
    {
        if (gameDir == null) return;
        var order = catalog.Order.ToList();
        var others = catalog.Mods.Where(m => !order.Contains(m)).ToList();
        installer = new Installer(paths, gameDir, line => BeginInvoke(() => SetStatus(line)));
        sessionFolders = order.Select(m => m.Folder).ToList();
        running = true;
        sessionStart = DateTime.Now;
        channel = null;
        results.Items.Clear();
        findings.Text = "";
        UpdateButtons();
        SetStatus("Preparing the session...");

        var inst = installer;
        var exit = await Task.Run(() => inst.Run(order, others, menuDir => BeginInvoke(() => StartSession(menuDir, order)), PollMenu));

        running = false;
        doctorTimer.Stop();
        UpdateButtons();
        menuPanel.Controls.Clear();
        toggles.Clear();
        channel = null;
        ShowLastRunFindings();
        SetStatus(exit == 0 ? "Game closed. UE4SS and the mods were removed from the game folder." : $"Session ended: {ExitText(exit)}");
        if (exit != 0) MessageBox.Show(this, ExitText(exit), Branding.ProductName, MessageBoxButtons.OK, MessageBoxIcon.Error);
    }

    static string ExitText(int exit) => exit switch
    {
        1 => "The launch was refused, see the status line.",
        3 => "BattlEye started, so the game was closed.",
        4 => "The game never started.",
        5 => "A mod did not load in time, so the game was closed before it could delete your tank.",
        _ => $"Exit code {exit}.",
    };

    void PollMenu()
    {
        if (channel?.Poll() == true) BeginInvoke(RefreshResults);
    }

    void StartSession(string menuDir, List<ModInfo> order)
    {
        var ch = new MenuChannel(menuDir, order);
        menuPanel.Controls.Clear();
        toggles.Clear();
        foreach (var section in ch.Sections)
        {
            menuPanel.Controls.Add(new Label { Text = section.Title, AutoSize = true, ForeColor = Accent, Margin = new Padding(4, 8, 0, 2) });
            foreach (var item in section.Items)
            {
                var btn = new System.Windows.Forms.Button { Text = ButtonText(ch, item), Width = 320, Margin = new Padding(4, 2, 4, 2) };
                StyleButton(btn);
                btn.AutoSize = false;
                btn.Height = (int)(btn.Font.Height * 2.0);
                btn.TextAlign = ContentAlignment.MiddleLeft;
                btn.Click += (_, _) =>
                {
                    ch.Press(item);
                    RefreshMenu(ch);
                    RefreshResults();
                };
                toggles[item.Command] = btn;
                menuPanel.Controls.Add(btn);
            }
        }
        if (ch.Sections.Count == 0) menuPanel.Controls.Add(new Label { Text = "No mod here has menu buttons.", AutoSize = true, ForeColor = Dim });
        foreach (var d in ch.Dropped) results.Items.Add(d);
        channel = ch;
        sessionPanel.Visible = true;
        SetStatus("Dune is running with mods. Close the game normally; the loader cleans up after it.");
        doctorTimer.Start();
    }

    static string ButtonText(MenuChannel ch, MenuItem item) => item.Toggle ? $"{item.Label}   [{(ch.IsOn(item.Command) ? "ON" : "off")}]" : item.Label;

    void RefreshMenu(MenuChannel ch)
    {
        foreach (var s in ch.Sections)
            foreach (var item in s.Items)
                if (toggles.TryGetValue(item.Command, out var btn))
                {
                    btn.Text = ButtonText(ch, item);
                    btn.BackColor = item.Toggle && ch.IsOn(item.Command) ? Color.FromArgb(90, 74, 36) : ButtonBack;
                }
    }

    void RefreshResults()
    {
        if (channel == null) return;
        var last = channel.LastResults();
        results.BeginUpdate();
        results.Items.Clear();
        foreach (var d in channel.Dropped) results.Items.Add(d);
        foreach (var r in last.Reverse()) results.Items.Add(r);
        results.EndUpdate();
    }

    // Every 2 s: read the live log (off the UI thread) and show which mod is broken.
    async void RefreshDoctor()
    {
        if (installer == null || Interlocked.Exchange(ref analyzing, 1) == 1) return;
        try
        {
            var log = installer.LiveLog;
            // A mod only counts as "did not start" once the game has had time to load it.
            var checkStart = DateTime.Now - sessionStart > TimeSpan.FromSeconds(90);
            var folders = sessionFolders;
            var report = await Task.Run(() => LogDoctor.Analyze(LogDoctor.ReadLive(log), checkStart ? folders : null));
            if (running) ShowReport(report);
        }
        finally { Interlocked.Exchange(ref analyzing, 0); }
    }

    void ShowLastRunFindings()
    {
        try
        {
            var latest = Directory.Exists(paths.Logs)
                ? new DirectoryInfo(paths.Logs).GetFiles("UE4SS-*.log").OrderByDescending(f => f.Name).FirstOrDefault() : null;
            if (latest != null && DateTime.Now - latest.LastWriteTime < TimeSpan.FromDays(1))
                ShowReport(LogDoctor.Analyze(LogDoctor.ReadLive(latest.FullName), sessionFolders));
        }
        catch (IOException) { }
    }

    void ShowReport(LogReport report)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var e in report.Errors) sb.AppendLine($"{e.Mod}  {e.File}:{e.Line}\r\n  {e.Message}");
        foreach (var m in report.DidNotStart) sb.AppendLine($"{m}  did not start");
        findings.Text = sb.Length == 0 ? "No problems found in the log." : sb.ToString();
        findings.ForeColor = report.Clean ? Fore : Bad;
    }

    void OnClosing(object? sender, FormClosingEventArgs e)
    {
        if (running)
        {
            e.Cancel = true;
            MessageBox.Show(this, "The game is running. Close it first; closing the loader now would leave UE4SS in the game folder.",
                Branding.ProductName, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }
        var b = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
        state.X = b.X; state.Y = b.Y; state.Width = b.Width; state.Height = b.Height;
        state.Maximized = WindowState == FormWindowState.Maximized;
        state.Save(paths.StateFile);
    }

    void RestoreWindow()
    {
        if (state.Width < 400 || state.Height < 300) return;
        var bounds = new Rectangle(state.X, state.Y, state.Width, state.Height);
        if (!Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(bounds))) return;
        StartPosition = FormStartPosition.Manual;
        Bounds = bounds;
        if (state.Maximized) WindowState = FormWindowState.Maximized;
    }
}
