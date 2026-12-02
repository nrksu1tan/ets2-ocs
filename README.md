<p align="center">
  <img src="docs/assets/logo.svg" width="112" alt="OCS logo">
</p>

<h1 align="center">OCS — Offline Company for Euro Truck Simulator 2</h1>

<p align="center">
  <b>Your ETS2 hired drivers keep driving and earning money while the game is closed.</b><br>
  One real hour is one hour on the road. When you come back, you continue from a normal save.
</p>

<p align="center">
  <a href="../../releases/latest"><img src="https://img.shields.io/badge/download-latest%20release-E87E24?style=for-the-badge" alt="Download"></a>
</p>

<p align="center">
  <img src="https://img.shields.io/badge/platform-Windows%2010%20%7C%2011-0078D6" alt="Windows 10 | 11">
  <img src="https://img.shields.io/badge/ETS2-1.62%20tested-E87E24" alt="ETS2 1.62 tested">
  <img src="https://img.shields.io/badge/.NET-10-512BD4" alt=".NET 10">
  <img src="https://img.shields.io/badge/license-GPL--2.0-blue" alt="GPL-2.0">
  <img src="https://img.shields.io/badge/status-beta-yellow" alt="beta">
</p>

<p align="center">
  <a href="#quick-start">Quick start</a> ·
  <a href="#how-it-works">How it works</a> ·
  <a href="#is-it-safe-for-my-saves">Safety</a> ·
  <a href="#faq">FAQ</a> ·
  <a href="README.ru.md">Русский</a>
</p>

<p align="center">
  <img src="docs/assets/screenshot-main.png" alt="OCS main window: drivers on the road, and the map with every job drawn along the game's roads in the driver's colour" width="900">
</p>

## Why

In Euro Truck Simulator 2 your company only lives while the game runs. Close the game and every hired driver stops
in the middle of the road: no deliveries, no money, no experience until you start the game again.
OCS is a free, open-source Windows tool (not a mod file) that keeps the company running in real time while you are
away. A driver who was on the way keeps driving, rests when the rules say so, delivers and takes the next job from the
game's own freight market. Then OCS writes the result into a new save **in the game's own format**. Load it and the
game carries on as if it had been running.

## Features

**The drivers**
- Jobs that were in progress continue natively: after loading, the game drives and pays them itself.
- Drivers who finish offline take a new job that fits their ADR class, distance limit, urgency skill and training
  priority — the same rules the game uses.
- Driving and rest follow the game's schedule (62 km/h, 11 h at the wheel, 9 h rest), minute for minute.
- XP and skill levels grow by the training priority; offline deliveries go into the driver, garage and truck logs.

**The company**
- Running costs like the game's own driver simulation: wage, maintenance and fuel per km, cargo damage, trips home
  without cargo when there is no return job.
- Time keeps running: daily loan payments for the offline days, truck odometers, a freight market that renews
  (offers expire, drivers take them, companies put up new ones).
- Offline deliveries show up in the game's statistics on the days they happened.

**The app**
- Live view while the game is closed: who is driving, who rests, progress and delivery time in real time.
- Map: the game's own map and roads, read from your installation. Every job is drawn along the roads the truck
  takes, each driver in a colour of their own; trucks move live and stand still while they rest. Zoom and drag.
- Forecast: jobs, profit, loan payments, balance, XP and level-ups if the game stays closed 1, 3 or 7 more days.
- Statistics and charts: profit per day and per driver, the forecast balance, estimate vs. what the game actually paid.
- Mods: the profile's mods in load order and whether each one is made for your game version.
- Warnings and notifications: broken or missing trucks, idle drivers, loan payments the balance may not cover,
  a forecast balance below zero.
- Money in your profile's currency (also when a map mod brings its own currency list), city and cargo names in your
  game language; English and Russian UI.
- A dark interface in the spirit of the game's menus.
- Driver names and photos from the portraits that ship with the game.
- Tray icon, autostart, Steam launch option, restore from backup, self-update.

<p align="center">
  <img src="docs/assets/screenshot-charts.png" alt="Charts: profit per day and per driver, forecast balance" width="900">
</p>

<p align="center">
  <img src="docs/assets/screenshot-forecast.png" alt="Forecast: jobs, profit, balance and XP if the game stays closed" width="900">
</p>

## Quick start

1. Download `OCS-<version>-win-x64.zip` from the [releases page](../../releases/latest) and unzip it anywhere.
2. Run `OCS.exe`. No installer and no .NET runtime needed.
   The exe is not code-signed yet, so SmartScreen may warn on the first start: *More info → Run anyway*.
