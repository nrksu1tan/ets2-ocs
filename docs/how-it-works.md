# How it works

Everything below was worked out from real ETS2 1.62 saves (13 autosaves taken ~5 minutes apart) and the game's
own definition files, then verified by loading edited saves in the game.

## The save

`game.sii` is `ScsC` (AES-256-CBC + zlib) around a binary `BSII` stream. `profile.sii` and `info.sii` are `ScsC`
around plain text. BSII has no offset tables, so a value can be replaced in place — even with a different
length — without touching anything else. OCS reads the stream with the exact byte span of every value and
edits only those spans; after each edit the whole file is parsed again and compared unit by unit with the
original, and anything that changed without being asked to change aborts the write.

The game also accepts plain-text `game.sii`. OCS writes the sync slot as text and keeps the binary payload
next to it (`.ocs-payload.bsii`) so the slot can be used as a base later.

## A hired driver's job

| Where | What |
|---|---|
| `driver_ai.state` | 1 idle, 2 driving, 4 resting |
| `driver_ai.on_duty_timer` | driving minutes of the current shift plus what is left of the job |
| `driver_ai.driver_job` → `job_info` | cargo, source/target company, `start_time`, `planned_distance_km`, ferry |
| `economy.event_queue` → `economy_event { time, unit_link: driver.N, param }` | the whole schedule, in absolute game minutes |

The schedule is planned in full when the job starts:

| `param` | Meaning |
|---|---|
| 1 | start rest (state 2 → 4) |
| 2 | end rest (state 4 → 2, `on_duty_timer` − 660) |
| 4 | delivery |
| 3 | idle driver looking for work (every few minutes) |

Rules, all matching `def/economy_data.sii`: 62 km/h (`simulation_avg_speed`), at most 660 minutes of driving
(`maximum_driving_time`), then 540 minutes of rest (`sleeping_time`); minutes already driven carry over from the
previous job; ferry time is added to the last leg. The model reproduces the game's own schedules within 2 minutes.

On delivery the game writes the same `profit_log_entry` (revenue, wage, maintenance, fuel, km, cargo, cities,
day) at the end of the driver's, the garage's and the truck's log, and adds revenue − wage − maintenance − fuel
to the bank. In the sample saves the balance changed by exactly that amount.

## Moving a job forward

Offline time Δ is applied by moving the driver's pending events and `job_info.start_time` Δ minutes into the
past and re-sorting the queue. Events that land before "now" are placed right after it; the game then fires
them itself when the save is loaded — rest, wake-up, even the delivery and its payment.

New jobs are written into the driver's existing `job_info`, with state, `on_duty_timer`, current city and a
freshly built event chain (new `economy_event` units cloned from an existing one). Jobs that started and
finished offline become new `profit_log_entry` units in the three logs.

## Verified in the game

| Test | What was written | Result |
|---|---|---|
| E6 | job in progress shifted 1109 min (rest started and ended offline) | both overdue events fired by the game, `on_duty_timer` −660, delivery kept at the shifted time |
| E4 | job shifted past its delivery | the game delivered and paid it once: balance + exactly the entry's net, driver in the destination city |
| E7 | full 72 h sync: new jobs, offline deliveries in all logs, XP and skill levels | new jobs and their schedules kept to the minute, log entries, XP, skills and balance as written |

Repeat them with the developer tool: [in-game-testing.md](in-game-testing.md).

## Money for offline jobs

Revenue = K × `unit_reward_per_km` (from `def/cargo/*.sui`) × units × km × (1 + skill bonus). K, the wage share,
maintenance and fuel per km are calibrated per driver on what the game actually paid. A 1854 km job the game paid
3,342 was estimated at 3,896 (revenue within 1.4 %). Jobs the game itself will pay are recorded, and the estimate is
compared with the real payment after the next game session.

Profit log entries OCS writes are remembered (revenue, km, cargo, company, day) and left out of the calibration, so
after many syncs K still comes only from payments the game made.

## Running costs

`def/economy_data.sii` describes the driver simulation: `fuel_cost_per_km` 1.5–2.0, `driver_maintenance_cost`
1.8–3.0 per km, `driver_max_cargo_damage` 6 %, `cargo_damage_cost` 5 + `cargo_damage_cost_factor` 4 % of the pay per
1 % of damage, `driver_no_return_job_prob` 0.1. There is nothing about breakdowns or fines for hired drivers, and their
trucks' wear stayed at 0 in all 13 sample saves (only the odometer moved).

