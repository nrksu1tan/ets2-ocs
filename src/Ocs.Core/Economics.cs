using System.Globalization;
using Ocs.Sii;

namespace Ocs.Core;

public sealed record PayEstimate(long Revenue, long Wage, long Maintenance, long Fuel)
{
    public long Net => Revenue - Wage - Maintenance - Fuel;
}

public sealed record HistoryEntry(string? DriverId, string Cargo, string SourceCity, string SourceCompany,
    string DestinationCity, string DestinationCompany, int Distance, int Units, long Revenue, long Wage, long Maintenance, long Fuel);

public sealed class Economics
{
    public IReadOnlyList<HistoryEntry> History { get; }
    readonly Dictionary<string, double> _cargoRate;
    readonly double _rate, _wageShare, _maintPerKm, _fuelPerKm;
    readonly Dictionary<string, (double Wage, double Maint, double Fuel)> _driver = [];
    readonly Dictionary<string, DriverSkills> _skills = [];
    readonly GameDefs _defs;
    readonly Dictionary<string, double> _kDriver = [];
    readonly double _k;
    public GameDefs Defs => _defs;

    Economics(List<HistoryEntry> history, IReadOnlyDictionary<string, DriverSkills> skills, GameDefs defs)
    {
        History = history;
        _skills = new(skills);
        _defs = defs;
        var withDef = history.Where(h => h.Distance > 0 && h.Revenue > 0 && defs.Cargo.ContainsKey(h.Cargo)).ToList();
        double K(HistoryEntry h)
        {
            double bonus = h.DriverId != null && _skills.TryGetValue(h.DriverId, out var sk)
                ? SkillRules.RevenueBonus(sk, defs.Skills, SkillRules.Used(sk, defs, h.Cargo, h.Distance, 0)) : 0;
            var sk2 = h.DriverId != null ? _skills.GetValueOrDefault(h.DriverId) : null;
            return h.Revenue / (defs.Cargo[h.Cargo].UnitRewardPerKm * Math.Max(1, h.Units) * h.Distance * (1 + bonus) * MeanDamageFactor(sk2));
        }
        _k = withDef.Count > 0 ? Median(withDef.Select(K)) : 1.27;
        foreach (var g in withDef.Where(h => h.DriverId != null).GroupBy(h => h.DriverId!))
            _kDriver[g.Key] = Median(g.Select(K));
        var paid = history.Where(h => h.Distance > 0 && h.Revenue > 0).ToList();
        _cargoRate = paid.GroupBy(h => h.Cargo).ToDictionary(g => g.Key, g => Median(g.Select(Rate)));
        var ordinary = paid.Where(h => !h.Cargo.StartsWith("tmp_", StringComparison.Ordinal)).ToList();
        _rate = ordinary.Count > 0 ? Median(ordinary.Select(Rate)) : 0.85;
        _wageShare = paid.Count > 0 ? Median(paid.Select(h => (double)h.Wage / h.Revenue)) : 0.72;
        _maintPerKm = paid.Count > 0 ? Median(paid.Select(h => (double)h.Maintenance / h.Distance)) : 2.5;
        _fuelPerKm = paid.Count > 0 ? Median(paid.Select(h => (double)h.Fuel / h.Distance)) : 1.8;
        foreach (var g in paid.Where(h => h.DriverId != null).GroupBy(h => h.DriverId!))
            _driver[g.Key] = (Median(g.Select(h => (double)h.Wage / h.Revenue)),
                              Median(g.Select(h => (double)h.Maintenance / h.Distance)),
                              Median(g.Select(h => (double)h.Fuel / h.Distance)));
    }

    static double Rate(HistoryEntry h) => (double)h.Revenue / h.Distance / Math.Max(1, h.Units);

    static double Median(IEnumerable<double> xs)
    {
        var a = xs.Order().ToArray();
        return a.Length == 0 ? 0 : a.Length % 2 == 1 ? a[a.Length / 2] : (a[a.Length / 2 - 1] + a[a.Length / 2]) / 2;
    }

    public static string EntryKey(string revenue, string distance, string cargo, string sourceCompany, string day) =>
        string.Join('|', revenue, distance, cargo, sourceCompany, day);

    // exclude: keys of entries OCS wrote itself, so the calibration only learns from what the game paid
    public static Economics Load(BsiiDocument doc, GameDefs? defs = null, IReadOnlySet<string>? exclude = null)
    {
        var inv = CultureInfo.InvariantCulture;
        var economy = doc.OfType("economy").Single();
        var player = doc.ById(economy.Get("player"))!;
        var history = new List<HistoryEntry>();
        var seen = new HashSet<string>();
        var skills = new Dictionary<string, DriverSkills>();

        void Collect(string? driverId, string logId)
        {
            var log = doc.ById(logId);
            if (log == null) return;
            foreach (var eid in log.GetArray("stats_data"))
            {
                var e = doc.ById(eid);
                if (e == null || e.Get("cargo").Length == 0 || e.Get("distance_on_job") != "true") continue;
                var key = EntryKey(e.Get("revenue"), e.Get("distance"), e.Get("cargo"), e.Get("source_company"), e.Get("timestamp_day"));
                if (!seen.Add(key) || exclude?.Contains(key) == true) continue;
                history.Add(new HistoryEntry(driverId, e.Get("cargo"), e.Get("source_city"), e.Get("source_company"),
                    e.Get("destination_city"), e.Get("destination_company"), int.Parse(e.Get("distance"), inv),
                    int.Parse(e.Get("cargo_count"), inv), e.GetLong("revenue"), e.GetLong("wage"), e.GetLong("maintenance"), e.GetLong("fuel")));
            }
        }

        foreach (var id in player.GetArray("drivers"))
        {
            var d = doc.ById(id);
            if (d?.TypeName != "driver_ai") continue;
            skills[d.Id] = DriverSkills.From(d.Fields.Where(f => !f.IsArray).ToDictionary(f => f.Name, f => f.Value), (defs ?? GameDefs.Empty).Skills);
            Collect(d.Id, d.Get("profit_log"));
        }
        foreach (var logId in player.GetArray("truck_profit_logs")) Collect(null, logId);
        return new Economics(history, skills, defs ?? GameDefs.Empty);
    }