3. Pick your profile:
   - **local profile** → **Connect profile** (a full backup of the profile is taken first);
   - **Steam Cloud profile** → **Create "OCS &lt;name&gt;"** — OCS makes a local copy and works with it,
     the original stays untouched.
4. Quit ETS2 as usual. OCS stays in the tray and the company keeps working.
5. Back to the game: **Sync and start ETS2**, then press **Continue** in the game.

### Start from Steam (recommended)

*Settings → Start from Steam…* gives you a line like this:

```
"C:\Games\OCS\OCS.exe" --sync %command%
```

Paste it into Steam → ETS2 → *Properties* → *General* → *Launch options*. From then on starting the game from Steam
applies the offline time first (a small window shows it), then starts the game. Steam still counts your play time.

Why it matters: started straight from Steam, the game opens a save without the offline jobs, and once it saves, the
offline progress is gone. OCS reminds you at start until the line is in place, and reads Steam's settings to check it.

### Back to playing without OCS

When an OCS copy is open, the **Original: &lt;name&gt;** link next to the profile list shows the original profile and
its copy side by side:

| | |
|---|---|
| **Move progress back** | Takes a full backup of the original, then adds one save *From OCS* to it. Its other saves are not changed. A Steam Cloud original has to be made local once (in the game: *Profile → Edit* → untick *Use Steam Cloud*); tick it again afterwards and the game uploads it. |
| **Take the progress** | If you played the original without OCS, its newest save becomes the base of the copy, and offline time counts from when you last played it. |

## How it works

```mermaid
flowchart LR
    A[You quit ETS2] --> B[OCS runs the company<br/>in real time]
    B --> C[Sync writes a new save<br/>OCS · offline …]
    C --> D[Continue in the game]
    D --> A
```

A hired driver's whole schedule — rest start, rest end, delivery — is stored in the save as events at absolute game
minutes. OCS moves those events by the time you were away, so the game itself fires them after loading: the driver
wakes up, delivers and gets paid by the game. For jobs that start and finish while you are away, OCS writes the
deliveries into the logs the same way the game does, with pay calibrated on what the game paid your drivers before.

Everything was worked out from real saves and the game's own definition files, and verified by loading edited saves
in the game. The details and the evidence: [docs/how-it-works.md](docs/how-it-works.md).

## Is it safe for my saves?

| | |
|---|---|
| Existing saves | Never changed or deleted. OCS writes into one save of its own (`OCS · offline …`), which the next sync replaces. |
| Backups | A full zip of the profile when it is connected, another one before every write, restore in two clicks (*Settings → Restore from a backup…*). |
| Writing | Only while the game is closed. Each write goes to a temp folder, is read back and compared ("only the intended values changed") before it replaces anything. |
| Steam Cloud | Never written to. OCS works with a local copy. |
| Your character | Your own driver, truck and experience are never modified. |
| Game updates | Before writing, OCS checks that every field it reads and writes is still in the save with the same type. If something changed it refuses to write. |

<details>
<summary><b>Limitations</b></summary>

- Money for jobs that start **and** finish offline is an estimate: the game's formula
  (`unit_reward_per_km × units × km`) calibrated on what the game actually paid your drivers. Entries OCS wrote itself
  are left out, so the estimate never learns from its own guesses. The job in progress at sync time is paid by the
  game itself. The Statistics tab shows how close the estimates are.
- Cargo damage and empty runs home use the game's numbers (`driver_max_cargo_damage`, `driver_no_return_job_prob`).
  The game says both "decrease with skill" but not how; OCS uses the fragile skill for damage and the base
  probability for empty runs. Damage is drawn so that the average pay stays the same.
- The game calendar does not move: offline time is placed before the moment you left (that is how jobs in progress
  continue), so offline deliveries and loan payments are booked on those earlier game days.
- A loan that would be paid off completely offline keeps its last installment; the game takes it and closes the loan.
- New market offers are built from what the save shows (cargo each company ships, companies that take it, known
  routes). They are close to the game's offers but not generated by the game itself.
- A driver still driving home empty at sync time is left idle where that trip started; the game decides from there.
- The forecast runs the same simulation further on and picks the future jobs itself, so the further out, the rougher.
- The map is read from the base game and the map DLCs you own. Cities and roads added by map mods are not on it, so
  jobs to them are not drawn. The first read after a game update takes about half a minute; until then the map is
  a schematic one with straight lines.
