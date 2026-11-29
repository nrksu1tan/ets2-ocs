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

sealed class SteamOptionForm : Form
{
    public SteamOptionForm()
    {
        Text = T("Запуск через Steam", "Start from Steam");
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Theme.Window;
        Font = Theme.Base;
        ClientSize = new Size(720, 230);
        var text = new Label
        {
            AutoSize = false, Location = new Point(16, 14), Size = new Size(688, 110), ForeColor = Theme.Text,
            Text = T("Чтобы офлайн-время подтягивалось само, когда вы запускаете игру из Steam:\n\n" +
                     "1. Steam → Библиотека → Euro Truck Simulator 2 → Свойства → Общие.\n" +
                     "2. В «Параметры запуска» вставьте строку ниже.\n\n" +
                     "Steam будет запускать OCS, он синхронизирует офлайн-период и сам запустит игру. Если синхронизировать нечего, игра просто запустится.",
                     "To have the offline time applied whenever you start the game from Steam:\n\n" +
                     "1. Steam → Library → Euro Truck Simulator 2 → Properties → General.\n" +
                     "2. Paste the line below into \"Launch options\".\n\n" +
                     "Steam then starts OCS, which syncs the offline period and starts the game. With nothing to sync the game just starts."),
        };
        var box = new TextBox { Location = new Point(16, 134), Width = 688, ReadOnly = true, Text = SteamLaunch.LaunchOption };
        var copy = Ui.Primary(T("Копировать", "Copy"));
        copy.Location = new Point(16, 176);
        copy.Click += (_, _) => { Clipboard.SetText(box.Text); copy.Text = T("Скопировано", "Copied"); };
        var close = Ui.Secondary(T("Закрыть", "Close"));
        close.Location = new Point(604, 176);
        close.Click += (_, _) => Close();
        CancelButton = close;
        Controls.AddRange([text, box, copy, close]);
        Theme.Apply(this);
    }
}
