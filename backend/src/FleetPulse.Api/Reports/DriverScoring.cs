namespace FleetPulse.Api.Reports;

/// <summary>Raw per-vehicle numbers computed in PostgreSQL. Property names match the SQL column aliases.</summary>
public sealed class DriverStatsRow
{
    public Guid VehicleId { get; set; }
    public string Code { get; set; } = "";
    public string DriverName { get; set; } = "";
    public double DistanceKm { get; set; }
    public double MaxSpeedKph { get; set; }
    public double DrivingMinutes { get; set; }
    public double IdleMinutes { get; set; }
    public double SpeedingMinutes { get; set; }
    public long SafetyAlerts { get; set; }
}

public sealed record DriverScorecard(
    Guid VehicleId, string Code, string DriverName,
    double DistanceKm, double MaxSpeedKph, double DrivingMinutes, double IdleMinutes, double SpeedingMinutes,
    long SafetyAlerts, int Score, string Rating, IReadOnlyList<string> Notes);

/// <summary>
/// Turns raw telemetry statistics into a 0-100 safety and efficiency score with plain-language notes.
/// Pure and deterministic, so the scoring policy is easy to unit test and explain to drivers.
/// </summary>
public static class DriverScoring
{
    public const double IdleAllowanceMinutes = 30;

    public static DriverScorecard Score(DriverStatsRow r)
    {
        var notes = new List<string>();
        double penalty = 0;

        var speeding = Math.Min(40, r.SpeedingMinutes * 2);
        if (speeding > 0) notes.Add($"{r.SpeedingMinutes:0} min above 100 km/h");
        penalty += speeding;

        var alerts = Math.Min(30, r.SafetyAlerts * 5);
        if (alerts > 0) notes.Add(r.SafetyAlerts == 1 ? "1 safety alert" : $"{r.SafetyAlerts} safety alerts");
        penalty += alerts;

        var excessIdle = Math.Max(0, r.IdleMinutes - IdleAllowanceMinutes);
        var idle = Math.Min(20, excessIdle / 6);
        if (idle >= 1) notes.Add($"{r.IdleMinutes:0} min idling");
        penalty += idle;

        var score = (int)Math.Round(Math.Clamp(100 - penalty, 0, 100));
        var rating = score switch { >= 90 => "Excellent", >= 75 => "Good", >= 50 => "Needs coaching", _ => "At risk" };
        if (notes.Count == 0) notes.Add(r.DistanceKm < 0.5 ? "No driving in this period" : "No issues");

        return new DriverScorecard(r.VehicleId, r.Code, r.DriverName,
            Math.Round(r.DistanceKm, 1), Math.Round(r.MaxSpeedKph), Math.Round(r.DrivingMinutes), Math.Round(r.IdleMinutes),
            Math.Round(r.SpeedingMinutes, 1), r.SafetyAlerts, score, rating, notes);
    }
}