- Hired drivers have no breakdowns or fines in the game, so OCS has none either.
- Driver names are not stored in the game files, so OCS shows *Driver #108* unless you type a name.
- Training priority values 5, 7 and 8 are inferred, not confirmed.
- Tested on ETS2 1.62 (save version 105).

</details>

## FAQ

<details>
<summary><b>Do hired drivers work in ETS2 when the game is closed?</b></summary>

Not in the game itself: while ETS2 is closed, time stands still for your company. With OCS they do. Each driver keeps
driving, rests, delivers and takes new jobs in real time, and the money, XP and deliveries are in your save when you
come back.
</details>

<details>
<summary><b>Is it a mod? How do I install it?</b></summary>

It is a separate program, not a mod: nothing goes into the `mod` folder, the mod manager or Steam Workshop. Unzip it,
run `OCS.exe`, pick your profile. It reads your saves and writes one save of its own while the game is closed.
</details>

<details>
<summary><b>Is this a cheat?</b></summary>

No more than leaving the game running overnight. Drivers follow the game's own rules for jobs, driving time, rest,
skills and pay; the company pays wages, fuel, maintenance, cargo damage and loans like it does in the game.
</details>

<details>
<summary><b>Does it work with mods?</b></summary>

Yes, including map mods such as ProMods. It was tested on a profile with 30+ mods: trucks, sounds, graphics, traffic
and map mods. Economy mods are fine: pay
is calibrated on what the game actually paid your drivers. Drivers only use routes that appear in your save's market
and logs, so map mods work through the same data. When a map mod replaces the game's currency list, OCS reads the
currency from the mod. The map tab shows the base game and the map DLCs only, so jobs into map-mod cities are not
drawn there. The Mods tab shows which mods the profile uses, in load order, and flags those made for
another game version.
</details>

<details>
<summary><b>TruckersMP / multiplayer?</b></summary>

Not supported. Use OCS on single-player profiles.
</details>

<details>
<summary><b>American Truck Simulator?</b></summary>

Not yet. The save format is the same family, but the game data and rules need to be checked first.
</details>

<details>
<summary><b>What happens while I play?</b></summary>

The simulation pauses while ETS2 runs — the drivers work in the game. When you quit, a new offline period starts
from the save the game wrote.
</details>

<details>
<summary><b>Does OCS have to stay open?</b></summary>

No. Offline time counts from when the game saved, even if the PC was off. Up to 14 days away are counted.
</details>

<details>
<summary><b>How do I uninstall it?</b></summary>

Delete the OCS folder. Its data (database and backups) is in `%LOCALAPPDATA%\OCS`. Your saves stay as they are;
the `OCS · …` saves can be deleted in the game like any other.
</details>

## Building from source

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```powershell
dotnet test Ocs.slnx
./build-release.ps1 -Version 0.4.0-beta -UpdateRepo owner/name
```

The release script runs the tests and produces `release\OCS-<version>-win-x64\OCS.exe`, the zip and its SHA-256.
`-UpdateRepo` is the GitHub repository the app checks for new releases (without it the build does not update
itself); `-SignThumbprint` signs the exe with a code-signing certificate. Tests that need real saves look in
`samples/local/` (not in the repository) and are skipped without it.

| Project | |
|---|---|
| `src/Ocs.Sii` | Save format: ScsC, BSII reader with byte offsets, in-place editor, text writer, write guards |
| `src/Ocs.Core` | Schedules, offline simulation, economy, skills, loans, market, sync builder, SQLite store |
| `src/Ocs.Launcher` | The Windows app |
| `src/Ocs.Cli` | Developer tool: inspect saves and run the in-game experiments ([docs/in-game-testing.md](docs/in-game-testing.md)) |

## Contributing

Bug reports and ideas are welcome — see [CONTRIBUTING.md](CONTRIBUTING.md). Changes are listed in
[CHANGELOG.md](CHANGELOG.md).

## Author

Nursultan ([nrksu1tan](https://github.com/nrksu1tan)) · Telegram [t.me/nrksu1tan](https://t.me/nrksu1tan)

## License

[GPL-2.0](LICENSE). The software comes **without any warranty**. Third-party notices: [NOTICE.md](NOTICE.md).

OCS is an unofficial fan tool. It is not affiliated with or endorsed by SCS Software. Euro Truck Simulator 2 and
related names are trademarks of SCS Software. The repository contains no game files; names and driver portraits are
read at runtime from your own installation. Use at your own risk and keep backups.
