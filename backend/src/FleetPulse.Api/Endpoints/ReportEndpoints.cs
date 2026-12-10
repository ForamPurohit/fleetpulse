using FleetPulse.Api.Data;
using FleetPulse.Api.Reports;
using FleetPulse.Api.Security;
using Microsoft.EntityFrameworkCore;

namespace FleetPulse.Api.Endpoints;

public static class ReportEndpoints
{
    public static void MapReports(this WebApplication app)
    {
        // Driver scorecards. The heavy lifting is one SQL query: LAG() window functions pair each ping
        // with the previous one per vehicle, ST_Distance on geography sums real distance in metres,
        // and time between pings is bucketed into driving, idling and speeding.
        app.MapGet("/api/reports/drivers", async (FleetDbContext db, TimeProvider clock, int hours = 24) =>
        {
            var since = clock.GetUtcNow().AddHours(-Math.Clamp(hours, 1, 24 * 31));

            var rows = await db.Database.SqlQuery<DriverStatsRow>($"""
                WITH pts AS (
                    SELECT p."VehicleId", p."SpeedKph", p."RecordedAt", p."Location",
                           LAG(p."Location")   OVER w AS prev_loc,
                           LAG(p."RecordedAt") OVER w AS prev_at
                    FROM vehicle_positions p
                    WHERE p."RecordedAt" >= {since}
                    WINDOW w AS (PARTITION BY p."VehicleId" ORDER BY p."RecordedAt")
                ),
                steps AS (
                    -- Gaps over 5 minutes mean the device was off; don't count them as idling or driving.
                    SELECT "VehicleId", "SpeedKph", ST_Distance("Location", prev_loc) AS metres,
                           EXTRACT(EPOCH FROM ("RecordedAt" - prev_at))::double precision / 60 AS minutes
                    FROM pts
                    WHERE prev_at IS NOT NULL AND "RecordedAt" - prev_at < interval '5 minutes'
                ),
                agg AS (
                    SELECT "VehicleId",
                           SUM(metres) / 1000                                    AS distance_km,
                           MAX("SpeedKph")                                       AS max_speed,
                           COALESCE(SUM(minutes) FILTER (WHERE "SpeedKph" >= 3), 0)   AS driving_min,
                           COALESCE(SUM(minutes) FILTER (WHERE "SpeedKph" < 3), 0)    AS idle_min,
                           COALESCE(SUM(minutes) FILTER (WHERE "SpeedKph" > 100), 0)  AS speeding_min
                    FROM steps
                    GROUP BY "VehicleId"
                )
                SELECT v."Id"                                      AS "VehicleId",
                       v."Code"                                    AS "Code",
                       v."DriverName"                              AS "DriverName",
                       COALESCE(a.distance_km, 0)::double precision  AS "DistanceKm",
                       COALESCE(a.max_speed, 0)::double precision    AS "MaxSpeedKph",
                       COALESCE(a.driving_min, 0)::double precision  AS "DrivingMinutes",
                       COALESCE(a.idle_min, 0)::double precision     AS "IdleMinutes",
                       COALESCE(a.speeding_min, 0)::double precision AS "SpeedingMinutes",
                       (SELECT COUNT(*) FROM "Alerts" al
                         WHERE al."VehicleId" = v."Id" AND al."At" >= {since}
                           AND al."Type" IN ('Speeding', 'RestrictedZone'))   AS "SafetyAlerts"
                FROM "Vehicles" v
                LEFT JOIN agg a ON a."VehicleId" = v."Id"
                ORDER BY v."Code"
                """).ToListAsync();

            return Results.Ok(rows.Select(DriverScoring.Score).OrderBy(s => s.Score));
        })
        .RequireAuthorization(Policies.CanView)
        .WithTags("Reports");
    }
}
