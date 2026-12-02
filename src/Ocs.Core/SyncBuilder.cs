using System.Globalization;
using Ocs.Sii;

namespace Ocs.Core;

public static class SyncBuilder
{
    public sealed record Output(BsiiDocument Document, PayloadEditor Editor, IReadOnlyList<string> Summary, long MoneyBefore, long MoneyAfter,
        IReadOnlyList<string> WrittenEntries);

    static string S(long v) => v.ToString(CultureInfo.InvariantCulture);

    // "driver.108" → "Driver #108", the way the app names a driver without a custom name
    static string Who(string driverId) => Loc.T("Водитель №", "Driver #") + driverId.Replace("driver.", "");

    public static Output Build(SaveSnapshot snap, SimResult sim, Func<long, string>? money = null, GameDefs? names = null)
    {
        money ??= v => Currency.Euro.Format(v);
        string Route(JobOffer o) => names == null
            ? $"{o.SourceCity} → {o.TargetCity} ({o.CargoToken})"
            : $"{names.CityName(o.SourceCity)} → {names.CityName(o.TargetCity)} ({names.CargoName(o.CargoToken)})";
        string CityOf(string token) => names?.CityName(token) ?? token;
        if (snap.GameTime != sim.BaseGameTime) throw new InvalidOperationException("simulation was computed for a different save");
        var doc = snap.Doc;
        var ed = new PayloadEditor(doc);
        var q = new EventQueueEditor(ed);
        var logs = new ProfitLogAppender(ed);
        var summary = new List<string>();
        long elapsed = sim.Elapsed;
        long now = sim.BaseGameTime;
        long moneyAdd = 0;
        int today = (int)(now / 1440);
        // the offline time lies before "now" in game time (everything was moved back by it),
        // so each delivery is booked on the game day it maps to
        int DayOf(OfflineJob j) => (int)Math.Clamp((j.Schedule.End - elapsed) / 1440, 0, today);

        foreach (var p in sim.Drivers)
        {
            var d = p.Driver;
            var unit = doc.ById(d.Id)!;
            var job = doc.ById(unit.Get("driver_job")) ?? throw new InvalidDataException($"{d.Id} has no job_info unit");

            // adr is written as the mask of ADR classes; this also repairs a rank written by OCS up to 0.3.0
            int adr = int.Parse(unit.Get("adr"), CultureInfo.InvariantCulture);
            int adrAfter = DriverSkills.AdrMask(adr, p.SkillsAfter.Adr);
            if (adrAfter != adr)
            {
                ed.SetValue(unit, "adr", S(adrAfter));
                if (p.SkillsAfter.Adr == p.SkillsBefore.Adr)
                    summary.Add(Loc.T($"{Who(d.Id)}: исправлены классы ADR, неверно записанные старой версией OCS",
                        $"{Who(d.Id)}: ADR classes fixed (an older OCS version wrote them wrong)"));
            }

            if (p.Outcome is DriverOutcome.NativeInProgress or DriverOutcome.NativeDeliveredByGame)
            {
                DriverTransfer.Apply(ed, q, p.NativeShift!);
                summary.Add(p.Outcome == DriverOutcome.NativeInProgress
                    ? Loc.T($"{Who(d.Id)}: рейс {Route(p.Current!.Offer)} продолжается (+{LauncherService.FormatSpan(elapsed)} офлайн)",
                            $"{Who(d.Id)}: job {Route(p.Current!.Offer)} continues (+{LauncherService.FormatSpan(elapsed)} offline)")
                    : Loc.T($"{Who(d.Id)}: рейс {Route(p.Completed[0].Offer)} доставлен офлайн, оплатит игра", $"{Who(d.Id)}: job {Route(p.Completed[0].Offer)} delivered offline, the game pays it"));
                continue;
            }
            if (p.Outcome == DriverOutcome.Unchanged) continue;

            foreach (var c in p.Completed)
            {
                logs.Add(d.Id, c, DayOf(c));
                moneyAdd += c.Pay.Net;
                if (c.Empty)
                {
                    summary.Add(Loc.T($"{Who(d.Id)}: обратного заказа не было, вернулся порожняком {CityOf(c.Offer.SourceCity)} → {CityOf(c.Offer.TargetCity)} {c.Offer.DistanceKm} км, топливо {money(c.Pay.Fuel)}",
                        $"{Who(d.Id)}: no return job, drove home empty {CityOf(c.Offer.SourceCity)} → {CityOf(c.Offer.TargetCity)} {c.Offer.DistanceKm} km, fuel {money(c.Pay.Fuel)}"));
                    continue;
                }
                string dmg = c.DamagePct > 0 ? Loc.T($", груз повреждён {c.DamagePct:0.#} %", $", cargo damage {c.DamagePct:0.#} %") : "";
                summary.Add(Loc.T($"{Who(d.Id)}: доставлен {Route(c.Offer)} {c.Offer.DistanceKm} км, чистыми {money(c.Pay.Net)} (оценка{dmg}), опыт +{c.Xp:N0}",
                    $"{Who(d.Id)}: delivered {Route(c.Offer)} {c.Offer.DistanceKm} km, net {money(c.Pay.Net)} (estimate{dmg}), XP +{c.Xp:N0}"));
            }
            int km = p.Completed.Sum(c => c.Offer.DistanceKm);
            if (km > 0 && logs.TruckOf(d.Id) is { } truck)
            {
                // the game adds a delivered job's distance to both counters at delivery
                foreach (var f in new[] { "odometer", "integrity_odometer" })
                    if (truck[f] != null) ed.SetValue(truck, f, S(truck.GetLong(f) + km));
                summary.Add(Loc.T($"{Who(d.Id)}: пробег грузовика +{km:N0} км", $"{Who(d.Id)}: truck odometer +{km:N0} km"));
            }
            if (p.XpGained > 0)
            {
                ed.SetValue(unit, "experience_points", S(p.SkillsAfter.Xp));
                foreach (var k in DriverSkills.All.Where(k => k != Skill.Adr && p.SkillsAfter[k] != p.SkillsBefore[k]))
                    ed.SetValue(unit, DriverSkills.Field(k), S(p.SkillsAfter[k]));
                int level = p.SkillsBefore.Level(SkillDefsFor(sim));
                foreach (var g in p.Gains)
                    summary.Add(Loc.T($"{Who(d.Id)}: новый уровень {++level}, навык «{DriverSkills.Name(g.Skill)}» → {g.NewRank}",
                        $"{Who(d.Id)}: new level {level}, skill \"{DriverSkills.Name(g.Skill)}\" → {g.NewRank}"));
            }

            var existing = d.Events.Select(e => e.EventId).ToList();
            List<(long Time, int Param)> wanted;
            if (p.Outcome == DriverOutcome.NewJobInProgress)
            {
                var cur = p.Current!;
                var o = cur.Offer;
                var st = cur.Schedule.StateAt(sim.VirtualNow);
                ed.SetValue(job, "cargo", o.Cargo);
                ed.SetValue(job, "source_company", o.SourceCompany);
                ed.SetValue(job, "target_company", o.TargetCompany);
                ed.SetValue(job, "cargo_model_index", "0");
                ed.SetValue(job, "is_articulated", "true");
                ed.SetValue(job, "is_cargo_market_job", "false");
                ed.SetValue(job, "start_time", S(Math.Max(0, cur.Schedule.Start - elapsed)));
                ed.SetValue(job, "planned_distance_km", S(o.DistanceKm));
                ed.SetValue(job, "ferry_time", S(o.FerryMinutes));
                ed.SetValue(job, "ferry_price", S(o.FerryPrice));
                ed.SetValue(job, "urgency", S(o.Urgency));
                ed.SetValue(job, "units_count", S(Math.Max(1, o.Units)));
                ed.SetValue(unit, "state", S((int)st.Phase));
                ed.SetValue(unit, "on_duty_timer", S(st.OnDuty));
                ed.SetValue(unit, "current_city", o.SourceCity);
                wanted = st.Pending.Select(e => (e.Time - elapsed, e.Param)).ToList();
                var left = LauncherService.FormatSpan(Math.Max(0, cur.Schedule.End - sim.VirtualNow));
                summary.Add(Loc.T($"{Who(d.Id)}: новый рейс {Route(o)} {o.DistanceKm} км, {(st.Phase == DriverPhase.Resting ? "отдыхает" : "в пути")}, " +
                                  $"выполнено {cur.Schedule.Progress(sim.VirtualNow):P0}, доставка через {left}",
                                  $"{Who(d.Id)}: new job {Route(o)} {o.DistanceKm} km, {(st.Phase == DriverPhase.Resting ? "resting" : "driving")}, " +
                                  $"{cur.Schedule.Progress(sim.VirtualNow):P0} done, delivery in {left}"));
            }
            else
            {
                // same shape the game leaves after a delivery
                ed.SetValue(job, "cargo", "null");
                ed.SetValue(job, "source_company", "null");
                if (p.Completed.Count > 0) ed.SetValue(job, "target_company", p.Completed[^1].Offer.TargetCompany);
                ed.SetValue(job, "units_count", "0");
                ed.SetValue(unit, "state", S((int)DriverPhase.Idle));
                ed.SetValue(unit, "on_duty_timer", S(Math.Max(0, p.OnDutyAtEnd)));
                ed.SetValue(unit, "current_city", p.CityAtEnd);
                wanted = [(now + 5, 3)];
                summary.Add(Loc.T($"{Who(d.Id)}: свободен в {CityOf(p.CityAtEnd)} ({p.Note})", $"{Who(d.Id)}: idle in {CityOf(p.CityAtEnd)} ({p.Note})"));
            }

            for (int i = 0; i < wanted.Count; i++)
            {
                if (i < existing.Count)
                {
                    var ev = doc.ById(existing[i])!;
                    q.SetTime(ev.Id, wanted[i].Time);
                    ed.SetValue(ev, "param", S(wanted[i].Param));
                }
                else q.Add(wanted[i].Time, d.Id, wanted[i].Param);
            }
            for (int i = wanted.Count; i < existing.Count; i++) q.Remove(existing[i]);
        }

        var bank = doc.ById(doc.OfType("economy").Single().Get("bank"))!;
        if (sim.Loans is { } loans)
        {
            ed.SetValue(bank, "payment_timer", ((float)loans.TimerAfter).ToString("R", CultureInfo.InvariantCulture));
            foreach (var (id, amount) in loans.AmountsAfter)
                if (doc.ById(id) is { } loan && loan.GetLong("amount") != amount) ed.SetValue(loan, "amount", S(amount));
            moneyAdd -= loans.Total;
            if (loans.Payments > 0)
                summary.Add(Loc.T($"Кредиты: платежей за офлайн — {loans.Payments}, всего {money(loans.Total)} (долг −{money(loans.Principal)}, проценты {money(loans.Interest)})",
                    $"Loans: {loans.Payments} daily payment(s) while offline, {money(loans.Total)} in total (debt −{money(loans.Principal)}, interest {money(loans.Interest)})"));
        }
        if (moneyAdd != 0) ed.SetValue(bank, "money_account", S(snap.Money + moneyAdd));
        logs.Commit();
        q.Commit();

        var outDoc = BsiiDocument.Parse(ed.Apply());
        SemanticDiff.VerifyIntent(doc, outDoc, ed);
        CheckInvariants(outDoc, sim);
        return new Output(outDoc, ed, summary, snap.Money, snap.Money + moneyAdd, logs.Keys);
    }

