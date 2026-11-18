using System.Globalization;
using Ocs.Sii;

namespace Ocs.Core;

public sealed record JobOffer(
    string SourceCompany, string TargetCompany, string Cargo, int DistanceKm, int FerryMinutes, int FerryPrice,
    int Units, string FillRatio, int Urgency, string Origin, long Expires = long.MaxValue)
{
    public string SourceCity => SourceCompany.Split('.')[^1];
    public string TargetCity => TargetCompany.Split('.')[^1];
    public string SourceName => SourceCompany.Split('.')[^2];
    public string TargetName => TargetCompany.Split('.')[^2];
    public string CargoToken => Cargo.Split('.')[^1];

    public const string OverRange = "market-over-range";
    public const string EmptyReturn = "empty-return";
    public const string Regenerated = "market-new";
}

// The freight market as it is in the save, plus what is needed to make new offers like the game does:
// which cargo each company ships, which companies take each cargo, and road distances between cities.
public sealed class Market
{
    readonly Dictionary<string, List<JobOffer>> _byCity = [];
    readonly List<JobOffer> _all = [];
    readonly Dictionary<string, List<JobOffer>> _shipped = [];
    readonly Dictionary<string, HashSet<string>> _takers = [];
    readonly Dictionary<(string, string), (int Km, int Ferry, int FerryPrice)> _roads = [];
    readonly HashSet<string> _companies = [];
    readonly HashSet<string> _learned = [];
    public int Count { get; private set; }

    public IReadOnlyList<JobOffer> From(string city) => _byCity.TryGetValue(city, out var l) ? l : [];
    public IReadOnlyList<JobOffer> All => _all;
    public bool HasCompany(string id) => _companies.Count == 0 || _companies.Contains(id);

    public (int Km, int Ferry, int FerryPrice)? Road(string from, string to) =>
        _roads.TryGetValue((from, to), out var r) ? r : _roads.TryGetValue((to, from), out r) ? r : null;

    public static Market Load(BsiiDocument doc)
    {
        var m = new Market();
        var inv = CultureInfo.InvariantCulture;
        foreach (var company in doc.OfType("company"))
        {
            if (!company.Id.StartsWith("company.volatile.", StringComparison.Ordinal)) continue;
            m._companies.Add(company.Id);
            foreach (var offerId in company.GetArray("job_offer"))
            {
                var o = doc.ById(offerId);
                if (o == null) continue;
                var target = o.Get("target");
                var cargo = o.Get("cargo");
                if (string.IsNullOrEmpty(target) || cargo is "" or "null") continue;
                // expiration_time near uint max means "never"
                long expires = long.TryParse(o.Get("expiration_time"), NumberStyles.Integer, inv, out var e) && e < 4_000_000_000 ? e : long.MaxValue;
                var offer = new JobOffer(
                    company.Id, "company.volatile." + target, cargo,
                    int.Parse(o.Get("shortest_distance_km"), inv), int.Parse(o.Get("ferry_time"), inv),
                    int.Parse(o.Get("ferry_price"), inv), int.Parse(o.Get("units_count"), inv),
                    o.Get("fill_ratio"), int.Parse(o.Get("urgency"), inv), "market", expires);
                if (offer.DistanceKm <= 0) continue;
                if (!m._byCity.TryGetValue(offer.SourceCity, out var list)) m._byCity[offer.SourceCity] = list = [];
                list.Add(offer);
                m._all.Add(offer);
                m.Learn(offer);
                m.Count++;
            }
        }
        return m;
    }

    // jobs the game gave drivers (profit logs) count as shipped cargo and known roads too
    public void Learn(JobOffer o)
    {
        lock (_learned)
            if (!_learned.Add(OfflineSim.Key(o))) return;
        if (!_shipped.TryGetValue(o.SourceCompany, out var s)) _shipped[o.SourceCompany] = s = [];
        s.Add(o);
        if (!_takers.TryGetValue(o.Cargo, out var t)) _takers[o.Cargo] = t = [];
        t.Add(o.TargetCompany);
        var key = (o.SourceCity, o.TargetCity);
        if (!_roads.TryGetValue(key, out var r) || o.DistanceKm < r.Km) _roads[key] = (o.DistanceKm, o.FerryMinutes, o.FerryPrice);
    }

    // a new offer of the given company: one of its cargoes to a company that takes that cargo, over a known road
    public JobOffer? Generate(string company, Random rng, long expires)
    {
        if (!_shipped.TryGetValue(company, out var shipped) || shipped.Count == 0) return null;
        var basis = shipped[rng.Next(shipped.Count)];
        var targets = _takers.GetValueOrDefault(basis.Cargo)?
            .Where(t => t.Split('.')[^1] != basis.SourceCity && Road(basis.SourceCity, t.Split('.')[^1]) != null)
            .Order(StringComparer.Ordinal).ToList() ?? [];
        if (targets.Count == 0) return basis with { Origin = JobOffer.Regenerated, Expires = expires };
        var target = targets[rng.Next(targets.Count)];
        var road = Road(basis.SourceCity, target.Split('.')[^1])!.Value;
        return basis with
        {
            TargetCompany = target, DistanceKm = road.Km, FerryMinutes = road.Ferry, FerryPrice = road.FerryPrice,
            Origin = JobOffer.Regenerated, Expires = expires,
        };
    }
}

