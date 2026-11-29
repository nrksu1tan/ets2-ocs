using static Ocs.Core.Loc;

namespace Ocs.Launcher;

sealed class DriverEditForm : Form
{
    public string? DriverName => string.IsNullOrWhiteSpace(_name.Text) ? null : _name.Text.Trim();
    public int? Avatar { get; private set; }

    readonly int _gameAvatar;
    readonly TextBox _name = new() { Width = 260, Font = Theme.Base };
    readonly PictureBox _preview = new() { Size = new Size(96, 96), SizeMode = PictureBoxSizeMode.Zoom };
    readonly FlowLayoutPanel _gallery = new() { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Theme.Panel, Padding = new Padding(6) };
    readonly Label _loading = new() { AutoSize = true, ForeColor = Theme.Muted, Text = T("Загружаю фото из игры…", "Loading photos from the game…") };
    PictureBox? _selected;
    readonly CancellationTokenSource _cts = new();

    public DriverEditForm(string driverLabel, string? name, int? avatar, int gameAvatar)
    {
        _gameAvatar = gameAvatar;
        Avatar = avatar;
        Text = T($"Водитель {driverLabel}", $"Driver {driverLabel}");
        Font = Theme.Base;
        BackColor = Theme.Window;
        Icon = AppIcon.Create(32);
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        ClientSize = new Size(720, 560);
        MinimumSize = new Size(520, 420);

        _name.Text = name ?? "";
        _name.PlaceholderText = T("Имя (как в игре)", "Name (as in the game)");

        var top = new TableLayoutPanel { Dock = DockStyle.Top, Height = 150, ColumnCount = 2, Padding = new Padding(16, 14, 16, 8) };
        top.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 116));
        top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        var fields = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false };
        fields.Controls.Add(new Label { Text = T("Имя", "Name"), AutoSize = true, ForeColor = Theme.Muted, Margin = new Padding(0, 4, 0, 2) });
        fields.Controls.Add(_name);
        var reset = new LinkLabel { Text = T("Вернуть фото из игры", "Use the game's photo"), AutoSize = true, Margin = new Padding(0, 12, 0, 0), LinkColor = Theme.Accent };
        reset.LinkClicked += (_, _) => Pick(null);
        fields.Controls.Add(reset);
        fields.Controls.Add(new Label
        {
            Text = T("Имена в файлах игры не хранятся — впишите своё, если хотите.", "Names are not stored in the game files — type one if you like."),
            AutoSize = true, ForeColor = Theme.Muted, Margin = new Padding(0, 10, 0, 0),
        });
        top.Controls.Add(_preview, 0, 0);
        top.Controls.Add(fields, 1, 0);

        var caption = new Label { Dock = DockStyle.Top, Height = 26, Padding = new Padding(16, 6, 0, 0), ForeColor = Theme.Muted,
            Text = T("Фото — все портреты водителей из игры", "Photo — every driver portrait in the game") };

        var ok = Ui.Primary(T("Сохранить", "Save"));
        var cancel = Ui.Secondary(T("Отмена", "Cancel"));
        ok.Click += (_, _) => { DialogResult = DialogResult.OK; Close(); };
        cancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };
        var footer = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 48, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(12, 8, 12, 0) };
        footer.Controls.AddRange([ok, cancel]);

        _gallery.Controls.Add(_loading);
        Controls.Add(_gallery);
        Controls.Add(caption);
        Controls.Add(top);
        Controls.Add(footer);
        Theme.Apply(this);
        AcceptButton = ok;
        CancelButton = cancel;

        _preview.Image = Portraits.For(avatar ?? gameAvatar);
        Shown += (_, _) => LoadGallery();
        FormClosed += (_, _) => _cts.Cancel();
    }

    void LoadGallery()
    {
        var token = _cts.Token;
        Task.Run(() =>
        {
            var numbers = Portraits.All();
            Portraits.Preload(numbers, (n, img) =>
            {
                if (token.IsCancellationRequested || img == null) return;
                try { BeginInvoke(() => AddThumb(n, img)); } catch (InvalidOperationException) { }
            });
            try { BeginInvoke(() => _loading.Visible = false); } catch (InvalidOperationException) { }
        }, token);
    }

    void AddThumb(int n, Image img)
    {
        var pb = new PictureBox
        {
            Image = img, Size = new Size(64, 64), SizeMode = PictureBoxSizeMode.Zoom, Margin = new Padding(4), Tag = n,
            Cursor = Cursors.Hand, BackColor = Theme.Panel, Padding = new Padding(2),
        };
        pb.Click += (_, _) => Pick(n);
        if ((Avatar ?? _gameAvatar) == n) Highlight(pb);
        _gallery.Controls.Add(pb);
    }

    void Pick(int? n)
    {
        Avatar = n == _gameAvatar ? null : n;
        _preview.Image = Portraits.For(n ?? _gameAvatar);
        foreach (Control c in _gallery.Controls)
            if (c is PictureBox pb && (int)pb.Tag! == (n ?? _gameAvatar)) { Highlight(pb); return; }
    }

    void Highlight(PictureBox pb)
    {
        if (_selected != null) _selected.BackColor = Theme.Panel;
        _selected = pb;
        pb.BackColor = Theme.Accent;
    }
}