    static SkillDefs SkillDefsFor(SimResult sim) => sim.Skills ?? new SkillDefs();

    static void CheckInvariants(BsiiDocument doc, SimResult sim)
    {
        var economy = doc.OfType("economy").Single();
        var queue = doc.ById(economy.Get("event_queue"))!;
        long prev = long.MinValue;
        foreach (var id in queue.GetArray("data"))
        {
            var ev = doc.ById(id) ?? throw new InvalidDataException($"event_queue references missing {id}");
            long t = ev.GetLong("time");
            if (t < prev) throw new InvalidDataException("event_queue is not sorted");
            prev = t;
        }
        var queued = queue.GetArray("data").ToHashSet();
        if (doc.OfType("economy_event").Any(e => !queued.Contains(e.Id)))
            throw new InvalidDataException("an economy_event is not in the queue");
        foreach (var p in sim.Drivers)
        {
            var u = doc.ById(p.Driver.Id)!;
            if (doc.ById(u.Get("driver_job")) == null) throw new InvalidDataException($"{u.Id}: driver_job dangling");
            foreach (var e in doc.ById(u.Get("profit_log"))!.GetArray("stats_data"))
                if (doc.ById(e) == null) throw new InvalidDataException($"{u.Id}: profit entry {e} dangling");
            var evs = queue.GetArray("data").Select(doc.ById).Where(e => e!.Get("unit_link") == u.Id).ToList();
            if (p.Outcome == DriverOutcome.NewJobInProgress && evs.Count(e => e!.Get("param") == "4") != 1)
                throw new InvalidDataException($"{u.Id}: new job must have exactly one delivery event");
            foreach (var k in DriverSkills.All)
            {
                int v = int.Parse(u.Get(DriverSkills.Field(k)), CultureInfo.InvariantCulture);
                // adr holds one bit per ADR class (6 classes), the other skills a rank 0..6
                if (v < 0 || v > (k == Skill.Adr ? (1 << 6) - 1 : 6))
                    throw new InvalidDataException($"{u.Id}: skill {k} out of range");
            }
        }
    }
}