    public DriverSkills SkillsOf(string driverId) => _skills.GetValueOrDefault(driverId) ?? new DriverSkills(0, 0, 0, 0, 0, 0, 0, 0);

    public PayEstimate Estimate(string driverId, string cargoToken, int km, int units) =>
        Estimate(driverId, SkillsOf(driverId), cargoToken, km, units, 0);

    public PayEstimate Estimate(string driverId, DriverSkills sk, string cargoToken, int km, int units, int urgency)
    {
        var (wage, maint, fuel) = _driver.TryGetValue(driverId, out var d) ? d : (_wageShare, _maintPerKm, _fuelPerKm);
        double perUnitKm = _defs.Cargo.TryGetValue(cargoToken, out var c)
            ? _kDriver.GetValueOrDefault(driverId, _k) * c.UnitRewardPerKm
                * (1 + SkillRules.RevenueBonus(sk, _defs.Skills, SkillRules.Used(sk, _defs, cargoToken, km, urgency))) * MeanDamageFactor(sk)
            : _cargoRate.TryGetValue(cargoToken, out var r) ? r : _rate;
        long revenue = (long)Math.Round(perUnitKm * km * Math.Max(1, units));
        return new PayEstimate(revenue, (long)Math.Round(revenue * wage), (long)Math.Round(maint * km), (long)Math.Round(fuel * km));
    }

    public HashSet<string> KnownCargo(string driverId)
    {
        int myAdr = SkillsOf(driverId).Adr;
        return History.Where(h => h.DriverId != null && SkillsOf(h.DriverId).Adr <= myAdr)
            .Select(h => h.Cargo).ToHashSet();
    }

    static readonly string[] AdrHints =
    [
        "acid", "acet", "ammon", "chlor", "cyan", "diesel", "dynam", "explos", "firew", "fuel", "gasol", "hydrog",
        "kero", "lpg", "methan", "nitr", "petrol", "pestic", "phosph", "propan", "radio", "sulf", "toxic", "uran",
        "magnes", "potass", "sodium", "ethan", "glycol", "chem", "aerosol", "solvent", "lithium", "oxyg", "argon",
        "helium", "butan", "arsen", "mercur", "caustic", "peroxid", "fertil", "bleach", "tank_", "adr",
    ];

    public bool MayHaul(string driverId, string cargoToken) => MayHaul(driverId, SkillsOf(driverId).Adr, cargoToken);

    public bool MayHaul(string driverId, int adrRank, string cargoToken)
    {
        if (_defs.Cargo.ContainsKey(cargoToken)) return _defs.DriverMayHaul(adrRank, cargoToken);
        return adrRank > 0 || KnownCargo(driverId).Contains(cargoToken) ||
               !AdrHints.Any(h => cargoToken.Contains(h, StringComparison.Ordinal));
    }

    public double RevenueFactor(string driverId) => _kDriver.GetValueOrDefault(driverId, _k);

    public int CalibratedOn(string driverId) => History.Count(h => h.DriverId == driverId);

    // driver_max_cargo_damage "decreases with skill"; the formula is not in the game files,
    // OCS takes the fragile cargo skill: -10 % of the maximum per rank
    double MaxDamage(DriverSkills? sk) => _defs.Skills.MaxCargoDamage * (1 - 0.1 * Math.Clamp(sk?.Fragile ?? 0, 0, 6));

    double MeanDamageFactor(DriverSkills? sk) => 1 - _defs.Skills.CargoDamageCostFactor * MaxDamage(sk) / 2;

    public double CargoDamage(DriverSkills sk, double roll) => Math.Round(roll * MaxDamage(sk), 1);

    // Estimate() is the average job; this turns it into one job with the given damage (same mean)
    public PayEstimate WithDamage(string driverId, DriverSkills sk, PayEstimate pay, double damagePct)
    {
        if (pay.Revenue <= 0) return pay;
        var r = _defs.Skills;
        double clean = pay.Revenue / MeanDamageFactor(sk);
        long revenue = Math.Max(0, (long)Math.Round(clean * (1 - r.CargoDamageCostFactor * damagePct) - r.CargoDamageCost * damagePct));
        double wage = _driver.TryGetValue(driverId, out var d) ? d.Wage : _wageShare;
        return pay with { Revenue = revenue, Wage = (long)Math.Round(revenue * wage) };
    }

    // the game books a trip home without cargo as fuel only (revenue, wage and maintenance are 0)
    public PayEstimate EmptyRun(string driverId, int km)
    {
        double fuel = _driver.TryGetValue(driverId, out var d) ? d.Fuel : _fuelPerKm;
        return new PayEstimate(0, 0, 0, (long)Math.Round(fuel * km));
    }

    public int MaxKm(DriverSkills sk) => (int)_defs.Skills.MaxDistance(sk.LongDist);
}
