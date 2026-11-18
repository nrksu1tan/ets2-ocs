using Ocs.Core;
using Ocs.Sii;

namespace Ocs.Tests;

public class AdvisorStatsTests
{
    [SamplesFact]
    public void Daily_loan_payment_matches_what_the_game_took_in_E6()
    {
        var snap = SaveSnapshot.Load(Samples.Game("autosave"));
        Assert.InRange(Advisor.DailyLoanPayment(snap.Doc, snap.GameTime), 13304 - 20, 13304 + 20);
    }

    [SamplesFact]
    public void Warns_about_idle_drivers_and_low_balance()
    {
        var snap = SaveSnapshot.Load(Samples.Game("autosave"));
        var advice = Advisor.For(snap, null, balanceAfter: 1000, Currency.Euro, t => t);
        Assert.Contains(advice, a => a.Kind == AdviceKind.TruckBroken && a.DriverId == "driver.279");
        Assert.Contains(advice, a => a.Kind == AdviceKind.NoTruck && a.DriverId == "driver.179");
        Assert.Contains(advice, a => a.Kind == AdviceKind.Loans);
        Assert.DoesNotContain(Advisor.For(snap, null, balanceAfter: 10_000_000, Currency.Euro, t => t), a => a.Kind == AdviceKind.Loans);
    }

    [Fact]
    public void Store_keeps_deliveries_and_resolves_checks()
    {
        var path = Path.Combine(Path.GetTempPath(), "ocs-stats-" + Guid.NewGuid().ToString("N") + ".db");
        try
        {
            using (var s = new Store(path))
            {
                s.AddDeliveries("P", 1, [new Store.Delivery("driver.1", "bern", "koln", "apples", 700, 1000, 700, 50, 40, 210, 900, DateTime.UtcNow)]);
                s.AddCheck("P", 1, "driver.1", "apples", "company.volatile.x.koln", 210, 3);
                var c = Assert.Single(s.Checks("P", pendingOnly: true));
                s.ResolveCheck(c.Id, 190, DateTime.UtcNow);
                Assert.Empty(s.Checks("P", pendingOnly: true));
                Assert.Equal(190, Assert.Single(s.Checks("P", pendingOnly: false)).Actual);
                Assert.Equal(210, Assert.Single(s.Deliveries("P")).Net);
            }
        }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); File.Delete(path); }
    }
}
