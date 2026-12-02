using Ocs.Core;
using static Ocs.Core.Loc;

namespace Ocs.Launcher;

// The original profile and its OCS copy side by side, with the two ways to move progress between them.
sealed class ProfileLinkForm : Form
{
    readonly LauncherService _svc;
    readonly ProfileInfo _copy, _original;
    readonly LauncherState? _state;
    readonly Label _origInfo = Info(), _copyInfo = Info();
    readonly CheckBox _syncFirst = new() { AutoSize = true, Checked = true, Margin = new Padding(0, 6, 0, 0) };
    readonly Button _back = Ui.Primary(""), _take = Ui.Secondary("");
    readonly Label _backNote = Note(), _takeNote = Note();

    public bool Changed { get; private set; }

    static Label Info() => new() { AutoSize = false, Size = new Size(300, 72), ForeColor = Theme.Text };
    static Label Note() => new() { AutoSize = false, Size = new Size(620, 48), ForeColor = Theme.Muted, Margin = new Padding(0, 4, 0, 10) };

    public ProfileLinkForm(LauncherService svc, ProfileInfo copy, ProfileInfo original, LauncherState? state)
    {
        _svc = svc;
        _copy = copy;
        _original = original;
        _state = state;
        Text = $"{copy.Name} ⇄ {original.Name}";
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        BackColor = Theme.Window;
        Font = Theme.Base;
        Icon = AppIcon.Create(32);
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;

        var flow = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, Padding = new Padding(16) };
        var sides = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Margin = new Padding(0, 0, 0, 12) };
        sides.Controls.Add(Caption(T($"{original.Name} — оригинал", $"{original.Name} — the original")), 0, 0);
        sides.Controls.Add(Caption(T($"{copy.Name} — с ним работает OCS", $"{copy.Name} — OCS works with it")), 1, 0);
        sides.Controls.Add(_origInfo, 0, 1);
        sides.Controls.Add(_copyInfo, 1, 1);
        flow.Controls.Add(sides);

        _back.Text = T($"Вернуть прогресс в «{original.Name}»", $"Move progress back to \"{original.Name}\"");
        _back.Click += async (_, _) => await HandBack();
        _backNote.Text = T(
            $"Чтобы дальше играть в «{original.Name}» без OCS. Сначала делается полная копия «{original.Name}», потом туда добавляется одно " +
            $"сохранение «Из OCS»; остальные сохранения «{original.Name}» не меняются.",
            $"To keep playing \"{original.Name}\" without OCS. A full backup of \"{original.Name}\" is taken first, then one save \"From OCS\" " +
            "is added to it; its other saves are not changed.");
        flow.Controls.Add(_back);
        if (state is { CanSync: true })
        {
            _syncFirst.Text = T($"Сначала синхронизировать (офлайн {LauncherService.FormatSpan(state.ElapsedMinutes)})",
                                $"Sync first ({LauncherService.FormatSpan(state.ElapsedMinutes)} offline)");
            flow.Controls.Add(_syncFirst);
        }
        flow.Controls.Add(_backNote);

        _take.Text = T($"Забрать прогресс из «{original.Name}»", $"Take progress from \"{original.Name}\"");
        _take.Click += async (_, _) => await Take();
        _takeNote.Text = T(
            $"Если вы играли в «{original.Name}» без OCS: «{copy.Name}» продолжит с его последнего сохранения, " +
            $"а офлайн будет считаться с момента, когда вы в него играли. Перед этим делается копия «{copy.Name}».",
            $"If you played \"{original.Name}\" without OCS: \"{copy.Name}\" continues from its newest save, " +
            $"and offline time counts from when you last played it. \"{copy.Name}\" is backed up first.");
        flow.Controls.Add(_take);
        flow.Controls.Add(_takeNote);

        var close = Ui.Secondary(T("Закрыть", "Close"));
        close.Click += (_, _) => Close();
        CancelButton = close;
        flow.Controls.Add(close);
        Controls.Add(flow);
        Theme.Apply(this);
        Load += (_, _) => Fill();
    }

    static Label Caption(string text) => new() { Text = text, Font = Theme.Bold, AutoSize = true, Margin = new Padding(0, 0, 24, 4) };

    string Describe(ProfileInfo p, string? root)
    {
        var s = root == null ? null : ProfileSync.Newest(root);
        var where = p.Cloud ? T("Steam Cloud", "Steam Cloud") : T("локальный профиль", "local profile");
        if (s == null) return where + "\n" + T("сохранений нет", "no saves");
        var cur = _svc.CurrencyOf(p);
        return $"{where}\n" + T($"последнее сохранение: {s.WrittenUtc.ToLocalTime():dd.MM HH:mm}", $"newest save: {s.WrittenUtc.ToLocalTime():dd.MM HH:mm}") +
               (s.Name.Length > 0 ? $" «{s.Name}»" : $" ({s.Slot})") + "\n" +
               T($"игровое время {Ocs.Sii.SaveSnapshot.FormatGameTime(s.GameTime)}, счёт {cur.Format(s.Money)}",
                 $"game time {Ocs.Sii.SaveSnapshot.FormatGameTime(s.GameTime)}, balance {cur.Format(s.Money)}");
    }

    void Fill()
    {
        _origInfo.Text = Describe(_original, LauncherService.SavesOf(_original));
        _copyInfo.Text = Describe(_copy, _copy.Dir);
        if (_original.Cloud)
        {
            _back.Enabled = false;
            _syncFirst.Enabled = false;
            _backNote.ForeColor = Theme.Warn;
            _backNote.Size = new Size(620, 64);
            _backNote.Text = T(
                $"«{_original.Name}» в Steam Cloud, туда OCS не пишет: Steam может затереть такие файлы. В игре: Профиль → Редактировать " +
                $"«{_original.Name}» → снять «Использовать Steam Cloud», выйти из игры и открыть это окно снова. Потом галочку можно вернуть, игра сама зальёт профиль в облако.",
                $"\"{_original.Name}\" is in Steam Cloud, and OCS does not write there: Steam may overwrite such files. In the game: Profile → Edit " +
                $"\"{_original.Name}\" → untick \"Use Steam Cloud\", quit the game and open this window again. You can tick it again afterwards; the game uploads the profile.");
        }
    }

    async Task Run(Func<string> action, string done)
    {
        Enabled = false;
        UseWaitCursor = true;
        try
        {
            var backup = await Task.Run(action);
            Changed = true;
            MessageBox.Show(this, done + "\n\n" + T($"Резервная копия: {backup}", $"Backup: {backup}"), Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            Fill();
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, T("Не получилось", "Failed"), MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        finally { UseWaitCursor = false; Enabled = true; }
    }

    Task HandBack()
    {
        if (MessageBox.Show(this, T($"Сделать полную копию «{_original.Name}» и добавить в него сохранение из «{_copy.Name}»?\n\nИгра должна быть закрыта.",
                $"Back up \"{_original.Name}\" and add the save from \"{_copy.Name}\" to it?\n\nThe game must be closed."),
                Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return Task.CompletedTask;
        bool sync = _state is { CanSync: true } && _syncFirst.Checked && _syncFirst.Enabled;
        return Run(() =>
        {
            if (sync) _svc.Sync(_state!, DateTime.UtcNow);
            return _svc.HandBack(_copy);
        }, T($"Готово. В игре выберите профиль «{_original.Name}» и нажмите «Продолжить» — загрузится сохранение «Из OCS».",
             $"Done. In the game pick the \"{_original.Name}\" profile and press Continue — it loads the \"From OCS\" save."));
    }

    Task Take()
    {
        if (MessageBox.Show(this, T($"Продолжить «{_copy.Name}» с последнего сохранения «{_original.Name}»?\n\n" +
                                    $"Офлайн-прогресс «{_copy.Name}», который ещё не записан синхронизацией, пропадёт. Перед этим делается копия «{_copy.Name}».",
                                    $"Continue \"{_copy.Name}\" from the newest save of \"{_original.Name}\"?\n\n" +
                                    $"Offline progress in \"{_copy.Name}\" that no sync has written yet is dropped. \"{_copy.Name}\" is backed up first."),
                Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK) return Task.CompletedTask;
        return Run(() => _svc.TakeFromOriginal(_copy),
            T($"Готово. «{_copy.Name}» продолжает с последнего сохранения «{_original.Name}».", $"Done. \"{_copy.Name}\" continues from the newest save of \"{_original.Name}\"."));
    }
}