// The market while the game is closed: an offer disappears when its time runs out or when a driver takes it,
// and the company puts up a new one in that place (cargo_validity_min/max, no_cargo_prob from economy_data).
public sealed class MarketSim
{
    sealed class Slot
    {
        public required string Company;
        public JobOffer? Offer;
        public long Until;
        public int Generation;
        public bool Taken;
    }

    readonly Market _market;
    readonly string _seed;
    readonly int _validMin, _validMax;
    readonly double _noCargo;
    readonly Dictionary<string, List<(int Index, Slot Slot)>> _byCity = [];
    readonly Dictionary<string, List<JobOffer>> _history = [];
    readonly Dictionary<string, (long FreeAt, int Uses)> _historyUse = [];

    public Market Market => _market;

    public MarketSim(Market market, string seed, SkillDefs rules, IEnumerable<JobOffer>? history = null)
    {
        foreach (var h in history ?? [])
        {
            market.Learn(h);
            if (!_history.TryGetValue(h.SourceCity, out var hl)) _history[h.SourceCity] = hl = [];
            hl.Add(h);
        }
        _market = market;
        _seed = seed;
        _validMin = (int)rules.CargoValidityMin;
        _validMax = Math.Max(_validMin + 1, (int)rules.CargoValidityMax);
        _noCargo = rules.NoCargoProb;
        int i = 0;
        foreach (var o in market.All)
        {
            if (!_byCity.TryGetValue(o.SourceCity, out var l)) _byCity[o.SourceCity] = l = [];
            l.Add((i++, new Slot { Company = o.SourceCompany, Offer = o, Until = o.Expires }));
        }
    }

    void Advance(int index, Slot s, long t)
    {
        while (t >= s.Until)
        {
            long from = s.Until;
            s.Generation++;
            var rng = new Random(OfflineSim.Seed(_seed + "|market", index.ToString(CultureInfo.InvariantCulture), s.Generation));
            long until = from + rng.Next(_validMin, _validMax + 1);
            s.Offer = rng.NextDouble() < _noCargo ? null : _market.Generate(s.Company, rng, until);
            s.Until = until;
            s.Taken = false;
        }
    }

    public IReadOnlyList<JobOffer> Available(string city, long t)
    {
        if (!_byCity.TryGetValue(city, out var slots)) return [];
        var list = new List<JobOffer>();
        foreach (var (i, s) in slots)
        {
            Advance(i, s, t);
            if (!s.Taken && s.Offer != null) list.Add(s.Offer);
        }
        return list;
    }

    // jobs like the ones the game gave the drivers before; once taken, such a job comes back after a validity period
    public IEnumerable<JobOffer> HistoryAvailable(string city, long t) =>
        _history.TryGetValue(city, out var l) ? l.Where(o => !_historyUse.TryGetValue(OfflineSim.Key(o), out var u) || u.FreeAt <= t) : [];

    public void Take(JobOffer o, long t)
    {
        if (o.Origin == "history")
        {
            var key = OfflineSim.Key(o);
            int uses = _historyUse.TryGetValue(key, out var u) ? u.Uses + 1 : 1;
            var rng = new Random(OfflineSim.Seed(_seed + "|history", key, uses));
            _historyUse[key] = (t + rng.Next(_validMin, _validMax + 1), uses);
            return;
        }
        if (!_byCity.TryGetValue(o.SourceCity, out var slots)) return;
        foreach (var (i, s) in slots)
        {
            Advance(i, s, t);
            if (s.Taken || s.Offer is not { } so || so with { Origin = o.Origin } != o) continue;
            s.Taken = true;
            // an offer that never expires gets replaced after the longest validity
            if (s.Until == long.MaxValue) s.Until = t + _validMax;
            return;
        }
    }

    // when the next offer in the city changes (for a driver who is waiting for work)
    public long NextChange(string city, long t)
    {
        var slots = _byCity.GetValueOrDefault(city) ?? [];
        long next = long.MaxValue;
        foreach (var (i, s) in slots)
        {
            Advance(i, s, t);
            if (s.Until > t && s.Until < next) next = s.Until;
        }
        foreach (var o in _history.GetValueOrDefault(city) ?? [])
            if (_historyUse.TryGetValue(OfflineSim.Key(o), out var u) && u.FreeAt > t && u.FreeAt < next) next = u.FreeAt;
        return next;
    }
}