sealed class ProfitLogAppender(PayloadEditor ed)
{
    readonly Dictionary<string, List<string>> _appends = [];
    readonly BsiiDocument _doc = ed.Source;
    public List<string> Keys { get; } = [];

    public void Add(string driverId, OfflineJob job, int day)
    {
        var template = _doc.OfType("profit_log_entry").FirstOrDefault(e => e.Get("cargo").Length > 0)
            ?? _doc.OfType("profit_log_entry").First();
        var o = job.Offer;
        var values = job.Empty ? new Dictionary<string, string>
        {
            // what the game writes for a trip home without cargo
            ["revenue"] = "0", ["wage"] = "0", ["maintenance"] = "0",
            ["fuel"] = job.Pay.Fuel.ToString(CultureInfo.InvariantCulture),
            ["distance"] = o.DistanceKm.ToString(CultureInfo.InvariantCulture),
            ["distance_on_job"] = "false",
            ["cargo_count"] = "0", ["cargo"] = "",
            ["source_city"] = Trim12(o.SourceCity), ["source_company"] = Trim12(o.SourceName),
            ["destination_city"] = Trim12(o.TargetCity), ["destination_company"] = "",
            ["timestamp_day"] = day.ToString(CultureInfo.InvariantCulture),
        } : new Dictionary<string, string>
        {
            ["revenue"] = job.Pay.Revenue.ToString(CultureInfo.InvariantCulture),
            ["wage"] = job.Pay.Wage.ToString(CultureInfo.InvariantCulture),
            ["maintenance"] = job.Pay.Maintenance.ToString(CultureInfo.InvariantCulture),
            ["fuel"] = job.Pay.Fuel.ToString(CultureInfo.InvariantCulture),
            ["distance"] = o.DistanceKm.ToString(CultureInfo.InvariantCulture),
            ["distance_on_job"] = "true",
            ["cargo_count"] = Math.Max(1, o.Units).ToString(CultureInfo.InvariantCulture),
            ["cargo"] = Trim12(o.CargoToken),
            ["source_city"] = Trim12(o.SourceCity),
            ["source_company"] = Trim12(o.SourceName),
            ["destination_city"] = Trim12(o.TargetCity),
            ["destination_company"] = Trim12(o.TargetName),
            ["timestamp_day"] = day.ToString(CultureInfo.InvariantCulture),
        };
        Keys.Add(Economics.EntryKey(values["revenue"], values["distance"], values["cargo"], values["source_company"], values["timestamp_day"]));
        foreach (var log in LogsFor(driverId))
        {
            var id = ed.InsertClone(template, values);
            if (!_appends.TryGetValue(log, out var l)) _appends[log] = l = [];
            l.Add(id);
        }
    }

