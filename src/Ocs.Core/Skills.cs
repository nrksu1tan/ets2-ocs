using System.Globalization;
using System.Numerics;

namespace Ocs.Core;

public enum Skill { Adr, LongDist, Valuable, Urgent, Fragile, Eco }

public sealed record SkillGain(int JobSeq, Skill Skill, int NewRank);

public sealed record DriverSkills(int Adr, int LongDist, int Valuable, int Urgent, int Fragile, int Eco, long Xp, int Policy)
{
    public static readonly Skill[] All = [Skill.Adr, Skill.LongDist, Skill.Valuable, Skill.Urgent, Skill.Fragile, Skill.Eco];

    public static string Field(Skill s) => s switch
    {
        Skill.Adr => "adr", Skill.LongDist => "long_dist", Skill.Valuable => "heavy",
        Skill.Urgent => "urgent", Skill.Fragile => "fragile", Skill.Eco => "mechanical", _ => throw new ArgumentOutOfRangeException(nameof(s)),
    };

    public static string Name(Skill s) => s switch
    {
        Skill.Adr => Loc.T("Опасные грузы", "ADR"), Skill.LongDist => Loc.T("Дальние дистанции", "Long distance"),
        Skill.Valuable => Loc.T("Дорогостоящий груз", "High value cargo"), Skill.Urgent => Loc.T("Срочные заказы", "Just-in-time delivery"),
        Skill.Fragile => Loc.T("Хрупкий груз", "Fragile cargo"), Skill.Eco => Loc.T("Эко-вождение", "Eco driving"), _ => "?",
    };

    // 3..8 follow the skill order of the game locale; 4 and 6 are confirmed by real drivers, the rest is a guess
    public static Skill? PolicySkill(int policy) => policy is >= 3 and <= 8 ? All[policy - 3] : null;

    public static string PolicyName(int policy) => PolicySkill(policy) is { } s ? Name(s) : Loc.T("разностороннее/случайно", "balanced/random");

    public static string ShortName(Skill s) => s switch
    {
        Skill.Adr => "ADR", Skill.LongDist => Loc.T("Дальние", "Long dist."), Skill.Valuable => Loc.T("Дорогие грузы", "High value"),
        Skill.Urgent => Loc.T("Срочные", "JIT"), Skill.Fragile => Loc.T("Хрупкие", "Fragile"), Skill.Eco => Loc.T("Эко", "Eco"), _ => "?",
    };

    public static string PolicyShort(int policy) => PolicySkill(policy) is { } s ? ShortName(s) : Loc.T("Разностор.", "Balanced");

    public static DriverSkills From(IReadOnlyDictionary<string, string> f, SkillDefs rules)
    {
        int I(string k) => int.TryParse(f.GetValueOrDefault(k), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : 0;
        long xp = long.TryParse(f.GetValueOrDefault("experience_points"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var x) ? x : 0;
        int ld = I("long_dist"), val = I("heavy"), urg = I("urgent"), frg = I("fragile"), eco = I("mechanical");
        return new DriverSkills(AdrRank(I("adr"), ld + val + urg + frg + eco, rules.Level(xp)), ld, val, urg, frg, eco, xp, I("training_policy"));
    }

    // driver_ai.adr is not a rank like the other skills but a bit mask of the unlocked ADR classes
    // (bit i = the i-th of rank_classes): rank 3 is 7. In the game every level is one skill point, so a driver's
    // level equals the other skills plus the number of bits. OCS up to 0.3.0 wrote the rank itself (rank 4 as 4);
    // such a value is recognised because the level only adds up when it is read as a rank.
    public static int AdrRank(int adr, int otherPoints, int level)
    {
        int bits = BitOperations.PopCount((uint)adr);
        return otherPoints + bits != level && adr is > 1 and <= 6 && otherPoints + adr == level ? adr : bits;
    }

    // the adr value for a rank: keeps the classes already unlocked and adds the lowest ones still missing
    public static int AdrMask(int adr, int rank)
    {
        int mask = Math.Max(adr, 0);
        while (BitOperations.PopCount((uint)mask) < rank) mask |= mask + 1;
        return mask;
    }

    public int this[Skill s] => s switch
    {
        Skill.Adr => Adr, Skill.LongDist => LongDist, Skill.Valuable => Valuable,
        Skill.Urgent => Urgent, Skill.Fragile => Fragile, Skill.Eco => Eco, _ => 0,
    };

    public DriverSkills With(Skill s, int v) => s switch
    {
        Skill.Adr => this with { Adr = v }, Skill.LongDist => this with { LongDist = v }, Skill.Valuable => this with { Valuable = v },
        Skill.Urgent => this with { Urgent = v }, Skill.Fragile => this with { Fragile = v }, Skill.Eco => this with { Eco = v }, _ => this,
    };

    public int Level(SkillDefs d) => d.Level(Xp);

    public (DriverSkills After, List<SkillGain> Gains) AddXp(long xp, SkillDefs d, int jobSeq)
    {
        var s = this with { Xp = Xp + xp };
        int levels = d.Level(s.Xp) - d.Level(Xp);
        var gains = new List<SkillGain>();
        for (int i = 0; i < levels; i++)
        {
            Skill? pick = null;
            if (PolicySkill(Policy) is { } p)
            {
                for (int step = 0; step < All.Length && pick == null; step++)
                {
                    var k = All[((int)p + step) % All.Length];
                    if (s[k] < d.MaxRank) pick = k;
                }
            }
            else pick = All.Where(k => s[k] < d.MaxRank).OrderBy(k => s[k]).Cast<Skill?>().FirstOrDefault();
            if (pick is not { } k2) break;
            s = s.With(k2, s[k2] + 1);
            gains.Add(new SkillGain(jobSeq, k2, s[k2]));
        }
        return (s, gains);
    }
}

public static class SkillRules
{
    public const double FragileThreshold = 0.7;

    public static List<Skill> Used(DriverSkills s, GameDefs defs, string cargo, int km, int urgency)
    {
        var used = new List<Skill>();
        var c = defs.Cargo.GetValueOrDefault(cargo);
        if (s.LongDist > 0 && km > defs.Skills.MaxDistance(0)) used.Add(Skill.LongDist);
        if (s.Urgent > 0 && urgency > 0) used.Add(Skill.Urgent);
        if (s.Fragile > 0 && c is { Fragility: >= FragileThreshold }) used.Add(Skill.Fragile);
        if (s.Adr > 0 && c is { AdrClass: > 0 }) used.Add(Skill.Adr);
        return used;
    }

    public static double RevenueBonus(DriverSkills s, SkillDefs d, IEnumerable<Skill> used) => used.Sum(k =>
    {
        double[]? table = k switch
        {
            Skill.LongDist => d.LongDistRevenue, Skill.Urgent => d.UrgentRevenue,
            Skill.Fragile => d.FragileRevenue, Skill.Valuable => d.ValuableRevenue, _ => null,
        };
        return table == null || s[k] <= 0 ? 0 : table[Math.Min(s[k], table.Length) - 1];
    });

    public static long Xp(SkillDefs d, int km, IEnumerable<Skill> used) =>
        (long)Math.Round(km * d.ExpPerKm * (1 + used.Sum(k => k switch
        {
            Skill.LongDist => d.LongDistXp, Skill.Urgent => d.UrgentXp, Skill.Fragile => d.FragileXp,
            Skill.Adr => d.AdrXp, Skill.Valuable => d.ValuableXp, _ => 0,
        })));
}
