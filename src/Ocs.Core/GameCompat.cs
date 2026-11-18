using System.Text;
using System.Text.RegularExpressions;
using Ocs.Sii;

namespace Ocs.Core;

public sealed record CompatReport(string? GameVersion, string? SaveVersion, bool Tested, IReadOnlyList<string> Problems)
{
    public bool Ok => Problems.Count == 0;
}

// After a game update the save layout can change. OCS checks that every field it reads or writes
// is still there with the same type; the written slot itself is read back and compared in SafeIo.
public static class GameCompat
{
    public static readonly string[] TestedGameVersions = ["1.62"];
    public static readonly string[] TestedSaveVersions = ["105"];

    const int U = BsiiType.UInt32, U16 = BsiiType.UInt16, I32 = BsiiType.Int32, I64 = BsiiType.Int64, F = BsiiType.Single;
    const int B = BsiiType.Bool, Tok = BsiiType.Token, Str = BsiiType.Utf8String, ArrU = BsiiType.ArrUInt32;
    static readonly int[] IdT = [BsiiType.Id, BsiiType.IdB, BsiiType.IdC], ArrT = [BsiiType.ArrIdA, BsiiType.ArrIdC, BsiiType.ArrIdE];

    // every field OCS reads or writes, with the type it has in 1.62 saves
    static readonly (string Unit, string Field, int[] Types)[] Required =
    [
        ("economy", "game_time", [U]), ("economy", "game_time_secs", [F]), ("bank", "payment_timer", [F]),
        ("vehicle", "odometer", [U]), ("vehicle", "integrity_odometer", [U]), ("job_offer_data", "expiration_time", [U]),
        ("economy", "bank", IdT), ("economy", "player", IdT), ("economy", "event_queue", IdT),
        ("bank", "money_account", [I64]), ("bank", "loans", ArrT), ("bank", "overdraft", [B]),
        ("bank_loan", "amount", [I64]), ("bank_loan", "original_amount", [I64]), ("bank_loan", "time_stamp", [U]),
        ("bank_loan", "interest_rate", [F]), ("bank_loan", "duration", [U]),
        ("economy_event", "time", [U]), ("economy_event", "unit_link", IdT), ("economy_event", "param", [U]),
        ("driver_ai", "state", [U]), ("driver_ai", "on_duty_timer", [I32]), ("driver_ai", "driver_job", IdT),
        ("driver_ai", "current_city", [Tok]), ("driver_ai", "hometown", [Tok]), ("driver_ai", "assigned_truck", IdT),
        ("driver_ai", "experience_points", [U]), ("driver_ai", "profit_log", IdT), ("driver_ai", "adr", [U]),
        ("driver_ai", "long_dist", [U]), ("driver_ai", "heavy", [U]), ("driver_ai", "fragile", [U]), ("driver_ai", "urgent", [U]),
        ("driver_ai", "mechanical", [U]), ("driver_ai", "training_policy", [U]),
        ("job_info", "cargo", IdT), ("job_info", "source_company", IdT), ("job_info", "target_company", IdT),
        ("job_info", "cargo_model_index", [U]), ("job_info", "is_articulated", [B]), ("job_info", "is_cargo_market_job", [B]),
        ("job_info", "start_time", [U]), ("job_info", "planned_distance_km", [U16]), ("job_info", "ferry_time", [U16]),
        ("job_info", "ferry_price", [U16]), ("job_info", "urgency", [U16]), ("job_info", "units_count", [U]),
        ("profit_log", "stats_data", ArrT),
        ("profit_log_entry", "revenue", [I64]), ("profit_log_entry", "wage", [I64]), ("profit_log_entry", "maintenance", [I64]),
        ("profit_log_entry", "fuel", [I64]), ("profit_log_entry", "distance", [U]), ("profit_log_entry", "distance_on_job", [B]),
        ("profit_log_entry", "cargo_count", [U]), ("profit_log_entry", "cargo", [Tok]), ("profit_log_entry", "source_city", [Tok]),
        ("profit_log_entry", "source_company", [Tok]), ("profit_log_entry", "destination_city", [Tok]),
        ("profit_log_entry", "destination_company", [Tok]), ("profit_log_entry", "timestamp_day", [U]),
        ("garage", "vehicles", ArrT), ("garage", "drivers", ArrT), ("garage", "profit_log", IdT),
        ("player", "trucks", ArrT), ("player", "truck_profit_logs", ArrT), ("player", "drivers", ArrT),
        ("player", "driver_flags", [ArrU]), ("player", "driver_readiness_timer", [ArrU]),
        ("player", "driver_undrivable_truck_timers", [ArrU]),
        ("company", "job_offer", ArrT),
        ("job_offer_data", "target", [Str]), ("job_offer_data", "urgency", [U]), ("job_offer_data", "shortest_distance_km", [U16]),
        ("job_offer_data", "ferry_time", [U16]), ("job_offer_data", "ferry_price", [U16]), ("job_offer_data", "cargo", IdT),
        ("job_offer_data", "units_count", [U]),
    ];

    public static string? GameVersion(string gameDocsDir)
    {
        var log = Path.Combine(gameDocsDir, "game.log.txt");
        if (!File.Exists(log)) return null;
        try
        {
            using var fs = new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var sr = new StreamReader(fs);
            for (int i = 0; i < 400 && sr.ReadLine() is { } line; i++)
            {
                var m = Regex.Match(line, @"Loaded pack set version (\d+\.\d+(\.\d+)*)");
                if (m.Success) return m.Groups[1].Value;
            }
        }
        catch (IOException) { }
        return null;
    }

    public static string? SaveVersion(string infoSii)
    {
        try
        {
            var text = Encoding.UTF8.GetString(ScsCrypto.Unwrap(File.ReadAllBytes(infoSii)));
            var m = Regex.Match(text, @"(?m)^\s*version:\s*(\d+)");
            return m.Success ? m.Groups[1].Value : null;
        }
        catch { return null; }
    }

    public static CompatReport Check(SaveSnapshot snap, string? gameVersion, string? saveVersion)
    {
        var problems = new List<string>();
        var doc = snap.Doc;
        foreach (var (unit, field, types) in Required)
        {
            var u = doc.OfType(unit).FirstOrDefault();
            if (u == null)
            {
                if (unit is "economy" or "bank") problems.Add($"no {unit} unit");
                continue;
            }
            var f = u[field];
            if (f == null) problems.Add($"{unit}.{field} is missing");
            else if (!types.Contains(f.Type)) problems.Add($"{unit}.{field} changed type (0x{f.Type:X2})");
        }
        if (doc.Version != 3) problems.Add($"BSII v{doc.Version}");

        bool tested = gameVersion != null && TestedGameVersions.Any(v => gameVersion == v || gameVersion.StartsWith(v + "."))
                      && saveVersion != null && TestedSaveVersions.Contains(saveVersion);
        return new CompatReport(gameVersion, saveVersion, tested, problems);
    }
}
