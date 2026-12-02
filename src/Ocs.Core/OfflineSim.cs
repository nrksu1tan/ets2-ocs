using System.Globalization;
using Ocs.Sii;

namespace Ocs.Core;

public enum NextJobPolicy
{
    Offline,
    GameOnly,
}

public enum DriverOutcome { Unchanged, NativeInProgress, NativeDeliveredByGame, NewJobInProgress, Idle }

public sealed record OfflineJob(int Seq, JobOffer Offer, JobSchedule Schedule, bool Native, PayEstimate Pay, long Xp, IReadOnlyList<Skill> Skills,
    double DamagePct = 0)
{
    public bool Empty => Offer.Origin == JobOffer.EmptyReturn;
}

public sealed record DriverPlan(
    DriverSnapshot Driver, DriverOutcome Outcome,
    IReadOnlyList<OfflineJob> Completed, OfflineJob? Current, ShiftPlan? NativeShift,
    string CityAtEnd, DriverPhase PhaseAtEnd, int OnDutyAtEnd, string Note,
    DriverSkills SkillsBefore, DriverSkills SkillsAfter, IReadOnlyList<SkillGain> Gains, bool NoJobs = false, OfflineJob? EmptyRun = null)
{
    public long EstimatedNet => Outcome == DriverOutcome.NativeDeliveredByGame ? 0 : Completed.Sum(j => j.Pay.Net);
    public long XpGained => SkillsAfter.Xp - SkillsBefore.Xp;
}

public sealed record SimResult(long BaseGameTime, long Elapsed, NextJobPolicy Policy, IReadOnlyList<DriverPlan> Drivers, SkillDefs? Skills = null,
    LoanPlan? Loans = null)
{
    public long VirtualNow => BaseGameTime + Elapsed;
    public long EstimatedNet => Drivers.Sum(d => d.EstimatedNet);
    // what the balance changes by: the drivers' offline jobs minus the loan payments that fell into the offline time
    public long MoneyChange => EstimatedNet - (Loans?.Total ?? 0);
    public bool HasChanges => Drivers.Any(d => d.Outcome != DriverOutcome.Unchanged);
}

public static class OfflineSim
{
    const int MaxSteps = 5000;

    // Drivers share one market, so they are stepped in time order: whoever is ready first picks first.
    public static SimResult Run(SaveSnapshot snap, Market market, Economics econ, long elapsedMinutes, string seed, NextJobPolicy policy)
    {
        if (elapsedMinutes < 0) throw new ArgumentOutOfRangeException(nameof(elapsedMinutes));
        var live = new MarketSim(market, seed, econ.Defs.Skills, HistoryRoutes(market, econ));
        var plans = new DriverPlan?[snap.Drivers.Count];
        var queue = new PriorityQueue<(int Index, IEnumerator<long> Steps), (long Time, int Index)>();
        for (int i = 0; i < snap.Drivers.Count; i++)
        {
            int at = i;
            var steps = PlanDriver(snap, live, econ, snap.Drivers[i], elapsedMinutes, seed, policy, p => plans[at] = p).GetEnumerator();
            if (steps.MoveNext()) queue.Enqueue((i, steps), (steps.Current, i));
        }
        while (queue.TryDequeue(out var run, out _))
            if (run.Steps.MoveNext()) queue.Enqueue(run, (run.Steps.Current, run.Index));

        var loans = elapsedMinutes > 0 ? Loans.Plan(snap.Doc, snap.GameTime, elapsedMinutes) : null;
        return new SimResult(snap.GameTime, elapsedMinutes, policy, plans.Select(p => p!).ToList(), econ.Defs.Skills, loans);
    }

    // jobs the game gave the drivers before: the game hands such jobs to hired drivers outside the visible market
    static List<JobOffer> HistoryRoutes(Market market, Economics econ)
    {
        var list = new List<JobOffer>();
        var seen = new HashSet<string>();
        foreach (var h in econ.History.Where(h => h.DriverId != null && h.Distance > 0))
        {
            var o = new JobOffer($"company.volatile.{h.SourceCompany}.{h.SourceCity}",
                $"company.volatile.{h.DestinationCompany}.{h.DestinationCity}", "cargo." + h.Cargo,
                h.Distance, market.Road(h.SourceCity, h.DestinationCity)?.Ferry ?? 0, 0, h.Units, "1", 0, "history");
            if (!market.HasCompany(o.SourceCompany) || !market.HasCompany(o.TargetCompany) || !seen.Add(Key(o))) continue;
            list.Add(o);
        }
        return list;
    }

