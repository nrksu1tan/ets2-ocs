using static Ocs.Core.Loc;

namespace Ocs.Launcher;

sealed class WelcomeForm : Form
{
    readonly (string Title, string Body)[] _pages =
    [
        (T("Компания работает, пока игра закрыта", "Your company keeps working while the game is closed"),
         T("OCS продолжает рейсы ваших наёмных водителей по реальному времени: час в жизни — час в рейсе. " +
           "Водитель, который был в пути, доедет; кто доставил груз — возьмёт новый заказ с рынка игры. " +
           "Навыки, опыт и приоритеты обучения учитываются по правилам игры.",
           "OCS continues your hired drivers' jobs in real time: one hour of your life is one hour on the road. " +
           "A driver who was on the road keeps driving; one who delivered takes a new job from the game's freight market. " +
           "Skills, experience and training priorities follow the game's own rules.")),
        (T("Как пользоваться", "How to use it"),
         T("1.  Выйдите из ETS2 как обычно.\n" +
           "2.  OCS сидит в трее и считает, что делают водители.\n" +
           "3.  Когда захотите играть — нажмите «Синхронизировать и запустить ETS2».\n" +
           "4.  В игре загрузите сохранение «OCS · …» — оно самое свежее.\n\n" +
           "Водители окажутся там, где должны быть, деньги — на счету компании.",
           "1.  Quit ETS2 as usual.\n" +
           "2.  OCS sits in the tray and works out what your drivers are doing.\n" +
           "3.  When you want to play, press \"Sync and start ETS2\".\n" +
           "4.  In the game, load the \"OCS · …\" save — it is the newest one.\n\n" +
           "Drivers are where they should be, and the money is on the company account.")),
        (T("Ваши сохранения в безопасности", "Your saves are safe"),
         T("•  OCS никогда не меняет и не удаляет ваши сохранения — пишет только отдельный слот «OCS · …».\n" +
           "•  Перед подключением профиля делается полная копия, перед каждой записью — ещё одна.\n" +
           "•  Пишет только когда игра закрыта и проверяет каждую запись.\n" +
           "•  Ваш собственный персонаж, грузовик и опыт не трогаются.\n" +
           "•  Не понравилось — загрузите в игре свой обычный autosave.",
           "•  OCS never changes or deletes your saves — it only writes a separate \"OCS · …\" slot.\n" +
           "•  A full backup is taken before a profile is connected, and another one before every write.\n" +
           "•  It writes only while the game is closed and verifies every write.\n" +
           "•  Your own character, truck and experience are never touched.\n" +
           "•  Don't like the result? Load your usual autosave in the game.")),
        (T("С чего начать", "Getting started"),
         T("Выберите профиль вверху и нажмите «Подключить профиль».\n\n" +
           "Профили в Steam Cloud OCS не трогает: в игре откройте Профиль → Редактировать и снимите «Использовать Steam Cloud» — " +
           "профиль станет локальным.\n\n" +
           "Суммы, которые водители зарабатывают, пока игра закрыта, — оценка по формуле игры; рейс в пути после загрузки оплачивает сама игра.",
           "Pick your profile at the top and press \"Connect profile\".\n\n" +
           "OCS does not touch Steam Cloud profiles: in the game open Profile → Edit and untick \"Use Steam Cloud\" — " +
           "the profile becomes local.\n\n" +
           "What drivers earn while the game is closed is an estimate using the game's formula; the job in progress is paid by the game itself after load.")),
    ];

    int _page;
    readonly Label _title = new() { Font = Theme.Big, ForeColor = Theme.Text, AutoSize = false, Height = 80, Dock = DockStyle.Top };
    readonly Label _body = new() { Font = Theme.Base, ForeColor = Theme.Text, Dock = DockStyle.Fill };
    readonly Button _next = Ui.Primary("");
    readonly Button _back = Ui.Secondary(T("Назад", "Back"));
    readonly Panel _dots = new() { Width = 80, Height = 24 };

    public WelcomeForm()
    {
        Text = T("Добро пожаловать в OCS", "Welcome to OCS");
        Font = Theme.Base;
        BackColor = Theme.Window;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(640, 420);
        Icon = AppIcon.Create(32);

        var band = new Panel { Dock = DockStyle.Left, Width = 150, BackColor = Theme.Header };
        band.Paint += (_, e) =>
        {
            using var logo = AppIcon.Draw(72);
            e.Graphics.DrawImage(logo, 39, 40);
            TextRenderer.DrawText(e.Graphics, "OCS", Theme.Big, new Rectangle(0, 122, band.Width, 32), Theme.HeaderText, TextFormatFlags.HorizontalCenter);
            TextRenderer.DrawText(e.Graphics, T("офлайн-компания\nдля ETS2", "offline company\nfor ETS2"), Theme.Small,
                new Rectangle(0, 156, band.Width, 40), Theme.HeaderMuted, TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak);
        };

        var content = new Panel { Dock = DockStyle.Fill, Padding = new Padding(28, 28, 28, 16), BackColor = Theme.Window };
        var footer = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 44, FlowDirection = FlowDirection.RightToLeft, BackColor = Theme.Window };
        footer.Controls.AddRange([_next, _back, _dots]);
        _dots.Margin = new Padding(0, 6, 12, 0);
        _dots.Paint += (_, e) =>
        {
            for (int i = 0; i < _pages.Length; i++)
                Ui.Dot(e.Graphics, i == _page ? Theme.Accent : Theme.Border, 8 + i * 16, 8, 8);
        };
        content.Controls.Add(_body);
        content.Controls.Add(_title);
        content.Controls.Add(footer);
        Controls.Add(content);
        Controls.Add(band);
        Theme.Apply(this);

        _next.Click += (_, _) => { if (_page == _pages.Length - 1) { DialogResult = DialogResult.OK; Close(); } else Show(_page + 1); };
        _back.Click += (_, _) => Show(_page - 1);
        AcceptButton = _next;
        Show(0);
    }

    void Show(int page)
    {
        _page = Math.Clamp(page, 0, _pages.Length - 1);
        _title.Text = _pages[_page].Title;
        _body.Text = _pages[_page].Body;
        _back.Visible = _page > 0;
        _next.Text = _page == _pages.Length - 1 ? T("Начать", "Get started") : T("Далее", "Next");
        _dots.Invalidate();
    }
}
