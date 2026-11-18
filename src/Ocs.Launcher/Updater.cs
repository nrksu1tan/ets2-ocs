using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http.Headers;
using System.Reflection;
using Ocs.Core;

namespace Ocs.Launcher;

// Updates come only from the GitHub releases of the repository set at build time (-p:OcsUpdateRepo=owner/name).
static class Updater
{
    public static string? Repo =>
        Assembly.GetExecutingAssembly().GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "UpdateRepo")?.Value is { Length: > 0 } r && r.Contains('/') ? r : null;

    public static string CurrentText =>
        (Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0").Split('+')[0];

    public static Version Current => ReleaseFeed.ParseVersion(CurrentText) ?? new Version(0, 0, 0);

    // the release exe replaces itself; a dev build only points to the page
    public static bool CanInstall => Path.GetFileName(Application.ExecutablePath).Equals("OCS.exe", StringComparison.OrdinalIgnoreCase);

    static HttpClient Client()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("OCS-updater", CurrentText));
        http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return http;
    }

    public static async Task<Release?> Latest(CancellationToken ct = default)
    {
        if (Repo is not { } repo) return null;
        using var http = Client();
        return ReleaseFeed.Parse(await http.GetStringAsync($"https://api.github.com/repos/{repo}/releases/latest", ct), repo);
    }

    // downloads and unpacks the release, then a small script waits for this process to exit,
    // copies the files over the current folder and starts OCS again
    public static async Task Install(Release r, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        if (r.ZipUrl == null) throw new InvalidOperationException("The release has no Windows zip.");
        var work = Path.Combine(Path.GetTempPath(), "ocs-update-" + r.Version);
        if (Directory.Exists(work)) Directory.Delete(work, true);
        Directory.CreateDirectory(work);
        var zip = Path.Combine(work, "release.zip");

        using (var http = Client())
        using (var resp = await http.GetAsync(r.ZipUrl, HttpCompletionOption.ResponseHeadersRead, ct))
        {
            resp.EnsureSuccessStatusCode();
            long total = resp.Content.Headers.ContentLength ?? r.ZipSize;
            await using var src = await resp.Content.ReadAsStreamAsync(ct);
            await using var dst = File.Create(zip);
            var buf = new byte[81920];
            long done = 0;
            int n;
            while ((n = await src.ReadAsync(buf, ct)) > 0)
            {
                await dst.WriteAsync(buf.AsMemory(0, n), ct);
                done += n;
                if (total > 0) progress?.Report((double)done / total);
            }
        }

        var unpacked = Path.Combine(work, "files");
        ZipFile.ExtractToDirectory(zip, unpacked);
        var exe = Directory.GetFiles(unpacked, "OCS.exe", SearchOption.AllDirectories).FirstOrDefault()
                  ?? throw new InvalidDataException("OCS.exe is not in the downloaded zip.");
        var psi = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe)! };
        psi.ArgumentList.Add("--finish-update");
        psi.ArgumentList.Add(Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        psi.ArgumentList.Add(Path.GetDirectoryName(Application.ExecutablePath)!);
        Process.Start(psi);
    }

    // runs from the unpacked new version: wait for the old OCS to exit, copy this folder over it, start it
    public static int Finish(int oldPid, string targetDir)
    {
        try { using var old = Process.GetProcessById(oldPid); old.WaitForExit(60_000); }
        catch (ArgumentException) { }
        var from = Path.GetDirectoryName(Environment.ProcessPath!)!;
        try
        {
            foreach (var file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
            {
                var dest = Path.Combine(targetDir, Path.GetRelativePath(from, file));
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                for (int attempt = 0; ; attempt++)
                {
                    try { File.Copy(file, dest, overwrite: true); break; }
                    catch (IOException) when (attempt < 30) { Thread.Sleep(1000); }
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(Loc.T($"Не удалось обновить {targetDir}:\n{e.Message}\n\nНовая версия лежит в {from} — скопируйте её вручную.",
                                  $"Could not update {targetDir}:\n{e.Message}\n\nThe new version is in {from} — copy it over by hand."),
                "OCS", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return 1;
        }
        var next = Path.Combine(targetDir, "OCS.exe");
        if (File.Exists(next)) Process.Start(new ProcessStartInfo(next) { UseShellExecute = false, WorkingDirectory = targetDir });
        return 0;
    }
}
