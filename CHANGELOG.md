# Changelog

All notable changes to OCS are listed here. The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and versions follow [Semantic Versioning](https://semver.org/).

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
