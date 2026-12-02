using System.Diagnostics;
using Ocs.Core;
using static Ocs.Core.Loc;

namespace Ocs.Launcher;

// Steam launch option: "<path>\OCS.exe" --sync %command%
// Steam starts OCS instead of the game; OCS syncs the offline period, then starts the game itself and waits
// for it, so Steam still sees the game as running.
static class SteamLaunch
{
    public static string LaunchOption => $"\"{Application.ExecutablePath}\" --sync %command%";

    public static int Run(string[] gameCommand)
    {
        string? problem = null;
        try { problem = SyncIfNeeded(); }
        catch (Exception e) { problem = e.Message; }
        if (problem != null)
            MessageBox.Show(T($"OCS не смог синхронизировать офлайн-время:\n\n{problem}\n\nИгра запустится с обычными сохранениями.",
                              $"OCS could not sync the offline time:\n\n{problem}\n\nThe game starts with your usual saves."),
                "OCS", MessageBoxButtons.OK, MessageBoxIcon.Warning);

        if (gameCommand.Length == 0)
        {
            MessageBox.Show(T("В параметрах запуска Steam после --sync должно стоять %command%.", "In the Steam launch options --sync must be followed by %command%."),
                "OCS", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return 1;
        }
        var psi = new ProcessStartInfo(gameCommand[0]) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(gameCommand[0]) ?? "" };
        foreach (var a in gameCommand.Skip(1)) psi.ArgumentList.Add(a);
        using var game = Process.Start(psi);
        game?.WaitForExit();
        return game?.ExitCode ?? 1;
    }

    // null when there was nothing to do or the sync went through
    static string? SyncIfNeeded()
    {
        using var store = new Store(Store.DefaultPath);
        English = store.Meta("ui_lang") != "ru";
        var settings = new LauncherSettings();
        if (store.Meta("policy") is { } pol && Enum.TryParse<NextJobPolicy>(pol, out var p)) settings.Policy = p;
        var svc = new LauncherService(store, settings);

        var connected = svc.Profiles().Where(x => x.Connected).ToList();
        var profile = connected.FirstOrDefault(x => x.Dir == store.Meta("profile")) ?? (connected.Count == 1 ? connected[0] : null);
        if (profile == null) return null;
        svc.UseLanguageOf(profile);
        var st = svc.Refresh(profile, DateTime.UtcNow);
        if (!st.CanSync) return null;
        if (!MainForm.ConfirmVersion(null, store, st)) return null;

        Exception? failed = null;
        using var splash = new SplashForm(T($"Синхронизирую {LauncherService.FormatSpan(st.ElapsedMinutes)} офлайн…",
                                            $"Syncing {LauncherService.FormatSpan(st.ElapsedMinutes)} offline…"));
        splash.Shown += async (_, _) =>
        {
            try { await Task.Run(() => svc.Sync(st, DateTime.UtcNow)); }
            catch (Exception e) { failed = e; }
            splash.Close();
        };
        Application.Run(splash);
        return failed?.Message;
    }
}

sealed class SplashForm : Form
{
    public SplashForm(string text)
    {
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.CenterScreen;
        ShowInTaskbar = true;
        TopMost = true;
        Text = "OCS";
        Icon = AppIcon.Create(32);
        BackColor = Theme.Header;
        Size = new Size(420, 96);
        Controls.Add(new Label
        {
            Text = "OCS", ForeColor = Theme.Accent, Font = Theme.Big,
            AutoSize = true, Location = new Point(20, 18),
        });
        Controls.Add(new Label
        {
            Text = text, ForeColor = Theme.HeaderText, Font = Theme.Base, AutoSize = true, Location = new Point(22, 54),
        });
    }
}

