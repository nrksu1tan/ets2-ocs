# Changelog

All notable changes to OCS are listed here. The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and versions follow [Semantic Versioning](https://semver.org/).

## [0.4.0-beta] — 2026-12-02

### Added
- Map tab: the game's own map. The map picture and the road network are read from the game's archives (base game and
  the map DLCs you own) and kept until the game updates; every job is drawn along the roads the truck takes, ferries
  included. Zoom with the wheel, drag to move, double click for the whole company.
- Every driver has a colour of their own: their route on the map, a chip with their name in the map's legend
  (click it to select the driver) and a ring around their portrait in the driver list. A full dot is a truck on the
  move, a ring one that stands.
- The Steam launch option is asked for at start until it is set, with what is lost without it. OCS reads Steam's own
  settings to check the line, and asks again when OCS was moved and the line points at the old place.
- About window (*Settings → About…*): author, Telegram, GitHub.
- `ocs map [from to]` in the CLI: reads the map and finds the way between two cities or yards.

### Changed
- New icon: a job's way from start to end, as drawn on the map. The exe now has its own icon in Explorer and on
  the taskbar.
- Plainer wording across the app: what a sync writes, which save to load, what each warning asks you to do;
  "launcher" and "program" are now OCS everywhere.
- "Start ETS2 without sync" asks first when there is offline progress it would drop.
- "Sync only" also says which save to load afterwards.

## [0.3.1-beta] — 2026-11-30

### Fixed
- ADR: a driver's `adr` in the save is a bit mask of the unlocked ADR classes, not the rank. OCS read and wrote it as the
  rank, so a sync with a driver who has three or more ADR classes was refused, and an offline ADR gain was written as
  the wrong classes (rank 4 as `4`, which the game reads as class 3 only). ADR is now read as the number of classes and
  written as their mask; values that earlier versions wrote wrong are repaired at the next sync
  ([#1](https://github.com/nrksu1tan/ets2-ocs/issues/1)).

## [0.3.0-beta] — 2026-11-30

### Changed
- New look in the spirit of the game's menus: dark graphite, amber accent, square corners, condensed Bahnschrift
  capitals for captions, tabs and column headers.
- Dark title bars, scroll bars, menus, tray menu and lists in every window; the profile list and the tab strip are drawn
  by the app.

### Fixed
- Currency: when a map mod replaces `economy_data.sii` (ProMods The Great Steppe does), the game's currency setting is
  read against the mod's currency list, so balances are no longer shown in the wrong currency.
- Mods tab: a Workshop mod with a package for every game version is no longer marked as made for another version.

### Added
- `ocs modinfo <mod>` in the CLI: a mod's manifest, description and contents.

## [0.2.0-beta] — 2026-11-28

### Added
- Map tab: the company on a schematic map of Europe; trucks move along their job every second and stand still during rest.
- Forecast tab: jobs, profit, loan payments, balance, XP and level-ups if the game stays closed for 1, 3 or 7 more days.
- Charts tab: profit per day and per driver, the forecast balance and the daily balance change.
- Mods tab: the profile's active mods in load order, inactive mods in the `mod` folder, and whether each is made for the installed game version.
- Notifications when a driver runs out of work and when the forecast balance goes below zero.
- `ocs mods <profile dir>` in the CLI.

## [0.1.1-beta] — 2026-11-19

First public beta.

### Offline simulation
- Hired drivers keep working in real time while ETS2 is closed: driving, rest and deliveries follow the game's schedule.
- Jobs in progress continue in the game's own format; the game delivers and pays them after loading.
- Drivers who finish offline take new jobs by ADR class, distance limit, urgency skill and training priority.
- XP and skill levels; offline deliveries in the driver, garage and truck profit logs, booked on the days they happened.
- Running costs like the game's driver simulation: wage, maintenance, fuel, cargo damage, empty runs home.
- Daily loan payments for the offline days, truck odometers, a freight market that renews while you are away.
- Pay estimates calibrated on what the game actually paid; entries written by OCS are left out of the calibration.

### App
- Live company view, statistics, warnings, driver names and portraits, tray icon, notifications, autostart, RU/EN UI.
- "OCS &lt;name&gt;" copies for Steam Cloud profiles; move progress back to the original or take it from there.
- Steam launch option (`OCS.exe --sync %command%`), check that the synced save was loaded in the game.
- Backups before every write and restore from any backup; a guard against save format changes after game updates.
- Self-update from GitHub releases.
