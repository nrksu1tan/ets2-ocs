# Contributing to OCS

Thanks for helping. Bug reports, ideas and pull requests are all welcome.

## Reporting a bug

Open an issue with the **Bug report** template and include:

- OCS version (*Settings → Check for updates* shows it) and the ETS2 version;
- what you did, what you expected and what happened;
- the text from the **Log** tab around the problem.

Saves are usually not needed. If one would help, keep in mind that a save contains your company name and profile
name — only attach it if you are fine with that, and never post anything from Steam's `userdata` folder.

## Development

```powershell
dotnet test Ocs.slnx                 # unit tests; the ones that need real saves are skipped without samples/local/
dotnet run --project src/Ocs.Launcher
```

- Anything that changes what OCS writes into a save needs evidence from the game itself: add or extend an experiment
  in `src/Ocs.Cli` and describe the result in [docs/how-it-works.md](docs/how-it-works.md)
  (see [docs/in-game-testing.md](docs/in-game-testing.md)).
- Writes go through `SafeIo` only — never into Steam Cloud folders and never over a save the game made.
- Keep the code plain and comments short; explain *why*, not *what*.
- New user-facing text goes through `Loc.T("русский", "English")`.

## Pull requests

- One topic per pull request, with tests where it makes sense.
- `dotnet test Ocs.slnx` passes.
- Update [CHANGELOG.md](CHANGELOG.md) and the README if the behaviour changes.

By contributing you agree that your contribution is licensed under [GPL-2.0](LICENSE).
