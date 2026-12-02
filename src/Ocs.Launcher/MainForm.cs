using System.Diagnostics;
using System.Globalization;
using Microsoft.Win32;
using Ocs.Core;
using Ocs.Sii;
using static Ocs.Core.Loc;

namespace Ocs.Launcher;

enum DriverState { Driving, Resting, Delivered, Idle }

sealed record StatsData(
    IReadOnlyList<(DateTime Day, long Net)> Days,
    IReadOnlyList<(string Driver, int Jobs, int Km, long Net, long Xp)> Drivers,
    IReadOnlyDictionary<string, long> LogNet,
    IReadOnlyList<Store.Check> Checks,
    int CalibratedOn = 0);

sealed class MainForm : Form
{
    readonly Store _store = new(Store.DefaultPath);
    readonly LauncherService _svc;
    readonly System.Windows.Forms.Timer _timer = new() { Interval = 30_000 };
    readonly bool _startHidden;
    LauncherState? _state;
    StatsData? _stats;
    IReadOnlyDictionary<string, Store.DriverCustom> _custom = new Dictionary<string, Store.DriverCustom>();
    bool _wasRunning, _exiting, _firstRefresh = true, _busy, _refreshAgain;
    long _notifiedPeriod = -1;
    readonly Dictionary<string, (int Jobs, int Gains)> _notified = [];
    readonly HashSet<string> _notifiedAdvice = [];

    public int StartTab { get; init; }
    public string? StartDialog { get; init; }
    public string? StartEdit { get; init; }

