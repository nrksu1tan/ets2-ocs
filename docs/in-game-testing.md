# In-game testing

The developer tool writes experiment slots into a **copy** of a profile and checks what the game does with them.
It only ever writes into a local profile it created itself, and only while ETS2 is closed.

```
ocs find-profiles
ocs make-test-profile "<Steam userdata ...\remote\profiles\HEX>"     # creates "OCS <name>" as a local profile
ocs plan "<Documents\Euro Truck Simulator 2\profiles\HEX>"           # shows the experiments, writes nothing
ocs exp  "<...\profiles\HEX>"                                         # writes slots 9000-9009
```

`ocs` is `dotnet src/Ocs.Cli/bin/<config>/net10.0-windows/Ocs.Cli.dll`.

For each experiment:

1. Start ETS2, pick the OCS profile, load the slot (`OCS E…`).
2. Let the time run 2–3 minutes, then go back to the main menu (the game writes an autosave).
3. Run `ocs verify "<profile>" E6` (or E4, E7 …). It takes the newest save the game wrote, checks in `game.log.txt`
   that the right slot was loaded, and compares the result with the prediction.

| Slot | Checks |
|---|---|
| E0b / E0s / E0t | the game loads an unencrypted binary / re-encrypted / text `game.sii` |
| E1 | balance edit |
| E2 / E3 / E6 | job in progress moved forward: no event crossed / rest started / rest finished |
| E4 / E5 | job moved past its delivery: overdue events right after "now" / left in the past |
| E7 | full 72 h sync: new jobs, offline deliveries, XP and skills, loan payments and the payment timer, truck odometers |