The sample saves also show what an empty run looks like: an entry with revenue, wage and maintenance 0, fuel only,
`distance_on_job: false`, no cargo, from the delivery city to the garage city (Aberdeen → Bern 1876 km, the same
distance as the job out; Linz → Bern 755 km). OCS does the same: after a delivery away from home, with the game's
probability — or when there is no job the driver may take there — he drives home empty on the usual 62 km/h schedule
with rests, and the trip is booked as such an entry.

Cargo damage is drawn per job between 0 and the maximum (lower with the fragile skill) and taken off the revenue the
way `cargo_damage_cost*` says. K is calibrated net of the average damage, so damage spreads the pay out without
changing its average.

## Game updates

Before a sync OCS checks every unit field it reads or writes (about 70: economy, bank, loans, events, drivers, jobs,
profit logs, garages, offers) for presence and binary type. A missing or changed field blocks writing. A game or save
version newer than the tested one (1.62 / 105) is allowed after one confirmation. The version comes from
`game.log.txt` (`Loaded pack set version`) and `info.sii` (`version`). The written slot is read back and compared
value by value in any case.

## Steam launch option

`OCS.exe --sync %command%`: Steam starts OCS with the game's command line. OCS takes the profile last selected in the
app, syncs if there is an open offline period, then starts the game with the same command line and waits for it, so
Steam tracks the session. A failed sync is reported and the game starts with the normal saves.

## Skills

From `def/skill_data.sii`: long-distance rank caps the job length (400 / 650 / 1000 / 1600 / 2500 / 4000 km),
ADR rank n unlocks the first n classes of 1, 2, 3, 4, 6, 8, urgent jobs need the urgent skill, skill bonuses add
5–30 % to the revenue. With `driver_skilled_job_prob` (0.8) a driver gets a job that uses his skills.

XP per delivery = km × (1 + skill XP bonuses); a driver's level is the cumulative `level_xp` × `driver_xp_scale` (2),
which equals the number of skill points for every driver in the sample saves. A new point goes to the training
priority skill; once it is at 6, to the next skill in order — which is what the sample drivers show.
`training_policy` 3…8 is taken to follow the locale order of skills (ADR, long distance, high value, urgent,
fragile, eco); 4 and 6 are confirmed by real drivers, the rest is inferred.

## Loans

`bank.payment_timer` counts game seconds down to the next daily payment (it fell by 50 660 over 844 game minutes in
the sample saves). Each payment takes ceil(original / (weeks × 7)) from every loan that is at least one game day old
(400 000 over 10 weeks: −5 715 a day; loans taken 1 305 and 1 275 minutes before a payment were skipped and charged
from the next one), plus interest amount × rate / 365 on what is left. For the sample save this gives 13 303; the
game took 13 304.

During a sync OCS takes every payment that falls into the offline time, lowers the loans by the same amounts and
sets the timer to when the next payment is due after loading. The last installment of a loan is never taken offline,
so the game itself closes the loan.

## Mileage and days

The game adds a hired driver's job distance to the truck's `odometer` and `integrity_odometer` at delivery
(+393 for a 393 km job in the samples). OCS does the same for every job that started and finished offline, and for
empty runs.

Game time does not move during a sync; the offline period is placed before the moment the game was closed. A delivery
made x hours into the offline time is booked on the game day of (now − offline time + x), so the in-game statistics
show offline income spread over the days instead of one spike.

## The market while the game is closed

Every offer in the save has an `expiration_time`. Offline, an offer disappears when it expires or when a driver takes
it (drivers are stepped in time order, so two drivers never take the same offer), and the company puts up a new one:
valid for `cargo_validity_min`…`cargo_validity_max` (3–30 h), with `no_cargo_prob` (10 %) of the slot staying empty.
The new offer is one of the cargoes this company ships, to a company that takes that cargo, over a road whose length
is known from other offers or the drivers' logs. Jobs the game gave drivers before (some of them never show up on the
market, like `tmp_00`) can be taken again after the same validity period. A driver at home with nothing within his
limits waits for the market to change, up to a game day, before taking a longer job.