    // yields the game minute at which the driver next looks at the market; reports the plan through done()
    static IEnumerable<long> PlanDriver(SaveSnapshot snap, MarketSim market, Economics econ, DriverSnapshot d, long elapsed, string seed,
        NextJobPolicy policy, Action<DriverPlan> done)
    {
        long v0 = snap.GameTime, vEnd = v0 + elapsed;
        var defs = econ.Defs;
        var skills0 = DriverSkills.From(d.AllFields, defs.Skills);
        var skills = skills0;
        var gains = new List<SkillGain>();
        var completed = new List<OfflineJob>();
        var phase0 = (DriverPhase)int.Parse(d.State, CultureInfo.InvariantCulture);
        string city = d.CurrentCity;
        int used = (int)d.OnDutyTimer;
        long t;

        DriverPlan Plan(DriverOutcome o, OfflineJob? cur, ShiftPlan? shift, string c, DriverPhase ph, int duty, string note, bool noJobs = false,
            OfflineJob? empty = null) =>
            new(d, o, completed, cur, shift, c, ph, duty, note, skills0, skills, gains, noJobs, empty);

        void Deliver(OfflineJob job)
        {
            completed.Add(job);
            var (after, g) = skills.AddXp(job.Xp, defs.Skills, job.Seq);
            skills = after;
            gains.AddRange(g);
        }

        bool hasNativeJob = d.Job is { Cargo: not "null" } && d.Events.Any(e => e.Param == "4");
        if (elapsed == 0)
        {
            done(Plan(DriverOutcome.Unchanged, hasNativeJob ? NativeJob(snap, d, econ, skills) : null, null, city, phase0, used, ""));
            yield break;
        }

        if (hasNativeJob)
        {
            var native = NativeJob(snap, d, econ, skills);
            if (native.Schedule.End > vEnd || policy == NextJobPolicy.GameOnly)
            {
                var shift = DriverTransfer.Plan(snap, d.Id, elapsed, OverdueMode.Clamp);
                if (native.Schedule.End > vEnd)
                {
                    done(Plan(DriverOutcome.NativeInProgress, native, shift, city, native.Schedule.StateAt(vEnd).Phase, -1, ""));
                    yield break;
                }
                completed.Add(native);
                done(Plan(DriverOutcome.NativeDeliveredByGame, null, shift, native.Offer.TargetCity, DriverPhase.Idle, -1,
                    Loc.T("доставка будет оплачена игрой после загрузки", "the game pays this delivery after load")));
                yield break;
            }
            Deliver(native);
            city = native.Offer.TargetCity;
            used = (int)d.OnDutyTimer - JobSchedule.ShiftMinutes * d.Events.Count(e => e.Param == "2");
            t = native.Schedule.End + JobSchedule.SearchMinutes;
        }
        else
        {
            if (policy == NextJobPolicy.GameOnly)
            {
                done(Plan(DriverOutcome.Unchanged, null, null, city, phase0, used, ""));
                yield break;
            }
            var why = WhyCannotWork(snap, d);
            if (why != null)
            {
                done(Plan(DriverOutcome.Unchanged, null, null, city, phase0, used, why));
                yield break;
            }
            if (int.TryParse(d.ReadinessTimer, out var idleFor) && idleFor >= JobSchedule.RestMinutes) used = 0;
            t = v0 + JobSchedule.SearchMinutes;
        }

        long waitingSince = -1;
        for (int seq = 1; seq <= MaxSteps; seq++)
        {
            var outcome = completed.Count > 0 ? DriverOutcome.Idle : DriverOutcome.Unchanged;
            if (t > vEnd)
            {
                done(Plan(outcome, null, null, city, DriverPhase.Idle, used, Loc.T("ищет заказ", "looking for a job")));
                yield break;
            }
            yield return t;

            // a driver at home waits up to a game day for a job within his limits before taking a longer one
            bool mayStretch = waitingSince >= 0 && t - waitingSince >= 1440;
            var offer = Pick(market, econ, d.Id, skills, city, t, mayStretch, new Random(Seed(seed, d.Id, seq)));
            bool away = completed.Count > 0 && !completed[^1].Empty && city != d.Hometown && d.Hometown.Length > 0;
            // no job he may take here, or driver_no_return_job_prob: the driver goes home empty
            if (away && (offer == null || offer.Origin == JobOffer.OverRange
                         || new Random(Seed(seed + "|return", d.Id, seq)).NextDouble() < defs.Skills.NoReturnJobProb)
                && EmptyReturn(market.Market, econ, d, city, completed[^1], t, used, seq) is { } back)
            {
                if (back.Schedule.End > vEnd)
                {
                    done(Plan(outcome, null, null, city, DriverPhase.Idle, used,
                        Loc.T("нет обратного заказа, едет домой порожняком", "no return job, driving home empty"), empty: back));
                    yield break;
                }
                completed.Add(back);
                city = d.Hometown;
                used = back.Schedule.UsedAtEnd;
                t = back.Schedule.End + JobSchedule.SearchMinutes;
                waitingSince = -1;
                continue;
            }
            if (offer == null || (offer.Origin == JobOffer.OverRange && !mayStretch))
            {
                // wait until the market in this city changes
                long next = market.NextChange(city, t);
                if (waitingSince < 0) waitingSince = t;
                if (next == long.MaxValue)
                {
                    done(Plan(outcome, null, null, city, DriverPhase.Idle, used,
                        Loc.T($"нет подходящих заказов в {defs.CityName(city)}, ждёт запуска игры",
                              $"no suitable jobs in {defs.CityName(city)}, waits until you start the game"), noJobs: true));
                    yield break;
                }
                t = Math.Max(next, t + 1);
                continue;
            }

            market.Take(offer, t);
            waitingSince = -1;
            var sched = JobSchedule.Build(t, used, offer.DistanceKm, offer.FerryMinutes);
            var job = MakeJob(seq, offer, sched, false, econ, d.Id, skills, new Random(Seed(seed + "|damage", d.Id, seq)));
            if (sched.End > vEnd)
            {
                var st = sched.StateAt(vEnd);
                done(Plan(DriverOutcome.NewJobInProgress, job, null, offer.SourceCity, st.Phase, st.OnDuty, ""));
                yield break;
            }
            Deliver(job);
            city = offer.TargetCity;
            used = sched.UsedAtEnd;
            t = sched.End + JobSchedule.SearchMinutes;
        }
        throw new InvalidOperationException($"{d.Id}: more than {MaxSteps} offline steps");
    }

