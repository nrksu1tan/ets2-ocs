using System.Globalization;
using Ocs.Sii;

namespace Ocs.Core;

public sealed record LoanPlan(int Payments, long Principal, long Interest, double TimerBefore, double TimerAfter,
    IReadOnlyDictionary<string, long> AmountsAfter)
{
    public long Total => Principal + Interest;
}

// Daily loan payments, as read from the saves:
// bank.payment_timer counts game seconds down to the next payment (60 per game minute);
// each payment takes ceil(original / (weeks × 7)) of every loan at least one game day old, plus interest
// amount × rate / 365 on what is left. The last installment of a loan is left for the game, so the game
// closes the loan itself.
public static class Loans
{
    const double Day = 1440;

    sealed class Loan
    {
        public required string Id;
        public long Amount, Original, Taken;
        public double Rate;
        public int Weeks;
    }

    public static long DailyPrincipal(long original, int weeks) => (long)Math.Ceiling(original / (Math.Max(1, weeks) * 7.0));

    static List<Loan> Read(BsiiDocument doc)
    {
        var inv = CultureInfo.InvariantCulture;
        var bank = doc.ById(doc.OfType("economy").Single().Get("bank"));
        var list = new List<Loan>();
        foreach (var id in bank?.GetArray("loans") ?? [])
        {
            if (doc.ById(id) is not { } l) continue;
            list.Add(new Loan
            {
                Id = id,
                Amount = l.GetLong("amount"),
                Original = l.GetLong("original_amount"),
                Taken = long.TryParse(l.Get("time_stamp"), NumberStyles.Integer, inv, out var ts) ? ts : 0,
                Rate = double.TryParse(l.Get("interest_rate"), NumberStyles.Float, inv, out var r) ? r : 0,
                Weeks = int.TryParse(l.Get("duration"), NumberStyles.Integer, inv, out var w) && w > 0 ? w : 1,
            });
        }
        return list;
    }

    static (long Principal, double Interest) Pay(List<Loan> loans, double at, bool leaveLast)
    {
        long principal = 0;
        double interest = 0;
        foreach (var l in loans)
        {
            if (l.Amount <= 0 || at - l.Taken < Day) continue;
            long part = Math.Min(l.Amount, DailyPrincipal(l.Original, l.Weeks));
            if (leaveLast && part >= l.Amount) continue;
            l.Amount -= part;
            principal += part;
            interest += l.Amount * l.Rate / 365;
        }
        return (principal, interest);
    }

    // what the next daily payment takes (for warnings)
    public static long DailyPayment(BsiiDocument doc, long gameTime)
    {
        var (p, i) = Pay(Read(doc), gameTime, leaveLast: false);
        return p + (long)Math.Round(i);
    }

    // payments that fall into the offline time; null when the save has no payment timer
    public static LoanPlan? Plan(BsiiDocument doc, long gameTime, long elapsedMinutes)
    {
        var inv = CultureInfo.InvariantCulture;
        var economy = doc.OfType("economy").Single();
        var bank = doc.ById(economy.Get("bank"));
        if (bank == null || !double.TryParse(bank.Get("payment_timer"), NumberStyles.Float, inv, out var timer)) return null;
        double secs = double.TryParse(economy.Get("game_time_secs"), NumberStyles.Float, inv, out var s) ? s : 0;
        double now = gameTime + secs / 60, end = now + elapsedMinutes;
        double next = now + Math.Max(0, timer) / 60;

        var loans = Read(doc);
        int payments = 0;
        long principal = 0, interest = 0;
        while (next <= end)
        {
            var (p, i) = Pay(loans, next, leaveLast: true);
            principal += p;
            interest += (long)Math.Round(i);
            payments++;
            next += Day;
        }
        // the payment after the offline time is due (next - end) minutes after the save is loaded
        return new LoanPlan(payments, principal, interest, timer, (next - end) * 60, loans.ToDictionary(l => l.Id, l => l.Amount));
    }
}
