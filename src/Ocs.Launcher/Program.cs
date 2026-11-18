using Ocs.Core;

namespace Ocs.Launcher;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        if (args is ["--finish-update", var pid, var dir] && int.TryParse(pid, out var oldPid))
            return Updater.Finish(oldPid, dir);
        if (args.Length > 0 && args[0] == "--sync")
        {
            ApplicationConfiguration.Initialize();
            return SteamLaunch.Run(args[1..]);
        }
        // one launcher per data folder (a developer copy with OCS_DATA_DIR runs next to the normal one)
        var data = Environment.GetEnvironmentVariable("OCS_DATA_DIR");
        using var single = new Mutex(false, "Local" + System.IO.Path.DirectorySeparatorChar + "OcsLauncher" +
            (string.IsNullOrEmpty(data) ? "" : "-" + Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(System.Text.Encoding.UTF8.GetBytes(data.ToLowerInvariant())))[..12]));
        if (!single.WaitOne(args.Contains("--restart") ? 15000 : 0))
        {
            MessageBox.Show(Loc.T("Лаунчер уже запущен (значок в трее).", "The launcher is already running (tray icon)."), "OCS",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return 0;
        }
        try
        {
            using (var store = new Store(Store.DefaultPath))
                Loc.English = store.Meta("ui_lang") != "ru";
            ApplicationConfiguration.Initialize();
            int tab = Array.IndexOf(args, "--tab") is var i and >= 0 && i + 1 < args.Length && int.TryParse(args[i + 1], out var t) ? t : 0;
            var edit = Array.IndexOf(args, "--edit-driver") is var e and >= 0 && e + 1 < args.Length ? args[e + 1] : null;
            var dialog = Array.IndexOf(args, "--open") is var o and >= 0 && o + 1 < args.Length ? args[o + 1] : null;
            Application.Run(new MainForm(startHidden: args.Contains("--tray")) { StartTab = tab, StartEdit = edit, StartDialog = dialog });
        }
        finally { single.ReleaseMutex(); }
        return 0;
    }
}