    static OfflineJob MakeJob(int seq, JobOffer o, JobSchedule s, bool native, Economics econ, string driverId, DriverSkills sk, Random? damage = null)
    {
        var used = SkillRules.Used(sk, econ.Defs, o.CargoToken, o.DistanceKm, o.Urgency);
        var pay = econ.Estimate(driverId, sk, o.CargoToken, o.DistanceKm, o.Units, o.Urgency);
        if (damage == null) return new OfflineJob(seq, o, s, native, pay, SkillRules.Xp(econ.Defs.Skills, o.DistanceKm, used), used);
        double dmg = econ.CargoDamage(sk, damage.NextDouble());
        return new OfflineJob(seq, o, s, native, econ.WithDamage(driverId, sk, pay, dmg), SkillRules.Xp(econ.Defs.Skills, o.DistanceKm, used), used, dmg);
    }

    static OfflineJob? EmptyReturn(Market market, Economics econ, DriverSnapshot d, string city, OfflineJob last, long t, int used, int seq)
    {
        string home = d.Hometown;
        int km = 0, ferry = 0;
        if (last.Offer.SourceCity == home && last.Offer.TargetCity == city) (km, ferry) = (last.Offer.DistanceKm, last.Offer.FerryMinutes);
        else if (market.Road(city, home) is { } road) (km, ferry) = (road.Km, road.Ferry);
        if (km <= 0) return null;
        var offer = new JobOffer(last.Offer.TargetCompany, "company.volatile.." + home, "null", km, ferry, 0, 0, "0", 0, JobOffer.EmptyReturn);
        return new OfflineJob(seq, offer, JobSchedule.Build(t, used, km, ferry), false, econ.EmptyRun(d.Id, km), 0, []);
    }

