using System.Diagnostics;
using Ocs.Core;
using static Ocs.Core.Loc;

namespace Ocs.Launcher;

sealed class BackupsForm : Form
{
    readonly LauncherService _svc;
    readonly ProfileInfo _profile;
    readonly ListView _list = new()
    {
        View = View.Details, FullRowSelect = true, MultiSelect = false, Dock = DockStyle.Fill, BorderStyle = BorderStyle.FixedSingle, Font = Theme.Base,
    };
    readonly Button _restore = Ui.Primary(T("Восстановить", "Restore"));

    public bool Restored { get; private set; }

    public BackupsForm(LauncherService svc, ProfileInfo profile)
    {
        _svc = svc;
        _profile = profile;
        Text = T($"Резервные копии — {profile.Name}", $"Backups — {profile.Name}");
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        BackColor = Theme.Window;
        Font = Theme.Base;
        ClientSize = new Size(640, 400);
        MinimumSize = new Size(520, 300);
        Icon = AppIcon.Create(32);

        var note = new Label
        {
            Dock = DockStyle.Top, Height = 54, ForeColor = Theme.Muted, Padding = new Padding(0, 0, 0, 8),
            Text = T("Файлы из копии возвращаются в профиль поверх текущих; ничего не удаляется, а текущее состояние профиля сначала сохраняется отдельной копией. " +
                     "После восстановления загрузите в игре нужное сохранение.",
                     "Files from the backup go back into the profile over the current ones; nothing is deleted, and the current state of the profile is zipped first. " +
                     "After the restore, load the save you want in the game."),
        };
        _list.Columns.Add(T("Когда", "When"), 130);
        _list.Columns.Add(T("Что", "What"), 170);
        _list.Columns.Add(T("Слоты", "Slots"), 200);
        _list.Columns.Add(T("Размер", "Size"), 80, HorizontalAlignment.Right);
        _list.SelectedIndexChanged += (_, _) => _restore.Enabled = _list.SelectedItems.Count == 1;
        _list.DoubleClick += (_, _) => RestoreSelected();

        _restore.Enabled = false;
        _restore.Click += (_, _) => RestoreSelected();
        var folder = Ui.Secondary(T("Открыть папку", "Open folder"));
        folder.Click += (_, _) =>
        {
            if (_list.Items.Count > 0 && _list.Items[0].Tag is BackupInfo b)
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{b.Path}\"") { UseShellExecute = true });
        };
        var close = Ui.Secondary(T("Закрыть", "Close"));
        close.Click += (_, _) => Close();
        CancelButton = close;

        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 44, FlowDirection = FlowDirection.LeftToRight, Padding = new Padding(0, 8, 0, 0) };
        buttons.Controls.AddRange([_restore, folder, close]);
        var body = new Panel { Dock = DockStyle.Fill, Padding = new Padding(14) };
        body.Controls.Add(_list);
        body.Controls.Add(note);
        body.Controls.Add(buttons);
        Controls.Add(body);
        Theme.Apply(this);
        Load += (_, _) => Fill();
    }

    void Fill()
    {
        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (var b in _svc.Backups(_profile))
        {
            var file = Path.GetFileName(b.Path);
            string what =
                file.StartsWith("before-restore", StringComparison.Ordinal) ? T("весь профиль, перед восстановлением", "whole profile, before a restore")
                : file.StartsWith("before-handback", StringComparison.Ordinal) ? T("весь профиль, перед переносом из OCS", "whole profile, before progress came back from OCS")
                : file.StartsWith("before-take", StringComparison.Ordinal) ? T("весь профиль, перед переносом прогресса из оригинала", "whole profile, before taking the original's progress")
                : file.StartsWith("before-connect", StringComparison.Ordinal) ? T("весь профиль, при подключении", "whole profile, at connect")
                : b.Full ? T("весь профиль", "whole profile")
                : T("перед синхронизацией", "before a sync");
            _list.Items.Add(new ListViewItem([b.Created.ToString("dd.MM.yyyy HH:mm"), what,
                b.Full ? T($"все ({b.Slots.Count})", $"all ({b.Slots.Count})") : string.Join(", ", b.Slots),
                $"{b.Size / 1024.0 / 1024.0:0.0} MB"]) { Tag = b });
        }
        if (_list.Items.Count == 0) _list.Items.Add(new ListViewItem(T("Копий пока нет", "No backups yet")) { ForeColor = Theme.Muted });
        _list.EndUpdate();
    }

    void RestoreSelected()
    {
        if (_list.SelectedItems.Count != 1 || _list.SelectedItems[0].Tag is not BackupInfo b) return;
        var ask = T($"Вернуть файлы из копии от {b.Created:dd.MM HH:mm} в профиль «{_profile.Name}»?\n\nИгра должна быть закрыта.",
                    $"Put the files from the {b.Created:dd.MM HH:mm} backup back into \"{_profile.Name}\"?\n\nThe game must be closed.");
        if (MessageBox.Show(this, ask, Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
        try
        {
            UseWaitCursor = true;
            var before = _svc.Restore(_profile, b.Path);
            Restored = true;
            MessageBox.Show(this, T($"Готово. Состояние до восстановления сохранено:\n{before}", $"Done. The state before the restore is saved in:\n{before}"),
                Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            Fill();
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, T("Не удалось", "Failed"), MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        finally { UseWaitCursor = false; }
    }
}