// Asks for the Steam launch option and says why it matters. OK: the player says the line is pasted.
sealed class SteamOptionForm : Form
{
    public SteamOptionForm(LaunchOptionState state)
    {
        Text = T("Запуск игры через Steam", "Starting the game from Steam");
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Theme.Window;
        Font = Theme.Base;
        Icon = AppIcon.Create(32);
        ClientSize = new Size(720, 436);
        const int left = 20, width = 680;

        Label Line(string text, Font font, Color color, int top, int height) =>
            new() { AutoSize = false, Location = new Point(left, top), Size = new Size(width, height), Font = font, ForeColor = color, Text = text, UseMnemonic = false };

        var why = Line(T("Зачем это нужно", "Why it matters"), Theme.Title, Theme.Text, 16, 26);
        var whyText = Line(T("Если запустить ETS2 прямо из Steam, игра откроет сохранение без офлайн-рейсов. После первого же сохранения " +
                             "в игре OCS начнёт считать заново, и всё, что водители заработали, пока игра была закрыта (деньги, опыт, " +
                             "доставки), пропадёт.\n\n" +
                             "С этой строкой Steam сначала запускает OCS. Он записывает офлайн-результат и сам запускает игру. " +
                             "Если записывать нечего, игра просто запускается.",
                             "If you start ETS2 straight from Steam, the game opens a save without the offline jobs. As soon as the game " +
                             "saves, OCS starts counting again, and everything your drivers earned while the game was closed (money, " +
                             "experience, deliveries) is lost.\n\n" +
                             "With this line Steam starts OCS first. It writes the offline result and then starts the game. " +
                             "With nothing to write, the game just starts."),
            Theme.Base, Theme.Text, 46, 118);
        var how = Line(T("Как вставить", "How to set it"), Theme.Title, Theme.Text, 172, 26);
        var howText = Line(T("1.  Steam → Библиотека → правой кнопкой по Euro Truck Simulator 2 → Свойства.\n" +
                             "2.  Вкладка «Общие», поле «Параметры запуска»: вставьте строку.",
                             "1.  Steam → Library → right-click Euro Truck Simulator 2 → Properties.\n" +
                             "2.  General tab, \"Launch options\" field: paste the line."),
            Theme.Base, Theme.Text, 202, 44);
        var box = new TextBox { Location = new Point(left, 252), Width = width, ReadOnly = true, Text = SteamLaunch.LaunchOption, Font = Theme.Mono };

        var (status, color) = state switch
        {
            LaunchOptionState.Set => (T("Steam: строка OCS на месте, всё настроено.", "Steam: the OCS line is in place, all set."), Theme.Driving),
            LaunchOptionState.OtherPath => (T("В Steam стоит строка OCS с другим путём: OCS переносили в другую папку. Вставьте строку заново.",
                                              "Steam has an OCS line with another path: OCS was moved to another folder. Paste the line again."), Theme.Warn),
            LaunchOptionState.Missing => (T("В настройках Steam строки OCS пока нет. Steam сохраняет их с задержкой, так что только что вставленная строка может появиться позже.",
                                            "Steam's settings don't have the OCS line yet. Steam saves them with a delay, so a line you just pasted may show up later."), Theme.Warn),
            _ => (T("Настройки Steam не нашлись, проверить строку не получилось.", "Steam's settings were not found, so the line could not be checked."), Theme.Muted),
        };
        var statusText = Line(status, Theme.Base, color, 290, 42);

        var copy = Ui.Primary(T("Копировать строку", "Copy the line"));
        copy.Location = new Point(left, 344);
        copy.Click += (_, _) =>
        {
            try { Clipboard.SetText(box.Text); copy.Text = T("Скопировано", "Copied").ToUpperInvariant(); }
            catch (System.Runtime.InteropServices.ExternalException) { box.Focus(); box.SelectAll(); }
        };
        var open = Ui.Secondary(T("Открыть ETS2 в Steam", "Open ETS2 in Steam"));
        open.Location = new Point(left, 392);
        open.Click += (_, _) =>
        {
            try { Process.Start(new ProcessStartInfo("steam://nav/games/details/" + SteamConfig.Ets2AppId) { UseShellExecute = true }); }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { }
        };
        Controls.AddRange([why, whyText, how, howText, box, statusText, copy, open]);

        if (state == LaunchOptionState.Set)
        {
            var close = Ui.Secondary(T("Закрыть", "Close"));
            close.Click += (_, _) => Close();
            CancelButton = close;
            Controls.Add(close);
            close.Location = new Point(left + width - close.PreferredSize.Width, 392);
        }
        else
        {
            var done = Ui.Secondary(T("Строка вставлена", "The line is pasted"));
            done.Click += (_, _) => { DialogResult = DialogResult.OK; Close(); };
            var later = Ui.Secondary(T("Напомнить позже", "Remind me later"));
            later.Click += (_, _) => Close();
            CancelButton = later;
            Controls.AddRange([done, later]);
            done.Location = new Point(left + width - done.PreferredSize.Width, 344);
            later.Location = new Point(left + width - later.PreferredSize.Width, 392);
        }
        ActiveControl = copy;
        Theme.Apply(this);
    }
}
