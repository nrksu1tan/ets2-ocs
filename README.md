# OCS — Offline Company Simulation for Euro Truck Simulator 2

Your hired drivers keep working while ETS2 is closed. One real hour is one hour on the road:
a driver who was on the way keeps driving, rests when the rules say so, delivers, and takes the next job
from the game's own freight market. When you come back, OCS writes the result into a new save and you
continue from there.

[Русская версия](README.ru.md)

## What you get

- Live view of the company while the game is closed: who is driving, who rests, progress, delivery time in real time.
- Jobs that were in progress continue **in the game's own format** — after loading, the game drives and pays them itself.
- Drivers who finish offline take a new job (cargo, ADR class, distance limits, urgency and skill preference follow the game's rules).
- Offline deliveries go into the driver, garage and truck profit logs; XP and skill levels grow by the training priority.
- Running costs work like the game's own driver simulation: wage, maintenance and fuel per km, cargo damage, and
  trips home without cargo when there is no return job.
- Time keeps running for the company too: daily loan payments are taken for the offline days, trucks' odometers
  grow, and the freight market renews (offers expire, drivers take them, companies put up new ones).
- Offline deliveries appear in the game's statistics on the days they happened, not all on one day.
- Money in your profile's currency, city and cargo names in your game language.
- Statistics (offline profit per day, per-driver totals, estimate vs. what the game actually paid) and warnings
  (broken or missing trucks, idle drivers, loan payments the balance may not cover).
- Driver names and photos — pick any of the portraits that ship with the game.
- Tray icon with status, notifications and autostart.
- Optional Steam launch option, so starting the game from Steam applies the offline time first.
- Restore from any backup in two clicks; updates itself from the releases page.

## Install

1. Download `OCS-<version>-win-x64.zip` from the releases page and unzip it anywhere.
2. Run `OCS.exe`. No installer and no .NET runtime needed. Windows 10/11 x64.
3. Pick your profile and press **Connect profile**. OCS takes a full backup of the profile first.

**Steam Cloud profiles** are never written to: Steam keeps its own list and checksums of those files. Pick the
profile and press **Create "OCS <name>"** — OCS makes a local copy and works with it; the original stays as it is.

**Back to playing without OCS.** The **⇄ <name>** link next to the profile list opens both profiles side by side:
- *Move progress back* takes a full backup of the original, then adds one save "From OCS" to it (slot 9901); its other
  saves are not changed. In the game pick the original profile and press Continue. A Steam Cloud original has to be
  made local for this once (in the game: *Profile → Edit* → untick *Use Steam Cloud*); tick it again afterwards and
  the game uploads it.
- *Take the progress* does the opposite: if you played the original without OCS, its newest save becomes the base of
  the copy, and offline time counts from when you last played it.

## Daily use

1. Quit ETS2 as usual. OCS stays in the tray.
2. When you want to play, press **Sync and start ETS2**.
3. In the game, press **Continue** or load the **OCS · …** save (it is the newest one).

After the next game session OCS checks the game log and shows whether the synced save was really loaded.

**Starting from Steam.** *Settings → Start from Steam…* gives you a line like
`"C:\Games\OCS\OCS.exe" --sync %command%`. Paste it into Steam → ETS2 → Properties → General → Launch options.
From then on Steam starts OCS, OCS syncs (a small window shows it), and then starts the game and waits for it —
Steam still counts the play time. With nothing to sync, the game simply starts.

## Is it safe for my saves?

- OCS never changes or deletes existing saves. Every sync is a separate slot (`save\9900`).
- A full zip of the profile is taken when it is connected, and another backup before every write
  (`%LOCALAPPDATA%\OCS\backups`).
- It writes only while the game is closed. Each write goes to a temp folder, is read back and checked
  ("only the intended values changed") before it replaces anything.
- Your own character, truck and experience are never modified.
- Don't like the result? Load your usual autosave in the game, or *Settings → Restore from a backup…*
  (the current state is zipped again before anything is restored).
- After a game update OCS checks that every field it reads and writes is still in the save with the same type.
  If something changed it refuses to write; if the version is merely new, it asks once before the first sync.

## Honest limitations

- Money for jobs that start **and** finish offline is an estimate: the game's formula
  (`unit_reward_per_km × units × km`) calibrated on what the game actually paid your drivers — entries OCS wrote
  itself are left out, so the estimate never learns from its own guesses. The job in progress at sync time is paid
  by the game itself. The Statistics tab shows how close the estimates are.
- Cargo damage and trips home without cargo use the game's numbers (`driver_max_cargo_damage`,
  `driver_no_return_job_prob`); the game says both "decrease with skill" but not how, so OCS uses the fragile skill
  for damage and the base probability for empty runs. Damage is drawn so that the average pay stays the same.
- A driver who is still driving home empty at sync time is left idle in the city where that trip started;
  the game decides from there. Hired drivers have no breakdowns or fines in the game, so OCS has none either.
- The game calendar does not move: offline time is placed before the moment you left (that is how the jobs in
  progress continue), so offline deliveries and loan payments are booked on those earlier game days.
- A loan that would be paid off completely offline keeps its last installment; the game takes it and closes the loan.
- New market offers are built from what the save shows: cargo each company ships, companies that take that cargo,
  distances of known routes. They are close to the game's offers but not generated by the game itself.
- Driver names are not stored in the game files, so OCS shows *Driver #108* unless you type a name.
- Tested on ETS2 1.62 (save version 105) with real saves.
- Saving over the **OCS · …** slot in the game: the next sync replaces it (it is OCS's slot).
- Training priority values 5, 7 and 8 are inferred, not confirmed.

How it works, with the evidence: [docs/how-it-works.md](docs/how-it-works.md).

## Build from source

```
dotnet test Ocs.slnx
./build-release.ps1 -Version 0.2.0-beta -UpdateRepo owner/name   # release\OCS-<version>-win-x64\OCS.exe + zip + sha256
```

Requires the .NET 10 SDK. `-UpdateRepo` is the GitHub repository the app checks for new releases
(without it the build does not update itself). `-SignThumbprint` signs `OCS.exe` with a code-signing certificate
from your certificate store (Windows SDK `signtool`); unsigned builds get a SmartScreen warning on first start. Tests that need real saves look in `samples/local/` (not in the repository) and are
skipped without it.

| Project | |
|---|---|
| `src/Ocs.Sii` | save format: ScsC, BSII reader with byte offsets, in-place editor, text writer, write guards |
| `src/Ocs.Core` | schedule model, offline simulation, economy and skills, sync builder, SQLite store |
| `src/Ocs.Launcher` | the Windows app |
| `src/Ocs.Cli` | developer tool: inspect saves, run the in-game experiments ([docs/in-game-testing.md](docs/in-game-testing.md)) |

## License and disclaimer

GPL-2.0, see [LICENSE](LICENSE) — the software comes **without any warranty**. Third-party notices: [NOTICE.md](NOTICE.md).

OCS is an unofficial fan tool. It is not affiliated with or endorsed by SCS Software.
Euro Truck Simulator 2 and related names are trademarks of SCS Software. The repository contains no game files;
names and driver portraits are read at runtime from your own installation. Use at your own risk and keep backups.
