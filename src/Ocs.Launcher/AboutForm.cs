using System.Diagnostics;
using static Ocs.Core.Loc;

namespace Ocs.Launcher;

// Who made it and where to find them
sealed class AboutForm : Form
{
    public const string Author = "Nursultan (nrksu1tan)";
    public const string Repository = "https://github.com/nrksu1tan/ets2-ocs";
    public const string GitHub = "https://github.com/nrksu1tan";
    public const string Telegram = "https://t.me/nrksu1tan";

    public AboutForm()
    {
        Text = T("О программе", "About");
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Theme.Window;
        Font = Theme.Base;
        Icon = AppIcon.Create(32);
        ClientSize = new Size(520, 316);

        var logo = new PictureBox { Image = AppIcon.Draw(64), Size = new Size(64, 64), Location = new Point(24, 24) };
        var name = new Label { Text = "OCS", Font = Theme.Big, ForeColor = Theme.Text, AutoSize = true, Location = new Point(104, 22) };
        var what = new Label
        {
            Text = T("Офлайн-компания для Euro Truck Simulator 2", "Offline company for Euro Truck Simulator 2"),
            ForeColor = Theme.Text, AutoSize = true, Location = new Point(106, 62),
        };
        var version = new Label
        {
            Text = T($"Версия {Updater.CurrentText}, ранний доступ", $"Version {Updater.CurrentText}, early access"),
            ForeColor = Theme.Muted, AutoSize = true, Location = new Point(106, 84),
        };

        int y = 128;
        Label Caption(string text)
        {
            var l = new Label { Text = text.ToUpperInvariant(), Font = Theme.Caps, ForeColor = Theme.Muted, AutoSize = true, Location = new Point(24, y + 2) };
            return l;
        }
        LinkLabel Link(string text, string url)
        {
            var l = new LinkLabel { Text = text, AutoSize = true, Location = new Point(130, y), LinkColor = Theme.Accent, ActiveLinkColor = Theme.AccentHover };
            l.LinkClicked += (_, _) => Open(url);
            y += 28;
            return l;
        }
        var controls = new List<Control> { logo, name, what, version };
        controls.Add(Caption(T("Автор", "Author")));
        controls.Add(new Label { Text = Author, ForeColor = Theme.Text, AutoSize = true, Location = new Point(130, y) });
        y += 28;
        controls.Add(Caption("Telegram"));
        controls.Add(Link("t.me/nrksu1tan", Telegram));
        controls.Add(Caption("GitHub"));
        controls.Add(Link("github.com/nrksu1tan", GitHub));
        controls.Add(Caption(T("Код и баги", "Code, bugs")));
        controls.Add(Link("github.com/nrksu1tan/ets2-ocs", Repository));

        controls.Add(new Label
        {
            Text = T("Лицензия GPL-2.0. Проект не связан с SCS Software.", "GPL-2.0 licence. Not affiliated with SCS Software."),
            ForeColor = Theme.Muted, Font = Theme.Small, AutoSize = true, Location = new Point(24, ClientSize.Height - 40),
        });
        var close = Ui.Secondary(T("Закрыть", "Close"));
        close.Click += (_, _) => Close();
        CancelButton = close;
        controls.Add(close);
        Controls.AddRange([.. controls]);
        close.Location = new Point(ClientSize.Width - 24 - close.PreferredSize.Width, ClientSize.Height - 46);
        Theme.Apply(this);
    }

    static void Open(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { }
    }
}