    static string Trim12(string token) => token.Length <= 12 ? token : token[..12];

    public SiiUnit? TruckOf(string driverId)
    {
        var garage = _doc.OfType("garage").FirstOrDefault(g => g.GetArray("drivers").Contains(driverId));
        if (garage == null) return null;
        int slot = Array.IndexOf(garage.GetArray("drivers"), driverId);
        var vehicles = garage.GetArray("vehicles");
        return slot < 0 || slot >= vehicles.Length || vehicles[slot] == "null" ? null : _doc.ById(vehicles[slot]);
    }

    IEnumerable<string> LogsFor(string driverId)
    {
        var driver = _doc.ById(driverId)!;
        yield return driver.Get("profit_log");
        var garage = _doc.OfType("garage").FirstOrDefault(g => g.GetArray("drivers").Contains(driverId));
        if (garage == null) yield break;
        yield return garage.Get("profit_log");
        int slot = Array.IndexOf(garage.GetArray("drivers"), driverId);
        var vehicles = garage.GetArray("vehicles");
        if (slot < 0 || slot >= vehicles.Length || vehicles[slot] == "null") yield break;
        var player = _doc.ById(_doc.OfType("economy").Single().Get("player"))!;
        int ti = Array.IndexOf(player.GetArray("trucks"), vehicles[slot]);
        var truckLogs = player.GetArray("truck_profit_logs");
        if (ti >= 0 && ti < truckLogs.Length) yield return truckLogs[ti];
    }

    public void Commit()
    {
        foreach (var (logId, ids) in _appends)
        {
            var log = _doc.ById(logId)!;
            ed.SetIdArray(log, "stats_data", [.. log.GetArray("stats_data"), .. ids]);
        }
    }
}
