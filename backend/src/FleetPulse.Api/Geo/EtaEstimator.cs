namespace FleetPulse.Api.Geo;

public sealed record EtaResult(DateTimeOffset Eta, double RemainingKm, bool IsLate);

/// <summary>
/// Simple ETA: straight-line distance x road factor, divided by a blended speed.
/// The road factor (1.3) approximates urban detours; swap in a routing API (e.g. OSRM) for production.
/// </summary>
public static class EtaEstimator
{
    public const double RoadFactor = 1.3;
    public const double FallbackSpeedKph = 35;
    public const double MinSpeedKph = 10;

    public static EtaResult Estimate(
        double fromLat, double fromLng, double toLat, double toLng,
        double currentSpeedKph, DateTimeOffset now, DateTimeOffset promisedBy)
    {
        var km = GeoMath.HaversineKm(fromLat, fromLng, toLat, toLng) * RoadFactor;

        // Blend live speed with a typical city speed so a red light doesn't make the ETA jump to hours.
        var speed = Math.Max(MinSpeedKph, currentSpeedKph <= 1 ? FallbackSpeedKph : (currentSpeedKph + FallbackSpeedKph) / 2);
        var eta = now.AddHours(km / speed);
        return new EtaResult(eta, Math.Round(km, 2), eta > promisedBy);
    }
}