    readonly ProfileCombo _profile = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 220, Font = Theme.Base, Margin = new Padding(10, 3, 0, 0) };
    readonly LinkLabel _link = new() { AutoSize = true, Margin = new Padding(10, 7, 0, 0), LinkColor = Theme.Accent, ActiveLinkColor = Theme.AccentHover, Visible = false };
    ProfileInfo? _original, _copy;
    readonly LinkLabel _connect = new() { Text = T("Подключить профиль", "Connect profile"), AutoSize = true, Margin = new Padding(10, 7, 0, 0), LinkColor = Theme.Accent, ActiveLinkColor = Theme.Accent };
    readonly Label _gameStatus = new() { AutoSize = false, Dock = DockStyle.Fill, AutoEllipsis = true, Font = Theme.Base, ForeColor = Theme.HeaderMuted, BackColor = Theme.Header, Padding = new Padding(30, 7, 8, 0) };
    readonly Button _play = Ui.Primary(T("Синхронизировать и запустить ETS2", "Sync and start ETS2"));
    readonly Button _syncOnly = Ui.Ghost(T("Только синхронизировать", "Sync only"));
    readonly ToolTip _buttonTips = new() { InitialDelay = 300 };
    readonly Button _menuBtn = Ui.Ghost(T("Настройки ▾", "Settings ▾"));
    readonly ContextMenuStrip _settingsMenu = new();
    Color _gameDot = Theme.Idle;

    readonly MetricBlock _mOffline = new() { Caption = T("ОФЛАЙН", "OFFLINE"), Size = new Size(290, 66) };
    readonly MetricBlock _mBusy = new() { Caption = T("В РАБОТЕ", "WORKING"), Size = new Size(220, 66) };
    readonly MetricBlock _mJobs = new() { Caption = T("РЕЙСОВ ЗАКРЫТО ОФЛАЙН", "JOBS DONE OFFLINE") };
    readonly MetricBlock _mNet = new() { Caption = T("ПРИБЫЛЬ ОФЛАЙН (ОЦЕНКА)", "OFFLINE PROFIT (ESTIMATE)") };
    readonly MetricBlock _mBalance = new() { Caption = T("БАЛАНС ПОСЛЕ СИНХРОНИЗАЦИИ", "BALANCE AFTER SYNC"), Size = new Size(420, 66) };
    readonly Panel _alert = new() { Dock = DockStyle.Top, Height = 28, BackColor = Theme.WarnBack, Visible = false, Padding = new Padding(16, 6, 16, 0) };
    readonly Label _alertText = new() { Dock = DockStyle.Fill, ForeColor = Theme.Warn, Font = Theme.Base, AutoEllipsis = true };

    readonly DataGridView _grid = new();
    readonly DriverCard _card = new() { Dock = DockStyle.Fill };
    readonly FlatTabs _tabs = new() { Dock = DockStyle.Fill, Font = Theme.Base };
    readonly TabPage _warnPage = new() { BackColor = Theme.Window };
    readonly TabPage _planPage = new() { BackColor = Theme.Window };
    readonly ListView _jobs = List();
    readonly ListView _log = List();
    readonly ListView _warnings = List();
    readonly ListView _statDrivers = List();
    readonly ListView _accuracy = List();
    readonly Label _accuracyText = new() { Dock = DockStyle.Top, Height = 26, ForeColor = Theme.Text, Font = Theme.Bold, Padding = new Padding(10, 6, 0, 0) };
    readonly BarChart _chart = new() { Dock = DockStyle.Fill };
    readonly MapView _map = new() { Dock = DockStyle.Fill };
    readonly BarChart _historyChart = new() { Dock = DockStyle.Fill };
    readonly HBarChart _driverChart = new() { Dock = DockStyle.Fill };
    readonly LineChart _balanceChart = new() { Dock = DockStyle.Fill };
    readonly BarChart _forecastDayChart = new() { Dock = DockStyle.Fill };
    readonly ListView _forecast = List();
    readonly ListView _forecastDrivers = List();
    readonly Label _forecastNote = new() { Dock = DockStyle.Top, Height = 40, ForeColor = Theme.Muted, Padding = new Padding(10, 6, 10, 0) };
    readonly ListView _mods = List();
    readonly Label _modsNote = new() { Dock = DockStyle.Top, Height = 28, ForeColor = Theme.Text, Font = Theme.Bold, Padding = new Padding(10, 7, 10, 0) };
    IReadOnlyList<ForecastPoint> _fc = [];
    IReadOnlyList<ModInfo> _modList = [];
    (string Dir, DateTime At) _modsRead;
    readonly HashSet<string> _notifiedIdle = [];
    readonly TextBox _plan = new() { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false, Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, Font = Theme.Mono, BackColor = Theme.Window, ForeColor = Theme.Text };
    readonly ToolStripStatusLabel _status = new() { Spring = true, TextAlign = ContentAlignment.MiddleLeft, ForeColor = Theme.Muted };
    readonly Dictionary<string, DriverView> _views = [];
    // the colour of each driver on the map: drivers in order of their number, so a colour stays with its driver
    readonly Dictionary<string, int> _slots = [];

    readonly Panel _overlay = new() { Dock = DockStyle.Fill, BackColor = Theme.Window, Visible = false };
    readonly Label _overlayText = new() { AutoSize = false, Dock = DockStyle.Top, Height = 34, TextAlign = ContentAlignment.BottomCenter, Font = Theme.Title, ForeColor = Theme.Text };
    readonly ProgressBar _overlayBar = new() { Style = ProgressBarStyle.Marquee, MarqueeAnimationSpeed = 25, Width = 260, Height = 6 };

    readonly NotifyIcon _tray = new() { Text = "OCS", Visible = true };
    readonly ContextMenuStrip _trayMenu = new();
    Color? _trayDot;

    static ListView List() => new() { View = View.Details, FullRowSelect = true, Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, Font = Theme.Base };

    public MainForm(bool startHidden)
    {
        _startHidden = startHidden;
        var settings = new LauncherSettings();
        if (_store.Meta("policy") is { } pol && Enum.TryParse<NextJobPolicy>(pol, out var p)) settings.Policy = p;
        _svc = new LauncherService(_store, settings);
        _chart.Format = _historyChart.Format = _driverChart.Format = _balanceChart.Format = _forecastDayChart.Format = v => _cur.FormatUnits(v);
        _map.CityName = City;
        _map.VirtualNow = MapNow;
        _map.TruckClicked += id => { SelectDriver(id); ShowCard(); _map.SelectedId = id; _map.Invalidate(); };

        Text = T("OCS — офлайн-компания ETS2", "OCS — ETS2 offline company");
        Font = Theme.Base;
        BackColor = Theme.Window;
        Size = new Size(1380, 860);
        MinimumSize = new Size(1000, 600);
        StartPosition = FormStartPosition.CenterScreen;
        Icon = AppIcon.Create(32);
        ToolStripManager.Renderer = new DarkRenderer();
        SetTrayIcon(Theme.Idle);

        BuildGrid();
        BuildTabs();
        BuildSettingsMenu();
        BuildOverlay();

        var top = new SplitContainer { Dock = DockStyle.Fill, FixedPanel = FixedPanel.Panel2, SplitterWidth = 1, BackColor = Theme.Border };
        top.Panel1.Controls.Add(_grid);
        top.Panel2.Controls.Add(_card);
        top.Panel1.BackColor = top.Panel2.BackColor = Theme.Window;
        var body = _body = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, FixedPanel = FixedPanel.Panel2, SplitterWidth = 1, BackColor = Theme.Border };
        body.Panel1.Controls.Add(top);
        body.Panel2.Controls.Add(_tabs);
        body.Panel2.Controls.Add(new TabStrip(_tabs));
        body.Panel1.BackColor = body.Panel2.BackColor = Theme.Window;
        var host = new Panel { Dock = DockStyle.Fill };
        host.Controls.Add(_overlay);
        host.Controls.Add(body);

        var strip = new StatusStrip { BackColor = Theme.Header, SizingGrip = false };
        strip.Items.Add(_status);

        _alert.Controls.Add(_alertText);
        Controls.Add(host);
        Controls.Add(_alert);
        Controls.Add(BuildMetrics());
        Controls.Add(BuildHeader());
        Controls.Add(strip);

        _card.EditRequested += EditDriver;
        _grid.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) EditDriver(); };

        Load += (_, _) =>
        {
            top.SplitterDistance = Math.Max(500, top.Width - 350);
            body.SplitterDistance = Math.Max(300, body.Height - 230);
            FitTabs();
        };
        _timer.Tick += (_, _) => Tick();
        Shown += (_, _) =>
        {
            if (_startHidden) Hide();
            LoadProfiles();
            if (StartTab > 0 && StartTab < _tabs.TabCount) _tabs.SelectedIndex = StartTab;
            if (!_startHidden && _store.Meta("welcome") != "1") BeginInvoke(ShowWelcome);
            else if (!_startHidden && StartDialog == null) BeginInvoke(() => AskSteamOption());
            if (StartEdit != null) OpenEditorWhenReady(StartEdit);
            if (StartDialog == "steam") BeginInvoke(() => AskSteamOption(always: true));
            if (StartDialog == "about") BeginInvoke(() => { using var f = new AboutForm(); f.ShowDialog(this); });
            if (StartDialog == "link") BeginInvoke(async () => { for (int i = 0; i < 100 && (_busy || _original == null); i++) await Task.Delay(200); ShowLink(); });
            if (StartDialog == "backups") BeginInvoke(async () => { while (Selected == null || _busy) await Task.Delay(200); ShowBackups(); });
            _timer.Start();
            LoadGameMap();
            if (!DateTime.TryParse(_store.Meta("update_check"), null, System.Globalization.DateTimeStyles.RoundtripKind, out var last)
                || DateTime.UtcNow - last > TimeSpan.FromDays(1))
                CheckUpdates(manual: false);
        };
        FormClosing += OnClosing;
        Theme.Apply(this);
        BuildTray();
    }

    Control BuildHeader()
    {
        var header = new Panel { Dock = DockStyle.Top, Height = 60, BackColor = Theme.Header, Padding = new Padding(16, 14, 16, 2) };
        header.Paint += (_, e) => { using var a = new SolidBrush(Theme.Accent); e.Graphics.FillRectangle(a, 0, header.Height - 2, header.Width, 2); };
        header.Resize += (_, _) => header.Invalidate();
        var left = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Theme.Header, Margin = new Padding(0) };
        var logo = new PictureBox { Image = AppIcon.Draw(24), Size = new Size(24, 24), Margin = new Padding(0, 2, 8, 0) };
        var title = new Label { Text = "OCS", Font = Theme.Big, AutoSize = true, Margin = new Padding(0, -2, 0, 0), ForeColor = Theme.HeaderText };
        var subtitle = new Label { Text = T("ОФЛАЙН-КОМПАНИЯ", "OFFLINE COMPANY"), Font = Theme.Caps, AutoSize = true, ForeColor = Theme.HeaderMuted, Margin = new Padding(6, 9, 12, 0) };
        _gameStatus.Paint += (_, e) => Ui.Dot(e.Graphics, _gameDot, 16, 11);
        left.Controls.AddRange([logo, title, subtitle, _profile, _connect, _link]);

        var right = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Theme.Header, Margin = new Padding(0) };
        right.Controls.AddRange([_syncOnly, _menuBtn, _play]);

        var table = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, BackColor = Theme.Header, Margin = new Padding(0) };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        table.Controls.Add(left, 0, 0);
        table.Controls.Add(_gameStatus, 1, 0);
        table.Controls.Add(right, 2, 0);
        header.Controls.Add(table);

        _profile.SelectedIndexChanged += (_, _) => { _store.SetMeta("profile", Selected?.Dir ?? ""); RefreshState(); };
        _connect.LinkClicked += (_, _) => ConnectClicked();
        _link.LinkClicked += (_, _) => ShowLink();
        _play.Click += async (_, _) => await PlayClicked();
        _syncOnly.Click += async (_, _) => await SyncClicked(launch: false);
        _buttonTips.SetToolTip(_syncOnly, T("Записать сохранение «OCS · офлайн …», не запуская игру", "Write the save \"OCS · offline …\" without starting the game"));
        _buttonTips.SetToolTip(_play, T("Записать всё, что случилось без вас, в новое сохранение «OCS · офлайн …» и запустить игру",
                                        "Write everything that happened while you were away into a new save \"OCS · offline …\" and start the game"));
        _buttonTips.SetToolTip(_mNet, T("Оплату рейсов, начатых и законченных без игры, OCS считает по тому, что игра платила вашим водителям раньше. Рейс в пути оплатит сама игра.",
                                        "Pay for jobs that start and finish while the game is closed is OCS's estimate, based on what the game paid your drivers before. The job in progress is paid by the game."));
        _menuBtn.Click += (_, _) => _settingsMenu.Show(_menuBtn, new Point(0, _menuBtn.Height));
        return header;
    }

    Control BuildMetrics()
    {
        var strip = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 68, BackColor = Theme.Panel, WrapContents = false, Padding = new Padding(4, 1, 0, 0) };
        strip.Paint += (_, e) => { using var p = new Pen(Theme.Border); e.Graphics.DrawLine(p, 0, strip.Height - 1, strip.Width, strip.Height - 1); };
        strip.Controls.AddRange([_mOffline, _mBusy, _mJobs, _mNet, _mBalance]);
        return strip;
    }

    void BuildOverlay()
    {
        var box = new Panel { Size = new Size(320, 90), BackColor = Theme.Panel };
        box.Paint += (_, e) => { using var pen = new Pen(Theme.Border); e.Graphics.DrawRectangle(pen, 0, 0, box.Width - 1, box.Height - 1); };
        _overlayBar.Location = new Point(30, 52);
        _overlayText.Dock = DockStyle.None;
        _overlayText.Location = new Point(0, 10);
        _overlayText.Size = new Size(320, 34);
        box.Controls.Add(_overlayText);
        box.Controls.Add(_overlayBar);
        _overlay.Controls.Add(box);
        _overlay.Resize += (_, _) => box.Location = new Point((_overlay.Width - box.Width) / 2, (_overlay.Height - box.Height) / 2 - 40);
    }

    void ShowBusy(string text)
    {
        _overlayText.Text = text;
        _overlay.Visible = true;
        _overlay.BringToFront();
        _play.Enabled = _syncOnly.Enabled = _menuBtn.Enabled = _profile.Enabled = false;
    }

    void HideBusy()
    {
        _overlay.Visible = false;
        _menuBtn.Enabled = _profile.Enabled = true;
        _play.Enabled = _state != null && !_state.GameRunning && _state.Profile.Connected;
        _syncOnly.Enabled = _state?.CanSync == true;
    }

    void BuildGrid()
    {
        var g = _grid;
        g.Dock = DockStyle.Fill;
        g.ReadOnly = true;
        g.AllowUserToAddRows = g.AllowUserToDeleteRows = g.AllowUserToResizeRows = false;
        g.RowHeadersVisible = false;
        g.MultiSelect = false;
        g.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        g.BackgroundColor = Theme.Window;
        g.BorderStyle = BorderStyle.None;
        g.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        g.GridColor = Theme.Grid;
        g.EnableHeadersVisualStyles = false;
        g.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
        g.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
        g.ColumnHeadersHeight = 32;
        g.ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = Theme.Panel, ForeColor = Theme.Muted, Font = Theme.Caps, Padding = new Padding(8, 0, 6, 0),
            SelectionBackColor = Theme.Panel, SelectionForeColor = Theme.Muted,
        };
        g.DefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = Theme.Window, ForeColor = Theme.Text, Font = Theme.Base, Padding = new Padding(8, 0, 6, 0),
            SelectionBackColor = Theme.Selection, SelectionForeColor = Theme.Text,
        };
        g.AlternatingRowsDefaultCellStyle.BackColor = Theme.RowAlt;
        g.RowTemplate.Height = 34;
        g.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;

        void Col(string name, string header, int width, bool right = false, bool fill = false)
        {
            var c = new DataGridViewTextBoxColumn
            {
                Name = name, HeaderText = header.ToUpperInvariant(), SortMode = DataGridViewColumnSortMode.NotSortable,
                AutoSizeMode = fill ? DataGridViewAutoSizeColumnMode.Fill : DataGridViewAutoSizeColumnMode.None,
                Width = width, MinimumWidth = Math.Min(width, 60), FillWeight = width,
            };
            if (right) { c.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight; c.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleRight; }
            g.Columns.Add(c);
        }
        Col("driver", T("Водитель", "Driver"), 200, fill: true);
        g.Columns["driver"]!.MinimumWidth = 175;
        Col("level", T("Ур.", "Lvl"), 58, right: true);
        Col("policy", T("Приоритет", "Priority"), 84);
        Col("state", T("Состояние", "State"), 96);
        Col("city", T("Где", "Where"), 100, fill: true);
        Col("route", T("Рейс", "Job"), 170, fill: true);
        Col("cargo", T("Груз", "Cargo"), 110, fill: true);
        Col("km", T("Км", "Km"), 56, right: true);
        Col("progress", T("Выполнено", "Done"), 112);
        Col("eta", T("Доставка", "Delivery"), 110, right: true);
        Col("offline", T("Офлайн", "Offline"), 104, right: true);
        g.Columns["offline"]!.ToolTipText = T("Рейсов, закрытых офлайн · заработано чистыми", "Jobs done offline · net earned");
        g.CellPainting += PaintCell;
        g.SelectionChanged += (_, _) => { ShowCard(); _map.SelectedId = g.CurrentRow?.Tag as string; _map.Invalidate(); };
    }

    void PaintCell(object? sender, DataGridViewCellPaintingEventArgs e)
    {
        if (e.RowIndex < 0 || e.Graphics == null) return;
        var col = _grid.Columns[e.ColumnIndex].Name;
        if (col is not ("progress" or "state" or "driver")) return;
        e.PaintBackground(e.CellBounds, true);
        var row = _grid.Rows[e.RowIndex];
        var tag = row.Cells[e.ColumnIndex].Tag;
        var ink = row.DefaultCellStyle.ForeColor.IsEmpty ? Theme.Text : row.DefaultCellStyle.ForeColor;
        if (col == "driver")
        {
            if (row.Selected) using (var a = new SolidBrush(Theme.Accent)) e.Graphics.FillRectangle(a, e.CellBounds.X, e.CellBounds.Y, 3, e.CellBounds.Height);
            var id = row.Tag as string ?? "";
            var face = new Rectangle(e.CellBounds.X + 6, e.CellBounds.Y + 4, 26, 26);
            Portraits.DrawRound(e.Graphics, Portraits.For(AvatarOf(id)), face, "");
            // the driver's colour on the map
            if (_slots.TryGetValue(id, out var slot))
            {
                var (color, dashed) = Theme.DriverColor(slot);
                using var ring = new Pen(color, 2.5f);
                if (dashed) ring.DashPattern = [2f, 1.2f];
                e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                face.Inflate(1, 1);
                e.Graphics.DrawEllipse(ring, face);
                e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.Default;
            }
            var r = new Rectangle(e.CellBounds.X + 40, e.CellBounds.Y, e.CellBounds.Width - 44, e.CellBounds.Height);
            TextRenderer.DrawText(e.Graphics, e.Value?.ToString(), Theme.Base, r, ink, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }
        else if (col == "progress" && tag is double frac)
        {
            var r = new Rectangle(e.CellBounds.X + 6, e.CellBounds.Y + 14, e.CellBounds.Width - 52, 6);
            Ui.Bar(e.Graphics, r, frac, Theme.Accent);
            TextRenderer.DrawText(e.Graphics, $"{frac:P0}", Theme.Base, new Point(r.Right + 6, e.CellBounds.Y + 9), Theme.Text);
        }
        else if (col == "state" && tag is Color c)
        {
            Ui.Dot(e.Graphics, c, e.CellBounds.X + 6, e.CellBounds.Y + 13);
            TextRenderer.DrawText(e.Graphics, e.Value?.ToString(), Theme.Base, new Point(e.CellBounds.X + 18, e.CellBounds.Y + 9), c);
        }
        e.Handled = true;
    }

    void BuildTabs()
    {
        void Cols(ListView l, params (string H, int W, bool Right)[] cols)
        {
            foreach (var (h, w, r) in cols) l.Columns.Add(h, w, r ? HorizontalAlignment.Right : HorizontalAlignment.Left);
        }
        Cols(_jobs, (T("Водитель", "Driver"), 140, false), (T("Маршрут", "Route"), 230, false), (T("Груз", "Cargo"), 140, false), (T("Км", "Km"), 55, true),
            (T("Выручка", "Revenue"), 90, true), (T("Зарплата", "Wage"), 90, true), (T("ТО", "Maint."), 75, true), (T("Топливо", "Fuel"), 75, true),
            (T("Чистыми", "Net"), 90, true), (T("Опыт", "XP"), 60, true), (T("Навыки в рейсе", "Skills used"), 190, false), (T("Оплата", "Paid by"), 110, false));
        Cols(_log, (T("Время", "Time"), 120, false), (T("Событие", "Event"), 1000, false));
        Cols(_warnings, (T("Что", "What"), 900, false));
        Cols(_statDrivers, (T("Водитель", "Driver"), 140, false), (T("Рейсов", "Jobs"), 60, true), (T("Км", "Km"), 70, true),
            (T("Чистыми", "Net"), 110, true), (T("Опыт", "XP"), 70, true), (T("Всего по журналу игры", "All-time (game log)"), 150, true));
        Cols(_accuracy, (T("Водитель", "Driver"), 140, false), (T("Груз", "Cargo"), 140, false), (T("Оценка", "Estimate"), 110, true),
            (T("Игра заплатила", "Game paid"), 110, true), (T("Расхождение", "Difference"), 96, true));

        var stats = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, BackColor = Theme.Window };
        stats.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        stats.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        var right = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 3, ColumnCount = 1, BackColor = Theme.Window, Margin = new Padding(0) };
        right.RowStyles.Add(new RowStyle(SizeType.Percent, 55));
        right.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
        right.RowStyles.Add(new RowStyle(SizeType.Percent, 45));
        right.Controls.Add(_statDrivers, 0, 0);
        right.Controls.Add(_accuracyText, 0, 1);
        right.Controls.Add(_accuracy, 0, 2);
        stats.Controls.Add(_chart, 0, 0);
        stats.Controls.Add(right, 1, 0);
        _chart.Title = T("Офлайн-прибыль по дням (оценка)", "Offline profit per day (estimate)");

        Cols(_forecast, (T("Если не играть ещё", "If the game stays closed for"), 170, false), (T("До", "Until"), 100, false), (T("Рейсов", "Jobs"), 60, true),
            (T("Прибыль", "Profit"), 110, true), (T("Кредиты", "Loans"), 100, true), (T("Баланс", "Balance"), 120, true), (T("Опыт", "XP"), 80, true),
            (T("Новых уровней", "Level-ups"), 100, true));
        Cols(_forecastDrivers, (T("Водитель", "Driver"), 150, false), (T("Рейсов за 7 дн.", "Jobs in 7 days"), 110, true), (T("Прибыль", "Profit"), 110, true),
            (T("Опыт", "XP"), 80, true), (T("Уровень", "Level"), 70, true), (T("Через 7 дней", "In 7 days"), 420, false));
        Cols(_mods, ("#", 40, true), (T("Мод", "Mod"), 380, false), (T("Откуда", "Source"), 90, false), (T("Сделан для версий", "Made for versions"), 180, false),
            (T("Статус", "Status"), 360, false));
        _mods.ShowItemToolTips = true;
        _mods.DoubleClick +=(_, _) => { if (_mods.SelectedItems.Count == 1 && _mods.SelectedItems[0].Tag is string path) OpenFolder(Directory.Exists(path) ? path : Path.GetDirectoryName(path)!); };

        var forecast = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Window };
        var fsplit = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, SplitterWidth = 1, BackColor = Theme.Border, FixedPanel = FixedPanel.Panel1 };
        fsplit.Panel1.Controls.Add(_forecast);
        fsplit.Panel2.Controls.Add(_forecastDrivers);
        fsplit.Panel1.BackColor = fsplit.Panel2.BackColor = Theme.Window;
        fsplit.HandleCreated += (_, _) => { try { fsplit.SplitterDistance = 172; } catch (InvalidOperationException) { } };
        forecast.Controls.Add(fsplit);
        forecast.Controls.Add(_forecastNote);

        var charts = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2, BackColor = Theme.Window };
        charts.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        charts.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        charts.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        charts.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        charts.Controls.Add(_historyChart, 0, 0);
        charts.Controls.Add(_driverChart, 1, 0);
        charts.Controls.Add(_balanceChart, 0, 1);
        charts.Controls.Add(_forecastDayChart, 1, 1);
        _historyChart.Title = T("Прибыль по дням, 14 дней (оценка)", "Profit per day, 14 days (estimate)");
        _driverChart.Title = T("Прибыль по водителям, 14 дней", "Profit per driver, 14 days");
        _balanceChart.Title = T("Баланс, если не играть 7 дней (прогноз)", "Balance if the game stays closed for 7 days (forecast)");
        _forecastDayChart.Title = T("Изменение баланса по дням: рейсы минус кредиты (прогноз)", "Balance change per day: jobs minus loans (forecast)");
        _balanceChart.Empty = T("Прогноз появится, когда игра закрыта и есть сохранение", "The forecast appears while the game is closed and there is a save");

        var mods = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Window };
        mods.Controls.Add(_mods);
        mods.Controls.Add(_modsNote);

        _tabs.TabPages.Add(Page(T("Рейсы, закрытые офлайн", "Jobs done offline"), _jobs));
        _tabs.TabPages.Add(Page(T("Карта", "Map"), _map));
        _tabs.TabPages.Add(Page(T("Статистика", "Statistics"), stats));
        _tabs.TabPages.Add(Page(T("Графики", "Charts"), charts));
        _tabs.TabPages.Add(Page(T("Прогноз", "Forecast"), forecast));
        _warnPage.Text = T("Предупреждения", "Warnings");
        _warnPage.Controls.Add(_warnings);
        _tabs.TabPages.Add(_warnPage);
        _planPage.Text = T("Что запишет синхронизация", "What the sync will write");
        _planPage.Controls.Add(_plan);
        _tabs.TabPages.Add(_planPage);
        _tabs.TabPages.Add(Page(T("Журнал", "Log"), _log));
        _tabs.TabPages.Add(Page(T("Моды", "Mods"), mods));
        _tabs.SelectedIndexChanged += (_, _) => { if (_tabs.SelectedTab == _planPage) UpdatePlan(); FitTabs(); };
        static TabPage Page(string title, Control c) { var p = new TabPage(title) { BackColor = Theme.Window }; p.Controls.Add(c); return p; }
    }

    SplitContainer? _body;
    int? _bodyNormal;

    // the map, charts and forecast want room: their tabs take most of the window, the others give it back
    void FitTabs()
    {
        if (_body is not { Height: > 400 } b) return;
        var title = _tabs.SelectedTab?.Text;
        bool big = title == T("Карта", "Map") || title == T("Графики", "Charts") || title == T("Прогноз", "Forecast") || title == T("Моды", "Mods");
        try
        {
            if (big)
            {
                _bodyNormal ??= b.SplitterDistance;
                b.SplitterDistance = Math.Max(160, (int)(b.Height * 0.32));
            }
            else if (_bodyNormal is { } n) { b.SplitterDistance = n; _bodyNormal = null; }
        }
        catch (InvalidOperationException) { }
    }

    void BuildSettingsMenu()
    {
        var offline = new ToolStripMenuItem(T("Водители берут новые рейсы, пока игра закрыта (оплата — оценка OCS)", "Drivers take new jobs while the game is closed (pay is OCS's estimate)"));
        var game = new ToolStripMenuItem(T("После одной доставки водитель ждёт, пока вы не запустите игру (платит только игра)", "After one delivery a driver waits until you start the game (only the game pays)"));
        void SyncPolicy()
        {
            offline.Checked = _svc.Settings.Policy == NextJobPolicy.Offline;
            game.Checked = !offline.Checked;
        }
        void SetPolicy(NextJobPolicy pol)
        {
            _svc.Settings.Policy = pol;
            _store.SetMeta("policy", pol.ToString());
            SyncPolicy();
            RefreshState();
        }
        offline.Click += (_, _) => SetPolicy(NextJobPolicy.Offline);
        game.Click += (_, _) => SetPolicy(NextJobPolicy.GameOnly);
        SyncPolicy();

        var notify = new ToolStripMenuItem(T("Уведомления в трее", "Tray notifications")) { Checked = Notifications, CheckOnClick = true };
        notify.CheckedChanged += (_, _) => Notifications = notify.Checked;
        var autostart = new ToolStripMenuItem(T("Запускать вместе с Windows (в трее)", "Start with Windows (in tray)")) { Checked = Autostart, CheckOnClick = true };
        autostart.CheckedChanged += (_, _) => Autostart = autostart.Checked;

        var lang = new ToolStripMenuItem(T("Язык интерфейса", "Interface language"));
        var ru = new ToolStripMenuItem("Русский") { Checked = !English };
        var en = new ToolStripMenuItem("English") { Checked = English };
        ru.Click += (_, _) => SwitchLanguage(false);
        en.Click += (_, _) => SwitchLanguage(true);
        lang.DropDownItems.AddRange([ru, en]);

        _settingsMenu.Items.AddRange([
            new ToolStripMenuItem(T("Как это работает…", "How it works…"), null, (_, _) => ShowWelcome()), new ToolStripSeparator(),
            offline, game, new ToolStripSeparator(), notify, autostart, lang,
            new ToolStripMenuItem(T("Запуск через Steam…", "Start from Steam…"), null, (_, _) => AskSteamOption(always: true)),
            new ToolStripSeparator(),
            new ToolStripMenuItem(T("Восстановить из резервной копии…", "Restore from a backup…"), null, (_, _) => ShowBackups()),
            new ToolStripMenuItem(T("Открыть папку резервных копий", "Open backups folder"), null, (_, _) => OpenFolder(Path.Combine(Path.GetDirectoryName(Store.DefaultPath)!, "backups"))),
            new ToolStripMenuItem(T("Открыть папку профиля", "Open profile folder"), null, (_, _) => { if (Selected is { } p) OpenFolder(p.Dir); }),
            new ToolStripSeparator(),
            _updateItem,
            new ToolStripMenuItem(T("О программе…", "About…"), null, (_, _) => { using var f = new AboutForm(); f.ShowDialog(this); }),
            new ToolStripMenuItem(T("Выход", "Exit"), null, (_, _) => ExitApp()),
        ]);
        _updateItem.Click += (_, _) => { if (_update != null) OfferUpdate(_update); else CheckUpdates(manual: true); };
    }

    readonly ToolStripMenuItem _updateItem = new(T($"Проверить обновления (версия {Updater.CurrentText})", $"Check for updates (version {Updater.CurrentText})"));
    Release? _update;

    async void CheckUpdates(bool manual)
    {
        if (Updater.Repo == null)
        {
            if (manual) MessageBox.Show(this, T("В этой сборке обновления не настроены.", "Updates are not set up in this build."), "OCS");
            return;
        }
        try
        {
            var r = await Updater.Latest();
            _store.SetMeta("update_check", DateTime.UtcNow.ToString("O"));
            if (r == null || r.Version <= Updater.Current)
            {
                if (manual) MessageBox.Show(this, T($"У вас последняя версия ({Updater.CurrentText}).", $"You have the latest version ({Updater.CurrentText})."), "OCS");
                return;
            }
            _update = r;
            _updateItem.Text = T($"Обновить до {r.Tag}…", $"Update to {r.Tag}…");
            if (manual) OfferUpdate(r);
            else if (Notifications)
                _tray.ShowBalloonTip(5000, "OCS", T($"Доступна версия {r.Tag}: Настройки → «Обновить до {r.Tag}».", $"Version {r.Tag} is available: Settings → \"Update to {r.Tag}\"."), ToolTipIcon.Info);
        }
        catch (Exception ex)
        {
            if (manual) MessageBox.Show(this, T("Не удалось проверить обновления: ", "Could not check for updates: ") + ex.Message, "OCS");
        }
    }

    async void OfferUpdate(Release r)
    {
        if (_busy) return;
        bool install = Updater.CanInstall && r.ZipUrl != null;
        var text = T($"Доступна OCS {r.Tag} (у вас {Updater.CurrentText}).", $"OCS {r.Tag} is available (you have {Updater.CurrentText}).") +
                   (r.Notes.Length > 0 ? "\n\n" + Trunc(r.Notes.Trim(), 700) : "") + "\n\n" +
                   (install ? T("Скачать и установить? OCS перезапустится.", "Download and install? OCS restarts.") : T("Открыть страницу релиза?", "Open the release page?"));
        if (MessageBox.Show(this, text, T("Обновление", "Update"), MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        if (!install)
        {
            Process.Start(new ProcessStartInfo(r.Page) { UseShellExecute = true });
            return;
        }
        _busy = true;
        try
        {
            ShowBusy(T("Скачиваю обновление…", "Downloading the update…"));
            await Updater.Install(r, new Progress<double>(p => ShowBusy(T($"Скачиваю обновление… {p:P0}", $"Downloading the update… {p:P0}"))));
            ExitApp();
        }
        catch (Exception ex)
        {
            HideBusy();
            MessageBox.Show(this, T("Обновление не удалось: ", "The update failed: ") + ex.Message, "OCS", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally { _busy = false; }
    }

    void ShowBackups()
    {
        if (Selected is not { Cloud: false } p)
        {
            MessageBox.Show(this, T("Выберите локальный профиль.", "Pick a local profile first."), "OCS");
            return;
        }
        using var f = new BackupsForm(_svc, p);
        f.ShowDialog(this);
        if (f.Restored) RefreshState();
    }

    void ShowWelcome()
    {
        using var w = new WelcomeForm();
        w.ShowDialog(this);
        _store.SetMeta("welcome", "1");
        AskSteamOption();
    }

    const string SteamOptionDoneKey = "steam_option_done";
    bool _steamAsked, _steamWanted;

    // Without the Steam launch option, starting the game from Steam loses the offline time, so OCS asks for it once
    // a session until the player says it is pasted. After that it asks again only when Steam's own settings,
    // saved since, show the line missing or pointing at another OCS.
    void AskSteamOption(bool always = false)
    {
        if (!always)
        {
            // while the window is busy or another dialog is open, it asks once that is over (see RefreshState)
            _steamWanted = true;
            if (_steamAsked || _busy || !Visible || OwnedForms.Any(f => f.Visible)) return;
        }
        _steamAsked = true;
        var (state, changed) = SteamConfig.Check(Application.ExecutablePath);
        if (!always)
        {
            if (state == LaunchOptionState.Set) return;
            if (DateTime.TryParse(_store.Meta(SteamOptionDoneKey), null, System.Globalization.DateTimeStyles.RoundtripKind, out var done)
                && state != LaunchOptionState.OtherPath && !(state == LaunchOptionState.Missing && changed > done)) return;
        }
        using var f = new SteamOptionForm(state);
        if (f.ShowDialog(this) == DialogResult.OK) _store.SetMeta(SteamOptionDoneKey, DateTime.UtcNow.ToString("O"));
    }

    // the game started without a sync makes a new save, and the offline time counted so far is dropped
    void StartWithoutSync()
    {
        if (_state is { CanSync: true, ElapsedMinutes: > 0 } st && MessageBox.Show(this,
                T($"Запустить без синхронизации? Офлайн-прогресс за {LauncherService.FormatSpan(st.ElapsedMinutes)} не попадёт в игру, а после выхода из игры отсчёт начнётся заново.",
                  $"Start without syncing? {LauncherService.FormatSpan(st.ElapsedMinutes)} of offline progress won't reach the game, and counting starts over when you quit."),
                T("Запуск без синхронизации", "Start without sync"), MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK) return;
        LauncherService.LaunchGame();
    }

    void OpenFromTray()
    {
        ShowWindow();
        BeginInvoke(() => AskSteamOption());
    }

    void SwitchLanguage(bool english)
    {
        if (english == English) return;
        _store.SetMeta("ui_lang", english ? "en" : "ru");
        Process.Start(new ProcessStartInfo(Application.ExecutablePath, "--restart") { UseShellExecute = false });
        ExitApp();
    }

    void BuildTray()
    {
        _tray.ContextMenuStrip = _trayMenu;
        _tray.DoubleClick += (_, _) => OpenFromTray();
        _tray.BalloonTipClicked += (_, _) => ShowWindow();
        _trayMenu.Opening += (_, _) => FillTrayMenu();
        FillTrayMenu();
    }

    void FillTrayMenu()
    {
        _trayMenu.Items.Clear();
        var st = _state;
        ToolStripMenuItem Info(string text) => new(text) { Enabled = false };
        if (st == null) _trayMenu.Items.Add(Info(T("Профиль не выбран", "No profile selected")));
        else if (st.GameRunning) _trayMenu.Items.Add(Info(T("ETS2 запущена — водители работают в игре", "ETS2 is running — drivers work in the game")));
        else if (st.Sim is { } sim)
        {
            var (driving, resting, idle) = Counts(sim);
            _trayMenu.Items.Add(Info(T($"Офлайн {LauncherService.FormatSpan(st.ElapsedMinutes)}", $"Offline {LauncherService.FormatSpan(st.ElapsedMinutes)}")));
            _trayMenu.Items.Add(Info(T($"В пути {driving} · отдыхают {resting} · свободны {idle}", $"Driving {driving} · resting {resting} · idle {idle}")));
            _trayMenu.Items.Add(Info(T($"Прибыль офлайн: {Signed(sim.EstimatedNet)} (оценка)", $"Offline profit: {Signed(sim.EstimatedNet)} (estimate)")));
            var drivers = new ToolStripMenuItem(T("Водители", "Drivers"));
            foreach (var d in sim.Drivers)
            {
                var v = _views.GetValueOrDefault(d.Driver.Id);
                var line = v == null ? DriverName(d.Driver.Id)
                    : v.Route != null ? $"{v.Title} — {v.State.ToLowerInvariant()}, {v.Route}{(v.Progress is { } pr ? $", {pr:P0}" : "")}{(v.Delivery is { } dl ? $", {T("доставка", "delivery")} {When(dl)}" : "")}"
                    : $"{v.Title} — {v.State.ToLowerInvariant()}{(v.Note.Length > 0 ? $" ({Trunc(v.Note, 40)})" : "")}";
                var id = d.Driver.Id;
                drivers.DropDownItems.Add(line, null, (_, _) => { ShowWindow(); SelectDriver(id); });
            }
            _trayMenu.Items.Add(drivers);
            if (st.Advices.Count > 0)
            {
                var warn = new ToolStripMenuItem(T($"Предупреждения ({st.Advices.Count})", $"Warnings ({st.Advices.Count})"));
                foreach (var a in st.Advices) warn.DropDownItems.Add(Trunc(Advice(a), 90), null, (_, _) => { ShowWindow(); _tabs.SelectedTab = _warnPage; });
                _trayMenu.Items.Add(warn);
            }
        }
        else if (st.Blocker != null) _trayMenu.Items.Add(Info(Trunc(st.Blocker, 70)));

        _trayMenu.Items.Add(new ToolStripSeparator());
        _trayMenu.Items.Add(new ToolStripMenuItem(T("Открыть", "Open"), null, (_, _) => OpenFromTray()) { Font = Theme.Bold });
        _trayMenu.Items.Add(new ToolStripMenuItem(T("Синхронизировать и запустить ETS2", "Sync and start ETS2"), null, async (_, _) => { ShowWindow(); await PlayClicked(); }) { Enabled = !_busy && st is { GameRunning: false, Profile.Connected: true } });
        _trayMenu.Items.Add(new ToolStripMenuItem(T("Только синхронизировать", "Sync only"), null, async (_, _) => { ShowWindow(); await SyncClicked(false); }) { Enabled = !_busy && st?.CanSync == true });
        _trayMenu.Items.Add(new ToolStripMenuItem(T("Запустить ETS2 без синхронизации", "Start ETS2 without sync"), null, (_, _) => StartWithoutSync()) { Enabled = st is { GameRunning: false } });
        _trayMenu.Items.Add(new ToolStripMenuItem(T("Перечитать сохранение", "Re-read the save"), null, (_, _) => RefreshState()));
        _trayMenu.Items.Add(new ToolStripSeparator());
        var notify = new ToolStripMenuItem(T("Уведомления", "Notifications")) { Checked = Notifications, CheckOnClick = true };
        notify.CheckedChanged += (_, _) => Notifications = notify.Checked;
        var auto = new ToolStripMenuItem(T("Запускать вместе с Windows", "Start with Windows")) { Checked = Autostart, CheckOnClick = true };
        auto.CheckedChanged += (_, _) => Autostart = auto.Checked;
        _trayMenu.Items.AddRange([notify, auto, new ToolStripSeparator(), new ToolStripMenuItem(T("Выход", "Exit"), null, (_, _) => ExitApp())]);
    }

    void SetTrayIcon(Color dot)
    {
        if (_trayDot == dot) return;
        _trayDot = dot;
        var old = _tray.Icon;
        _tray.Icon = AppIcon.Create(32, dot);
        old?.Dispose();
    }

    void UpdateTray(LauncherState? st)
    {
        string tip;
        if (st == null) { SetTrayIcon(Theme.Idle); tip = T("OCS · профиль не выбран", "OCS · no profile"); }
        else if (st.GameRunning) { SetTrayIcon(Theme.Idle); tip = T("OCS · ETS2 запущена", "OCS · ETS2 is running"); }
        else if (st.Blocker != null) { SetTrayIcon(Theme.Accent); tip = "OCS · " + st.Blocker; }
        else if (st.Sim is { } sim)
        {
            SetTrayIcon(st.Advices.Count > 0 ? Theme.Accent : Theme.Driving);
            var (driving, resting, _) = Counts(sim);
            tip = T($"OCS · офлайн {LauncherService.FormatSpan(st.ElapsedMinutes)} · в работе {driving + resting}/{sim.Drivers.Count} · {Signed(sim.EstimatedNet)}",
                    $"OCS · offline {LauncherService.FormatSpan(st.ElapsedMinutes)} · working {driving + resting}/{sim.Drivers.Count} · {Signed(sim.EstimatedNet)}");
        }
        else { SetTrayIcon(Theme.Idle); tip = "OCS"; }
        _tray.Text = Trunc(tip, 127);
    }

    void Notify(LauncherState st)
    {
        if (st.Sim is not { } sim || st.Period == null) return;
        bool fresh = _notifiedPeriod != st.Period.Id;
        var lines = new List<string>();
        foreach (var d in sim.Drivers)
        {
            int jobs = d.Outcome == DriverOutcome.NativeDeliveredByGame ? 0 : d.Completed.Count;
            var prev = _notified.GetValueOrDefault(d.Driver.Id);
            if (!fresh)
            {
                foreach (var j in d.Completed.Skip(prev.Jobs).Take(Math.Max(0, jobs - prev.Jobs)))
                    lines.Add(j.Empty
                        ? T($"{DriverName(d.Driver.Id)} вернулся порожняком {City(j.Offer.SourceCity)} → {City(j.Offer.TargetCity)} · {Signed(j.Pay.Net)}",
                            $"{DriverName(d.Driver.Id)} drove home empty {City(j.Offer.SourceCity)} → {City(j.Offer.TargetCity)} · {Signed(j.Pay.Net)}")
                        : T($"{DriverName(d.Driver.Id)} доставил {City(j.Offer.SourceCity)} → {City(j.Offer.TargetCity)} · {Signed(j.Pay.Net)}",
                                $"{DriverName(d.Driver.Id)} delivered {City(j.Offer.SourceCity)} → {City(j.Offer.TargetCity)} · {Signed(j.Pay.Net)}"));
                foreach (var g in d.Gains.Skip(prev.Gains))
                    lines.Add(T($"{DriverName(d.Driver.Id)}: новый уровень, «{DriverSkills.Name(g.Skill)}» {g.NewRank}",
                                $"{DriverName(d.Driver.Id)}: level up, \"{DriverSkills.Name(g.Skill)}\" {g.NewRank}"));
            }
            _notified[d.Driver.Id] = (jobs, d.Gains.Count);

            // a driver who has just run out of work
            bool idle = StateOf(d, sim).State == DriverState.Idle && d.Outcome != DriverOutcome.Unchanged;
            if (!idle) _notifiedIdle.Remove(d.Driver.Id);
            else if (_notifiedIdle.Add(d.Driver.Id) && !fresh)
                lines.Add(T($"{DriverName(d.Driver.Id)} без работы в {City(d.CityAtEnd)}" + (d.NoJobs ? " — нет подходящих грузов" : ""),
                            $"{DriverName(d.Driver.Id)} has no work in {City(d.CityAtEnd)}" + (d.NoJobs ? " — no suitable jobs" : "")));
        }
        foreach (var a in st.Advices)
            if (_notifiedAdvice.Add(a.Text) && !fresh) lines.Add(Advice(a));
        if (NegativeIn() is { } neg && _notifiedAdvice.Add($"forecast-negative:{st.Period.Id}")) lines.Add(NegativeText(neg));
        _notifiedPeriod = st.Period.Id;
        if (lines.Count > 0 && Notifications && !Visible)
            _tray.ShowBalloonTip(5000, T("Компания работает", "The company is working"),
                string.Join("\n", lines.Take(4)) + (lines.Count > 4 ? T($"\n… ещё {lines.Count - 4}", $"\n… {lines.Count - 4} more") : ""), ToolTipIcon.Info);
    }

    bool Notifications
    {
        get => _store.Meta("notify") != "0";
        set => _store.SetMeta("notify", value ? "1" : "0");
    }

    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string RunName = "OCS Launcher";

    static bool Autostart
    {
        get { using var k = Registry.CurrentUser.OpenSubKey(RunKey); return k?.GetValue(RunName) is string; }
        set
        {
            using var k = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value) k.SetValue(RunName, $"\"{Application.ExecutablePath}\" --tray");
            else k.DeleteValue(RunName, false);
        }
    }

    ProfileInfo? Selected => _profile.SelectedItem as ProfileInfo;

    void LoadProfiles()
    {
        var list = _svc.Profiles();
        var remembered = _store.Meta("profile");
        _profile.Items.Clear();
        foreach (var p in list) _profile.Items.Add(p);
        var pick = list.FirstOrDefault(p => p.Dir == remembered) ?? list.FirstOrDefault(p => p.Connected) ?? list.FirstOrDefault();
        if (pick != null) _profile.SelectedItem = pick; else RefreshState();
    }

    void Tick()
    {
        if (_busy) return;
        bool running = SafeIo.GameRunning();
        if (_wasRunning != running && !_firstRefresh)
        {
            _store.Log(Selected?.Dir, running ? T("ETS2 запущена, офлайн-симуляция на паузе", "ETS2 started, offline simulation paused")
                                              : T("ETS2 закрыта, офлайн-симуляция продолжается", "ETS2 closed, offline simulation continues"));
            if (Notifications)
                _tray.ShowBalloonTip(4000, "OCS", running ? T("ETS2 запущена — водители работают в игре.", "ETS2 started — drivers work in the game.")
                                                          : T("ETS2 закрыта — компания продолжает работать.", "ETS2 closed — the company keeps working."), ToolTipIcon.Info);
        }
        _wasRunning = running;
        RefreshState();
    }

    // reading the save and the sim run off the UI thread
    async void RefreshState()
    {
        if (_busy) { _refreshAgain = true; return; }
        _busy = true;
        bool first = _firstRefresh;
        if (first) ShowBusy(T("Читаю сохранение и данные игры…", "Reading the save and game data…"));
        var p = Selected;
        try
        {
            var modsDue = p != null && (_modsRead.Dir != p.Dir || DateTime.UtcNow - _modsRead.At > TimeSpan.FromMinutes(5));
            var (state, cur, custom, stats, fc, mods) = await Task.Run(() =>
            {
                var cur = Currency.Euro;
                LauncherState? s = null;
                IReadOnlyDictionary<string, Store.DriverCustom> c = new Dictionary<string, Store.DriverCustom>();
                IReadOnlyList<ForecastPoint> f = [];
                IReadOnlyList<ModInfo>? m = null;
                if (p != null)
                {
                    _svc.UseLanguageOf(p);
                    cur = _svc.CurrencyOf(p);
                    s = _svc.Refresh(p, DateTime.UtcNow);
                    c = _store.DriverCustoms(p.Dir);
                    f = _svc.Forecast(s, [0, 1, 2, 3, 4, 5, 6, 7]);
                    if (modsDue) m = _svc.ModsOf(p);
                }
                return (s, cur, c, s == null ? null : GatherStats(s), f, m);
            });
            _state = state;
            _cur = cur;
            _custom = custom;
            _stats = stats;
            _fc = fc;
            if (mods != null) { _modList = mods; _modsRead = (p!.Dir, DateTime.UtcNow); }
            if (_firstRefresh) { _wasRunning = _state?.GameRunning ?? false; _firstRefresh = false; }
            Render(_state);
            UpdateTray(_state);
            if (_state != null) Notify(_state);
        }
        catch (Exception ex)
        {
            _state = null;
            ShowAlert(T("Ошибка: ", "Error: ") + ex.Message);
        }
        finally
        {
            _busy = false;
            HideBusy();
        }
        if (_refreshAgain) { _refreshAgain = false; RefreshState(); }
        else if (_steamWanted && !_steamAsked) BeginInvoke(() => AskSteamOption());
    }

    StatsData GatherStats(LauncherState st)
    {
        var synced = _store.Deliveries(st.Profile.Dir);
        var current = new List<(string Driver, DateTime Done, int Km, long Net, long Xp, bool Empty)>();
        if (st.Sim is { } sim)
            foreach (var d in sim.Drivers.Where(d => d.Outcome != DriverOutcome.NativeDeliveredByGame))
                foreach (var j in d.Completed)
                    current.Add((d.Driver.Id, st.RealTime(j.Schedule.End) ?? DateTime.Now, j.Offer.DistanceKm, j.Pay.Net, j.Xp, j.Empty));
        var all = synced.Select(s => (s.Driver, Done: s.DoneUtc.ToLocalTime(), s.Km, s.Net, s.Xp, Empty: s.Cargo.Length == 0)).Concat(current).ToList();
        var days = all.Count == 0 ? [] : Enumerable.Range(0, 14).Select(i => DateTime.Today.AddDays(i - 13))
            .Select(day => (day, all.Where(x => x.Done.Date == day).Sum(x => x.Net))).ToList();
        var drivers = all.GroupBy(x => x.Driver).OrderByDescending(g => g.Sum(x => x.Net))
            .Select(g => (g.Key, g.Count(x => !x.Empty), g.Sum(x => x.Km), g.Sum(x => x.Net), g.Sum(x => x.Xp))).ToList();

        var logNet = new Dictionary<string, long>();
        if (st.Sim != null && _svc.Snapshot(st) is { } snap)
            foreach (var d in st.Sim.Drivers)
            {
                var log = snap.Doc.ById(snap.Doc.ById(d.Driver.Id)?.Get("profit_log") ?? "");
                logNet[d.Driver.Id] = log?.GetArray("stats_data").Select(snap.Doc.ById).OfType<SiiUnit>()
                    .Sum(e => e.GetLong("revenue") - e.GetLong("wage") - e.GetLong("maintenance") - e.GetLong("fuel")) ?? 0;
            }
        return new StatsData(days, drivers, logNet, _store.Checks(st.Profile.Dir, pendingOnly: false), _svc.CalibratedOn(st));
    }

    async void UpdatePlan()
    {
        var st = _state;
        if (st?.Sim is not { HasChanges: true } || st.GameRunning) { _plan.Text = T("Нечего синхронизировать.", "Nothing to sync."); return; }
        _plan.Text = T("Считаю…", "Working it out…");
        try
        {
            var (outp, _) = await Task.Run(() => _svc.Preview(st));
            _plan.Text = T($"Баланс {Money(outp.MoneyBefore)} → {Money(outp.MoneyAfter)}\r\n", $"Balance {Money(outp.MoneyBefore)} → {Money(outp.MoneyAfter)}\r\n") +
                         T($"Изменений полей: {outp.Editor.ChangedFields.Count}, новых записей: {outp.Editor.AddedUnits.Count}, удалено: {outp.Editor.RemovedUnits.Count}\r\n\r\n",
                           $"Changed fields: {outp.Editor.ChangedFields.Count}, new units: {outp.Editor.AddedUnits.Count}, removed: {outp.Editor.RemovedUnits.Count}\r\n\r\n") +
                         string.Join("\r\n", outp.Summary.Select(Summary));
        }
        catch (Exception ex) { _plan.Text = T("Проверка синхронизации не прошла:\r\n", "Sync check failed:\r\n") + ex.Message; }
    }

    void ShowAlert(string? text)
    {
        _alert.Visible = !string.IsNullOrEmpty(text);
        _alertText.Text = text ?? "";
    }

    void Render(LauncherState? st)
    {
        var selected = _grid.CurrentRow?.Tag as string;
        _grid.Rows.Clear();
        _jobs.Items.Clear();
        _warnings.Items.Clear();
        _views.Clear();
        _original = st?.Profile is { Connected: true } cp ? _svc.OriginalOf(cp) : null;
        _copy = st?.Profile is { Connected: false } op ? _svc.CopyOf(op) : null;
        _link.Visible = _original != null;
        _link.Text = _original != null ? T($"Оригинал: {_original.Name}", $"Original: {_original.Name}") : "";
        _connect.Visible = st?.Profile is { Connected: false };
        _connect.Text = _copy != null ? T($"Открыть «{_copy.Name}»", $"Open \"{_copy.Name}\"")
            : st?.Profile.Cloud == true ? T($"Создать «{ProfileSync.Prefix}{st.Profile.Name}»", $"Create \"{ProfileSync.Prefix}{st.Profile.Name}\"")
            : T("Подключить профиль", "Connect profile");
        _status.Text = T($"Обновлено {DateTime.Now:HH:mm:ss}", $"Updated {DateTime.Now:HH:mm:ss}") +
            (st?.Base is { } b ? T($"   ·   отсчёт от сохранения «{b.Slot}», игровое время {SaveSnapshot.FormatGameTime(b.GameTime)}",
                                   $"   ·   base: save \"{b.Slot}\", game time {SaveSnapshot.FormatGameTime(b.GameTime)}") : "") +
            $"   ·   {_svc.Defs.Source}   ·   {T("валюта", "currency")} {_cur.Code}" +
            (st?.LastSyncLoaded switch
            {
                true => T("   ·   прошлая синхронизация загружена в игре", "   ·   last sync was loaded in the game"),
                false => T("   ·   прошлую синхронизацию в игре не загружали", "   ·   the last sync was not loaded in the game"),
                _ => "",
            });

        _warnPage.Text = st is { Advices.Count: > 0 } ? T($"Предупреждения ({st.Advices.Count})", $"Warnings ({st.Advices.Count})") : T("Предупреждения", "Warnings");
        RenderMods();
        RenderForecast(st);
        if (st == null) { SetGame(T("Профиль не выбран", "No profile selected"), Theme.Idle); ShowAlert(null); ClearMetrics(); _card.View = null; RenderMap(null); return; }
        if (st.GameRunning) SetGame(T("ETS2 запущена — офлайн-симуляция на паузе", "ETS2 is running — offline simulation paused"), Theme.Idle);
        else if (st.Sim != null) SetGame(T("ETS2 закрыта — компания работает", "ETS2 closed — the company is working"), Theme.Driving);
        else SetGame(T("ETS2 закрыта", "ETS2 closed"), Theme.Accent);

        var alerts = new[] { st.Blocker }.Concat(st.Warnings).Where(s => !string.IsNullOrEmpty(s)).ToList();
        if (st.Advices.Count > 0)
            alerts.Add(T($"{st.Advices.Count} предупр.: {Advice(st.Advices[0])}{(st.Advices.Count > 1 ? " — остальные на вкладке «Предупреждения»" : "")}",
                         $"{st.Advices.Count} warning(s): {Advice(st.Advices[0])}{(st.Advices.Count > 1 ? " — see the Warnings tab" : "")}"));
        if (NegativeIn() is { } neg)
        {
            var text = NegativeText(neg);
            alerts.Add(text);
            _warnings.Items.Add(new ListViewItem(text) { ForeColor = Theme.Warn });
        }
        ShowAlert(string.Join("   ·   ", alerts));
        foreach (var a in st.Advices) _warnings.Items.Add(new ListViewItem(Advice(a)));

        RenderStats();
        LoadLog(st);
        if (st.Sim is not { } sim) { ClearMetrics(); _card.View = null; _plan.Clear(); RenderMap(st); return; }

        var (driving, resting, _) = Counts(sim);
        int done = sim.Drivers.Sum(d => d.Outcome == DriverOutcome.NativeDeliveredByGame ? 0 : d.Completed.Count(j => !j.Empty));
        _mOffline.Value = LauncherService.FormatSpan(st.ElapsedMinutes);
        _mOffline.Note = st.Period != null ? T($"  с {st.Period.StartedUtc.ToLocalTime():dd.MM HH:mm}", $"  since {st.Period.StartedUtc.ToLocalTime():dd.MM HH:mm}") : "";
        _mBusy.Value = T($"{driving + resting} из {sim.Drivers.Count}", $"{driving + resting} of {sim.Drivers.Count}");
        _mBusy.Note = T($"  в пути {driving}, отдых {resting}", $"  driving {driving}, resting {resting}");
        _mJobs.Value = done.ToString(Ru);
        _mNet.Value = Signed(sim.EstimatedNet);
        _mNet.ValueColor = sim.EstimatedNet >= 0 ? Theme.Text : Theme.Warn;
        _mBalance.Value = Money(st.BaseMoney + sim.MoneyChange);
        _mBalance.Note = T($"  сейчас {Money(st.BaseMoney)}", $"  now {Money(st.BaseMoney)}") +
            (sim.Loans is { Payments: > 0 } lp ? T($" · кредиты −{Money(lp.Total)}", $" · loans −{Money(lp.Total)}") : "");

        _slots.Clear();
        foreach (var (id, i) in sim.Drivers.Select(d => d.Driver.Id).Distinct()
                     .OrderBy(id => Portraits.NumberOf(id) is var n and >= 0 ? n : int.MaxValue).ThenBy(id => id, StringComparer.Ordinal).Select((id, i) => (id, i)))
            _slots[id] = i;
        foreach (var d in sim.Drivers)
        {
            var v = BuildView(d, sim, st);
            _views[d.Driver.Id] = v;
            AddRow(d, v);
            foreach (var j in d.Completed) AddJob(d, j);
        }
        if (selected != null) SelectDriver(selected);
        ShowCard();
        RenderMap(st);
        if (_tabs.SelectedTab == _planPage) UpdatePlan();
    }

    // ---- map ----

    // the game minute shown on the map: moves on with the clock between refreshes, but not past the minute the sim reached
    double? MapNow()
    {
        if (_state is not { GameRunning: false, Sim: { } sim, Period: { } period, Base: { } b }) return null;
        double real = b.GameTime + (DateTime.UtcNow - period.StartedUtc).TotalMinutes;
        return Math.Min(real, sim.VirtualNow + 2);
    }

    // The game's own map for the map tab. The first read after a game update takes about half a minute;
    // until it is there (or when the game's files cannot be read) the tab shows the schematic map.
    void LoadGameMap()
    {
        _map.Status = T("Читаю карту из файлов игры…", "Reading the map from the game's files…");
        Task.Run(() =>
        {
            GameMap? world = null;
            Bitmap? backdrop = null;
            try
            {
                var game = GameDefs.FindGameDir();
                if (game != null)
                {
                    var cache = Path.GetDirectoryName(Store.DefaultPath)!;
                    int shown = -1;
                    world = GameMapReader.LoadOrRead(game, cache, (done, all) =>
                    {
                        int pct = done * 100 / Math.Max(1, all);
                        if (pct <= Interlocked.Exchange(ref shown, Math.Max(shown, pct))) return;
                        Post(() => { _map.Status = T($"Читаю карту из файлов игры… {pct}%", $"Reading the map from the game's files… {pct}%"); _map.Invalidate(); });
                    });
                    if (world != null) backdrop = MapBackdrop.Load(game, cache, GameMapReader.Stamp(game));
                }
            }
            catch (Exception e) when (e is not OutOfMemoryException) { world = null; }
            Post(() =>
            {
                _map.Status = world != null ? null : T("Карту игры прочитать не удалось — показана схема.", "The game's map could not be read: this is a schematic one.");
                if (world != null) _map.SetWorld(world, backdrop); else _map.Invalidate();
            });
        });
        void Post(Action a)
        {
            try { if (IsHandleCreated && !IsDisposed) BeginInvoke(a); } catch (InvalidOperationException) { }
        }
    }

    // "company.city" of a job's end, the way the map names the yards
    static string? Yard(string company) => company.Split('.') is { Length: >= 2 } p ? GameMap.CompanyKey(p[^2], p[^1]) : null;

    void RenderMap(LauncherState? st)
    {
        _map.Cities = _svc.Defs.CityNames.Keys.ToList();
        _map.SelectedId = _grid.CurrentRow?.Tag as string;
        _map.Message = st == null ? T("Профиль не выбран", "No profile selected")
            : st.GameRunning ? T("ETS2 запущена — водители сейчас работают в игре. Карта оживёт, когда игра закроется.",
                                 "ETS2 is running — the drivers work in the game now. The map comes alive once the game is closed.")
            : st.Blocker;
        if (st?.Sim is not { } sim) { _map.Trucks = []; return; }
        _map.Trucks = sim.Drivers.Select(d =>
        {
            var v = _views.GetValueOrDefault(d.Driver.Id);
            var job = d.Outcome == DriverOutcome.NativeDeliveredByGame ? null : d.Current ?? d.EmptyRun;
            var (color, dashed) = Theme.DriverColor(_slots.GetValueOrDefault(d.Driver.Id, -1));
            return new MapTruck(d.Driver.Id, v?.Title ?? DriverName(d.Driver.Id), color, v?.State ?? "",
                d.CityAtEnd, d.Driver.Garage.Replace("garage.", ""), job?.Offer.SourceCity, job?.Offer.TargetCity, job?.Schedule,
                job == null ? null : job.Empty ? T("без груза", "no cargo") : _svc.Defs.CargoName(job.Offer.CargoToken), v?.Delivery,
                job == null ? null : Yard(job.Offer.SourceCompany), job == null ? null : Yard(job.Offer.TargetCompany), job?.Offer.FerryMinutes > 0,
                dashed);
        }).ToList();
    }

    // ---- forecast ----

    static int Jobs(SimResult sim) => sim.Drivers.Sum(d => d.Outcome == DriverOutcome.NativeDeliveredByGame ? 0 : d.Completed.Count(j => !j.Empty));
    static int LevelUps(SimResult sim, SkillDefs rules) => sim.Drivers.Sum(d => Math.Max(0, d.SkillsAfter.Level(rules) - d.SkillsBefore.Level(rules)));

    // the first forecast day on which the balance drops below zero, if it is not below zero already
    ForecastPoint? NegativeIn() =>
        _fc.Count > 0 && _fc[0].Balance >= 0 ? _fc.FirstOrDefault(f => f.Days > 0 && f.Balance < 0) : null;

    string NegativeText(ForecastPoint f) =>
        T($"По прогнозу баланс уйдёт в минус через {f.Days} дн. ({Money(f.Balance)}), если не запускать игру" +
          (f.Sim.Loans is { Total: > 0 } l ? $": платежи по кредитам {Money(l.Total)}" : ""),
          $"Forecast: the balance goes below zero in {f.Days} day(s) ({Money(f.Balance)}) if the game stays closed" +
          (f.Sim.Loans is { Total: > 0 } l2 ? $": loan payments {Money(l2.Total)}" : ""));

    void RenderForecast(LauncherState? st)
    {
        _forecast.BeginUpdate();
        _forecastDrivers.BeginUpdate();
        _forecast.Items.Clear();
        _forecastDrivers.Items.Clear();
        var rules = _fc.FirstOrDefault()?.Sim.Skills ?? new SkillDefs();
        if (_fc.Count == 0)
        {
            _forecastNote.Text = st?.GameRunning == true
                ? T("ETS2 запущена — прогноз появится, когда игра закроется.", "ETS2 is running — the forecast appears once the game is closed.")
                : T("Прогноза нет: нужен подключённый профиль с сохранением.", "No forecast: a connected profile with a save is needed.");
        }
        else
        {
            var now = _fc[0];
            _forecastNote.Text = T(
                "Что будет, если не запускать игру: та же симуляция, продолженная вперёд. Грузы будущих дней OCS подбирает сам, " +
                "поэтому чем дальше, тем приблизительнее. Цифры — итог с начала офлайна.",
                "What happens if the game stays closed: the same simulation, run further on. OCS picks the future days' jobs itself, " +
                "so the further out, the rougher. Figures are totals since the offline time began.") +
                (_fc.Any(f => f.Capped) ? T($" После {_svc.Settings.MaxOfflineDays} дн. офлайна расчёт останавливается.",
                                            $" The calculation stops after {_svc.Settings.MaxOfflineDays} days offline.") : "");
            foreach (var f in _fc.Where(f => f.Days is 0 or 1 or 3 or 7))
            {
                var sim = f.Sim;
                var item = new ListViewItem([
                    f.Days == 0 ? T("сейчас", "now") : T($"{f.Days} дн.", $"{f.Days} day(s)"),
                    DateTime.Now.AddDays(f.Days).ToString("dd.MM HH:mm"),
                    Jobs(sim).ToString(Ru), Signed(sim.EstimatedNet), sim.Loans is { Total: > 0 } l ? "−" + Money(l.Total) : "",
                    Money(f.Balance), "+" + sim.Drivers.Sum(d => d.XpGained).ToString("N0", Ru), LevelUps(sim, rules).ToString(Ru)]);
                if (f.Balance < 0) item.ForeColor = Theme.Warn;
                if (f.Days == 0) item.Font = Theme.Bold;
                _forecast.Items.Add(item);
            }
            var last = _fc[^1].Sim;
            foreach (var d in last.Drivers.OrderByDescending(d => d.EstimatedNet))
            {
                var job = d.Current ?? d.EmptyRun;
                var where = job != null
                    ? T($"в рейсе {City(job.Offer.SourceCity)} → {City(job.Offer.TargetCity)}", $"on a job {City(job.Offer.SourceCity)} → {City(job.Offer.TargetCity)}")
                    : d.Outcome == DriverOutcome.NativeDeliveredByGame ? T($"доставил, ждёт запуска игры (оплата при загрузке), {City(d.CityAtEnd)}", $"delivered, waiting for you to start the game (paid on load), {City(d.CityAtEnd)}")
                    : T($"свободен в {City(d.CityAtEnd)}", $"idle in {City(d.CityAtEnd)}") + (d.NoJobs ? T(" — нет подходящих грузов", " — no suitable jobs") : "");
                int lvl0 = d.SkillsBefore.Level(rules), lvl = d.SkillsAfter.Level(rules);
                _forecastDrivers.Items.Add(new ListViewItem([DriverName(d.Driver.Id),
                    (d.Outcome == DriverOutcome.NativeDeliveredByGame ? 0 : d.Completed.Count(j => !j.Empty)).ToString(Ru),
                    Signed(d.EstimatedNet), "+" + d.XpGained.ToString("N0", Ru), lvl > lvl0 ? $"{lvl0}→{lvl}" : lvl.ToString(Ru), where]));
            }
        }
        _forecast.EndUpdate();
        _forecastDrivers.EndUpdate();

        int cappedFrom = _fc.Select((f, i) => (f, i)).FirstOrDefault(x => x.f.Capped, (null!, int.MaxValue)).Item2;
        _balanceChart.Dashed = cappedFrom;
        _balanceChart.Data = _fc.Select(f => (DateTime.Now.AddDays(f.Days), _cur.Convert(f.Balance))).ToList();
        _forecastDayChart.Data = _fc.Count < 2 ? []
            : _fc.Skip(1).Select((f, i) => (DateTime.Today.AddDays(f.Days), _cur.Convert(f.Sim.MoneyChange - _fc[i].Sim.MoneyChange))).ToList();
    }

    // ---- mods ----

    IReadOnlyList<ModInfo>? _modsShown;

    // "1.21.*" … "1.56.*" → "1.21–1.56"
    static string VersionsText(IReadOnlyList<string> versions)
    {
        var clean = versions.Select(v => v.Trim().TrimEnd('*').TrimEnd('.')).Where(v => v.Length > 0).Distinct()
            .OrderBy(v => Version.TryParse(v, out var x) ? x : new Version(0, 0)).ToList();
        return clean.Count switch { 0 => "", <= 3 => string.Join(", ", clean), _ => $"{clean[0]}–{clean[^1]}" };
    }

    void RenderMods()
    {
        if (ReferenceEquals(_modsShown, _modList)) return;
        _modsShown = _modList;
        var version = GameCompat.GameVersion(_svc.GameDocs);
        _mods.BeginUpdate();
        _mods.Items.Clear();
        foreach (var m in _modList)
        {
            var fit = m.FitFor(version);
            var status = !m.Active ? T("не включён", "not active")
                : fit switch
                {
                    ModFit.Fits => T($"подходит к {version}", $"fits {version}"),
                    ModFit.Outdated => T($"сделан для другой версии — в {version} может не работать", $"made for another version — may not work in {version}"),
                    ModFit.Missing => m.Workshop ? T("файлы не найдены — подписка снята или не скачана", "files not found — unsubscribed or not downloaded")
                                                 : T("файл не найден в папке mod", "file not found in the mod folder"),
                    _ => T("версии не указаны — игра его не проверяет", "no versions stated — the game does not check it"),
                };
            if (!m.Active && fit == ModFit.Outdated) status += T(", сделан для другой версии", ", made for another version");
            var item = new ListViewItem([m.Active ? (m.Order + 1).ToString(Ru) : "", m.Name, m.Workshop ? "Workshop" : T("папка mod", "mod folder"),
                VersionsText(m.Compatible), status]) { Tag = m.Path, ToolTipText = string.Join(", ", m.Compatible) };
            item.ForeColor = !m.Active ? Theme.Muted : fit is ModFit.Outdated or ModFit.Missing ? Theme.Warn : Theme.Text;
            _mods.Items.Add(item);
        }
        _mods.EndUpdate();
        var active = _modList.Where(m => m.Active).ToList();
        int bad = active.Count(m => m.FitFor(version) is ModFit.Outdated or ModFit.Missing);
        _modsNote.Text = _modList.Count == 0 ? T("Модов нет или профиль не выбран", "No mods, or no profile selected")
            : T($"ETS2 {version ?? "?"} · включено {active.Count} · с проблемами {bad} · не включены {_modList.Count - active.Count}   (двойной щелчок — открыть папку мода)",
                $"ETS2 {version ?? "?"} · active {active.Count} · with issues {bad} · not active {_modList.Count - active.Count}   (double-click opens the mod's folder)");
    }

    void RenderStats()
    {
        var s = _stats;
        _chart.Data = _historyChart.Data = s?.Days.Select(x => (x.Day, _cur.Convert(x.Net))).ToList() ?? [];
        _driverChart.Data = s?.Drivers.Select(x => (DriverName(x.Driver), _cur.Convert(x.Net))).ToList() ?? [];
        _statDrivers.BeginUpdate();
        _statDrivers.Items.Clear();
        if (s != null)
        {
            foreach (var (driver, jobs, km, net, xp) in s.Drivers)
                _statDrivers.Items.Add(new ListViewItem([DriverName(driver), jobs.ToString(Ru), km.ToString("N0", Ru), Signed(net), "+" + xp.ToString("N0", Ru),
                    s.LogNet.TryGetValue(driver, out var ln) ? Money(ln) : ""]));
            foreach (var (id, net) in s.LogNet.Where(kv => s.Drivers.All(x => x.Driver != kv.Key)))
                _statDrivers.Items.Add(new ListViewItem([DriverName(id), "0", "0", "", "", Money(net)]) { ForeColor = Theme.Muted });
        }
        _statDrivers.EndUpdate();

        var checks = s?.Checks ?? [];
        var done = checks.Where(c => c.Actual != null).ToList();
        _accuracy.BeginUpdate();
        _accuracy.Items.Clear();
        foreach (var c in checks.OrderByDescending(c => c.Id).Take(50))
            _accuracy.Items.Add(new ListViewItem([DriverName(c.Driver), _svc.Defs.CargoName(c.Cargo), Money(c.Estimate),
                c.Actual is { } a ? Money(a) : T("ждём игру", "waiting"),
                c.Actual is { } a2 && a2 != 0 ? $"{(double)(c.Estimate - a2) / Math.Abs(a2):+0%;-0%;0%}" : ""]));
        _accuracy.EndUpdate();
        _accuracyText.Text = done.Count == 0
            ? T("Точность оценки: появится, когда игра оплатит рейсы, записанные OCS", "Estimate accuracy: appears once the game pays jobs written by OCS")
            : T($"Точность оценки: сверено рейсов {done.Count}, в среднем расхождение {MeanError(done):P0}", $"Estimate accuracy: {done.Count} jobs checked, off by {MeanError(done):P0} on average");
        if (s is { CalibratedOn: > 0 })
            _accuracyText.Text += T($"  ·  оценка настроена по рейсам, оплаченным игрой: {s.CalibratedOn}", $"  ·  tuned on {s.CalibratedOn} deliveries the game paid");
    }

    static double MeanError(List<Store.Check> done) =>
        done.Average(c => Math.Abs((double)(c.Estimate - c.Actual!.Value)) / Math.Max(1, Math.Abs(c.Actual!.Value)));

    void LoadLog(LauncherState st)
    {
        _log.BeginUpdate();
        _log.Items.Clear();
        foreach (var (at, text) in _store.RecentLog(st.Profile.Dir))
            _log.Items.Add(new ListViewItem([at.ToLocalTime().ToString("dd.MM HH:mm:ss"), text]));
        _log.EndUpdate();
    }

    void SetGame(string text, Color dot)
    {
        _gameDot = dot;
        _gameStatus.Text = text;
        _gameStatus.Invalidate();
    }

    void ClearMetrics()
    {
        foreach (var m in new[] { _mOffline, _mBusy, _mJobs, _mNet, _mBalance }) { m.Value = "—"; m.Note = ""; }
    }

    DriverView BuildView(DriverPlan d, SimResult sim, LauncherState st)
    {
        var rules = sim.Skills ?? new SkillDefs();
        var (state, stateText, stateColor) = StateOf(d, sim);
        string? route = null, cargo = null;
        int km = 0;
        double? progress = null;
        DateTime? delivery = null;
        var schedule = new List<(DateTime, string, bool)>();
        if ((d.Current ?? d.EmptyRun) is { } cur)
        {
            route = $"{City(cur.Offer.SourceCity)} → {City(cur.Offer.TargetCity)}";
            cargo = cur.Empty ? T("без груза", "no cargo") : _svc.Defs.CargoName(cur.Offer.CargoToken);
            km = cur.Offer.DistanceKm;
            progress = cur.Schedule.Progress(sim.VirtualNow);
            delivery = st.RealTime(cur.Schedule.End);
            if (st.RealTime(cur.Schedule.Start) is { } s0) schedule.Add((s0, T("Начало рейса", "Job start"), true));
            foreach (var e in cur.Schedule.Events)
                if (st.RealTime(e.Time) is { } at)
                    schedule.Add((at, e.Param switch
                    {
                        1 => T("Отдых 9 ч", "Rest 9 h"),
                        2 => T("Снова в пути", "Back on the road"),
                        4 => cur.Empty ? T($"Дома, {City(cur.Offer.TargetCity)}", $"Home, {City(cur.Offer.TargetCity)}")
                                       : T($"Доставка в {City(cur.Offer.TargetCity)}", $"Delivery in {City(cur.Offer.TargetCity)}"),
                        _ => "",
                    }, e.Time <= sim.VirtualNow));
        }
        var note = d.Outcome switch
        {
            DriverOutcome.NewJobInProgress => T("Новый рейс взят офлайн — при синхронизации он появится в игре.", "New job taken offline — it appears in the game after sync."),
            DriverOutcome.NativeInProgress => T("Рейс из игры — продолжается по реальному времени.", "Job from the game — continues in real time."),
            DriverOutcome.NativeDeliveredByGame => T("Доставка состоялась офлайн; оплату сделает игра после загрузки.", "Delivered offline; the game pays it after load."),
            _ when d.EmptyRun != null => T($"Обратного заказа нет, едет домой порожняком. При синхронизации остаётся в {City(d.CityAtEnd)} — дальше решает игра.",
                $"No return job, driving home empty. A sync leaves him in {City(d.CityAtEnd)} — the game decides from there."),
            _ => d.Note,
        };
        return new DriverView(
            DriverName(d.Driver.Id), Num(d.Driver.Id), d.SkillsAfter.Level(rules), d.SkillsBefore.Level(rules), DriverSkills.PolicyName(d.SkillsBefore.Policy),
            City(d.Driver.Garage.Replace("garage.", "")), City(d.CityAtEnd), stateText, stateColor, route, cargo, km, progress, delivery, schedule,
            d.SkillsBefore, d.SkillsAfter, d.Outcome == DriverOutcome.NativeDeliveredByGame ? 0 : d.Completed.Count(j => !j.Empty), Signed(d.EstimatedNet), d.XpGained, note,
            Portraits.For(AvatarOf(d.Driver.Id)));
    }

    static (DriverState State, string Text, Color Color) StateOf(DriverPlan d, SimResult sim)
    {
        if (d.Outcome == DriverOutcome.NativeDeliveredByGame) return (DriverState.Delivered, T("Доставил", "Delivered"), Theme.Driving);
        if (d.Current == null && d.EmptyRun is { } back)
            return back.Schedule.StateAt(sim.VirtualNow).Phase == DriverPhase.Resting
                ? (DriverState.Resting, T("Отдыхает", "Resting"), Theme.Resting)
                : (DriverState.Driving, T("Порожняком домой", "Driving home empty"), Theme.Driving);
        if (d.Current == null) return (DriverState.Idle, T("Свободен", "Idle"), Theme.Idle);
        return d.Current.Schedule.StateAt(sim.VirtualNow).Phase == DriverPhase.Resting
            ? (DriverState.Resting, T("Отдыхает", "Resting"), Theme.Resting)
            : (DriverState.Driving, T("В пути", "Driving"), Theme.Driving);
    }

    static (int Driving, int Resting, int Idle) Counts(SimResult sim)
    {
        int dr = 0, rs = 0, id = 0;
        foreach (var d in sim.Drivers)
            switch (StateOf(d, sim).State)
            {
                case DriverState.Driving: dr++; break;
                case DriverState.Resting: rs++; break;
                default: id++; break;
            }
        return (dr, rs, id);
    }

    void AddRow(DriverPlan d, DriverView v)
    {
        var row = _grid.Rows[_grid.Rows.Add()];
        row.Tag = d.Driver.Id;
        var c = row.Cells;
        c["driver"].Value = v.Title;
        c["driver"].ToolTipText = v.Number;
        c["level"].Value = v.Level > v.LevelBefore ? $"{v.LevelBefore}→{v.Level}" : v.Level.ToString(Ru);
        c["policy"].Value = DriverSkills.PolicyShort(d.SkillsBefore.Policy);
        c["policy"].ToolTipText = T("Приоритет обучения: ", "Training priority: ") + v.Policy;
        c["state"].Value = v.State;
        c["state"].Tag = v.StateColor;
        c["city"].Value = v.City;
        c["city"].ToolTipText = v.City;
        c["route"].Value = v.Route ?? "";
        c["route"].ToolTipText = v.Note;
        c["cargo"].Value = v.Cargo ?? "";
        c["km"].Value = v.Km > 0 ? v.Km.ToString("N0", Ru) : "";
        if (v.Progress is { } pr) c["progress"].Tag = pr;
        c["eta"].Value = v.Delivery is { } dl ? When(dl) : "";
        c["offline"].Value = v.OfflineJobs > 0 ? $"{v.OfflineJobs} · {v.OfflineNetText}" : "";
        if (v.Route == null && d.Outcome == DriverOutcome.Unchanged) row.DefaultCellStyle.ForeColor = Theme.Muted;
    }

    void AddJob(DriverPlan d, OfflineJob j)
    {
        var o = j.Offer;
        bool byGame = d.Outcome == DriverOutcome.NativeDeliveredByGame;
        string how = byGame ? T("игра при загрузке", "game, after load")
            : j.Empty ? T("порожний рейс: только топливо", "empty run: fuel only")
            : j.DamagePct > 0 ? T($"оценка · груз повреждён {j.DamagePct:0.#} %", $"estimate · cargo damage {j.DamagePct:0.#} %")
            : T("оценка", "estimate");
        _jobs.Items.Add(new ListViewItem([
            DriverName(d.Driver.Id), $"{City(o.SourceCity)} → {City(o.TargetCity)}", j.Empty ? T("без груза", "no cargo") : _svc.Defs.CargoName(o.CargoToken),
            o.DistanceKm.ToString("N0", Ru),
            Money(j.Pay.Revenue), Money(j.Pay.Wage), Money(j.Pay.Maintenance), Money(j.Pay.Fuel), Money(j.Pay.Net),
            byGame ? T("игра", "game") : j.Empty ? "" : "+" + j.Xp.ToString("N0", Ru), string.Join(", ", j.Skills.Select(DriverSkills.Name)), how,
        ]));
    }

    void SelectDriver(string id)
    {
        foreach (DataGridViewRow r in _grid.Rows)
            if (r.Tag as string == id) { r.Selected = true; _grid.CurrentCell = r.Cells[0]; break; }
    }

    void ShowCard() => _card.View = _grid.CurrentRow?.Tag is string id ? _views.GetValueOrDefault(id) : null;

    async void OpenEditorWhenReady(string id)
    {
        try
        {
            for (int i = 0; i < 300 && (_busy || _grid.Rows.Count == 0); i++) await Task.Delay(200);
            SelectDriver(id);
            EditDriver();
        }
        catch (Exception) { }
    }

    void EditDriver()
    {
        if (Selected is not { } p || _grid.CurrentRow?.Tag is not string id) return;
        var custom = _custom.GetValueOrDefault(id);
        using var f = new DriverEditForm(Num(id), custom?.Name, custom?.Avatar, Portraits.NumberOf(id));
        if (f.ShowDialog(this) != DialogResult.OK) return;
        _store.SetDriverCustom(p.Dir, id, f.DriverName, f.Avatar);
        RefreshState();
    }

    void ShowLink()
    {
        if (_busy || Selected is not { } copy || _original is not { } original) return;
        _busy = true;
        bool changed;
        try
        {
            using var f = new ProfileLinkForm(_svc, copy, original, _state);
            f.ShowDialog(this);
            changed = f.Changed;
        }
        finally { _busy = false; }
        if (changed) LoadProfiles();
    }

    void SelectProfile(string dir)
    {
        foreach (var item in _profile.Items)
            if (item is ProfileInfo p && p.Dir == dir) { _profile.SelectedItem = item; return; }
    }

    async void CreateCopyClicked(ProfileInfo p)
    {
        if (MessageBox.Show(this, T(
                $"Создать локальную копию «{ProfileSync.Prefix}{p.Name}» и работать с ней?\n\n" +
                $"«{p.Name}» остаётся как есть, OCS его не меняет. Офлайн-прогресс копится в «{ProfileSync.Prefix}{p.Name}»; " +
                $"в любой момент его можно вернуть в «{p.Name}» (ссылка «Оригинал: {p.Name}»), чтобы играть дальше без OCS.",
                $"Create a local copy \"{ProfileSync.Prefix}{p.Name}\" and work with it?\n\n" +
                $"\"{p.Name}\" stays as it is; OCS does not change it. Offline progress builds up in \"{ProfileSync.Prefix}{p.Name}\", " +
                $"and you can move it back to \"{p.Name}\" at any time (the \"Original: {p.Name}\" link) to keep playing without OCS."),
                T("Копия профиля", "Profile copy"), MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
        if (_busy) return;
        _busy = true;
        ProfileInfo? copy = null;
        ShowBusy(T("Копирую профиль…", "Copying the profile…"));
        try { copy = await Task.Run(() => _svc.CreateCopy(p)); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, T("Не удалось", "Failed"), MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        finally { _busy = false; HideBusy(); }
        LoadProfiles();
        if (copy != null) SelectProfile(copy.Dir);
    }

    async void ConnectClicked()
    {
        if (Selected is not { } p) return;
        if (_copy is { } existing) { SelectProfile(existing.Dir); return; }
        if (p.Cloud) { CreateCopyClicked(p); return; }
        if (MessageBox.Show(this, T(
                $"Разрешить OCS записывать в профиль «{p.Name}»?\n\n" +
                "Сначала будет сделана полная копия профиля (все сохранения) в папку резервных копий.\n" +
                "OCS не меняет ваши сохранения: результат пишется в одно своё сохранение «OCS · офлайн …», следующая синхронизация его заменяет. " +
                "Перед каждой записью делается ещё одна копия.",
                $"Allow OCS to write to profile \"{p.Name}\"?\n\n" +
                "A full backup of the profile (all saves) is made first.\n" +
                "OCS never changes your saves: the result goes into one save of its own, \"OCS · offline …\", which the next sync replaces. " +
                "Another backup is made before every write."),
                T("Подключить профиль", "Connect profile"), MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
        if (_busy) return;
        _busy = true;
        ShowBusy(T("Делаю полную копию профиля…", "Backing up the whole profile…"));
        try { await Task.Run(() => _svc.Connect(p)); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, T("Не удалось", "Failed"), MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        finally { _busy = false; HideBusy(); }
        LoadProfiles();
    }

    async Task PlayClicked()
    {
        if (_busy) return;
        if (_state is { CanSync: true }) { if (!await SyncClicked(launch: true)) return; }
        else if (_state is { GameRunning: true }) MessageBox.Show(this, T("ETS2 уже запущена.", "ETS2 is already running."), "OCS");
        else LauncherService.LaunchGame();
    }

    async Task<bool> SyncClicked(bool launch)
    {
        if (_busy || _state is not { CanSync: true } st) return false;
        if (!ConfirmVersion(this, _store, st)) return false;
        _busy = true;
        try
        {
            ShowBusy(T("Готовлю синхронизацию…", "Preparing the sync…"));
            SyncBuilder.Output outp;
            try { (outp, _) = await Task.Run(() => _svc.Preview(st)); }
            catch (Exception ex)
            {
                HideBusy();
                MessageBox.Show(this, ex.Message, T("Синхронизация невозможна", "Cannot sync"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
            HideBusy();
            var summary = T($"Офлайн {LauncherService.FormatSpan(st.ElapsedMinutes)}. Баланс {Money(outp.MoneyBefore)} → {Money(outp.MoneyAfter)}.\n\n",
                            $"Offline {LauncherService.FormatSpan(st.ElapsedMinutes)}. Balance {Money(outp.MoneyBefore)} → {Money(outp.MoneyAfter)}.\n\n") +
                          string.Join("\n", outp.Summary.Take(25).Select(Summary)) + (outp.Summary.Count > 25 ? "\n…" : "");
            if (MessageBox.Show(this, summary + T("\n\nЗаписать сохранение «OCS · офлайн …»", "\n\nWrite the save \"OCS · offline …\"") + (launch ? T(" и запустить ETS2?", " and start ETS2?") : "?"),
                    T("Синхронизация", "Sync"), MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return false;

            ShowBusy(T("Записываю сохранение…", "Writing the save…"));
            try { await Task.Run(() => _svc.Sync(st, DateTime.UtcNow)); }
            catch (Exception ex)
            {
                HideBusy();
                MessageBox.Show(this, ex.Message + T("\n\nИсходные сохранения не изменены.", "\n\nOriginal saves are unchanged."),
                    T("Ошибка синхронизации", "Sync failed"), MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
            HideBusy();
            MessageBox.Show(this, T("Сохранение записано. В игре нажмите «Продолжить»: загрузится «OCS · офлайн …», самое новое сохранение.",
                                    "Save written. In the game press Continue: it loads \"OCS · offline …\", the newest save."),
                T("Готово", "Done"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            if (launch) LauncherService.LaunchGame();
            return true;
        }
        finally
        {
            _busy = false;
            HideBusy();
            RefreshState();
        }
    }

    // an untested game version: fields were checked, still ask once per version
    internal static bool ConfirmVersion(IWin32Window? owner, Store store, LauncherState st)
    {
        if (st.Compat is not { Tested: false } c || store.Meta(LauncherService.CompatKey(c)) == "yes") return true;
        var text = T($"ETS2 {c.GameVersion ?? "?"} (сохранение v{c.SaveVersion ?? "?"}) вышла после последней проверки OCS.\n\n" +
                     "Все поля, которые OCS читает и пишет, на месте, а записанное сохранение будет перечитано и сверено. " +
                     "Резервная копия делается перед записью.\n\nСинхронизировать с этой версией?",
                     $"ETS2 {c.GameVersion ?? "?"} (save v{c.SaveVersion ?? "?"}) came out after OCS was last tested.\n\n" +
                     "Every field OCS reads and writes is in place, and the written save is read back and compared. " +
                     "A backup is taken before writing.\n\nSync with this version?");
        if (MessageBox.Show(owner, text, T("Новая версия игры", "New game version"), MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return false;
        store.SetMeta(LauncherService.CompatKey(c), "yes");
        return true;
    }

    static void OpenFolder(string dir)
    {
        Directory.CreateDirectory(dir);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{dir}\"") { UseShellExecute = true });
    }

    void ShowWindow() { Show(); WindowState = FormWindowState.Normal; Activate(); }

    void ExitApp() { _exiting = true; Close(); }

    void OnClosing(object? sender, FormClosingEventArgs e)
    {
        if (!_exiting && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Hide();
            if (Notifications) _tray.ShowBalloonTip(3000, "OCS", T("OCS работает в трее и следит за игрой.", "OCS keeps running in the tray and watches the game."), ToolTipIcon.Info);
            return;
        }
        _tray.Visible = false;
        _timer.Stop();
        _store.Dispose();
    }

    static readonly CultureInfo Ru = CultureInfo.GetCultureInfo("ru-RU");
    Currency _cur = Currency.Euro;
    string Money(long v) => _cur.Format(v);
    string Signed(long v) => _cur.Format(v, signed: true);
    static string Num(string driverId) => T("№", "#") + driverId.Replace("driver.", "");
    string DriverName(string driverId) => _custom.GetValueOrDefault(driverId)?.Name is { } n ? n : T($"Водитель {Num(driverId)}", $"Driver {Num(driverId)}");
    int AvatarOf(string driverId) => _custom.GetValueOrDefault(driverId)?.Avatar ?? Portraits.NumberOf(driverId);
    string City(string token) => _svc.Defs.CityName(token);
    static string Trunc(string s, int n) => s.Length <= n ? s : s[..(n - 1)] + "…";

    string Advice(Advice a) => a.DriverId != null && _custom.GetValueOrDefault(a.DriverId)?.Name is { } n
        ? a.Text.Replace(Num(a.DriverId), n)
        : a.Text;

    // sync summary lines start with "Driver #108:"; a driver the player named goes by that name
    string Summary(string line)
    {
        var m = System.Text.RegularExpressions.Regex.Match(line, "^" + System.Text.RegularExpressions.Regex.Escape(T("Водитель №", "Driver #")) + @"(\d+):");
        return m.Success && _custom.GetValueOrDefault("driver." + m.Groups[1].Value)?.Name is { } n ? n + line[(m.Length - 1)..] : line;
    }

    static string When(DateTime t)
    {
        var day = (t.Date - DateTime.Today).Days;
        return day switch { 0 => T($"сегодня {t:HH:mm}", $"today {t:HH:mm}"), 1 => T($"завтра {t:HH:mm}", $"tomorrow {t:HH:mm}"), _ => t.ToString("dd.MM HH:mm") };
    }
}