    static OfflineJob NativeJob(SaveSnapshot snap, DriverSnapshot d, Economics econ, DriverSkills sk)
    {
        var j = d.Job!;
        var events = d.Events.OrderBy(e => e.Time).Select(e => new ScheduledEvent(e.Time, int.Parse(e.Param, CultureInfo.InvariantCulture))).ToList();
        var unit = snap.Doc.ById(j.Id);
        int units = int.TryParse(unit?.Get("units_count"), out var u) ? u : 1;
        int urgency = int.TryParse(unit?.Get("urgency"), out var ur) ? ur : 0;
        var offer = new JobOffer(j.SourceCompany, j.TargetCompany, j.Cargo, (int)j.PlannedDistanceKm,
            int.TryParse(j.FerryTime, out var f) ? f : 0, 0, units, "1", urgency, "save");
        var sched = new JobSchedule(j.StartTime, 0, JobSchedule.DriveMinutesFor(offer.DistanceKm), offer.FerryMinutes, events);
        return MakeJob(0, offer, sched, true, econ, d.Id, sk);
    }

    static string? WhyCannotWork(SaveSnapshot snap, DriverSnapshot d)
    {
        if (d.UndrivableTimer is not ("0" or "")) return Loc.T("грузовик сломан", "the truck is broken");
        var garage = snap.Doc.ById(d.Garage);
        if (garage == null) return Loc.T("нет гаража", "no garage");
        int slot = Array.IndexOf(garage.GetArray("drivers"), d.Id);
        var vehicles = garage.GetArray("vehicles");
        if (slot < 0 || slot >= vehicles.Length || vehicles[slot] == "null") return Loc.T("нет грузовика", "no truck");
        return null;
    }

    static JobOffer? Pick(MarketSim market, Economics econ, string driverId, DriverSkills sk, string city, long t, bool mayStretch, Random rng)
    {
        int maxKm = econ.MaxKm(sk);
        bool Hauls(JobOffer o) => econ.MayHaul(driverId, sk.Adr, o.CargoToken) && (o.Urgency == 0 || sk.Urgent > 0);
        bool Allowed(JobOffer o) => o.DistanceKm <= maxKm && Hauls(o);

        var offers = market.Available(city, t);
        var candidates = offers.Where(Allowed).Concat(market.HistoryAvailable(city, t).Where(Allowed)).ToList();
        if (candidates.Count == 0)
        {
            var shortest = offers.Where(Hauls).OrderBy(o => o.DistanceKm).ThenBy(Key, StringComparer.Ordinal).FirstOrDefault();
            return shortest == null ? null : shortest with { Origin = JobOffer.OverRange };
        }

        var profitable = candidates.Where(o => econ.Estimate(driverId, sk, o.CargoToken, o.DistanceKm, o.Units, o.Urgency).Net > 0).ToList();
        if (profitable.Count > 0) candidates = profitable;
        candidates.Sort((a, b) => string.CompareOrdinal(Key(a), Key(b)));

        // driver_skilled_job_prob: most of the time the driver gets a job that uses his skills
        if (rng.NextDouble() < econ.Defs.Skills.SkilledJobProb)
        {
            var skilled = candidates
                .Select(o => (o, w: SkillRules.Used(sk, econ.Defs, o.CargoToken, o.DistanceKm, o.Urgency).Sum(k => sk[k])))
                .Where(x => x.w > 0).ToList();
            if (skilled.Count > 0)
            {
                double roll = rng.NextDouble() * skilled.Sum(x => x.w);
                foreach (var (o, w) in skilled) { roll -= w; if (roll <= 0) return o; }
                return skilled[^1].o;
            }
        }
        return candidates[rng.Next(candidates.Count)];
    }

    internal static string Key(JobOffer o) => o.SourceCompany + "|" + o.TargetCompany + "|" + o.Cargo + "|" + o.DistanceKm.ToString(CultureInfo.InvariantCulture);

    internal static int Seed(string seed, string driverId, int seq)
    {
        uint h = 2166136261;
        foreach (var c in $"{seed}|{driverId}|{seq}") { h ^= c; h *= 16777619; }
        return (int)(h & 0x7FFFFFFF);
    }
}
