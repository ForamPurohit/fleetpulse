using System.Net;
using FleetPulse.Api.Domain;
using FleetPulse.IntegrationTests.Infrastructure;
using NetTopologySuite.Geometries;
using static FleetPulse.IntegrationTests.Infrastructure.TestApi;

namespace FleetPulse.IntegrationTests.Api;

[Collection(FleetCollection.Name)]
public class PublicTrackingTests(FleetFixture fx)
{
    private sealed record Location(double Lat, double Lng);
    private sealed record Tracking(string TrackingCode, string Status, string DestinationName, DateTimeOffset PromisedBy,
        DateTimeOffset? EstimatedArrival, Location? ApproximateLocation);

    [Fact]
    public async Task Unknown_code_returns_a_helpful_404_without_login()
    {
        var response = await fx.Api.Anonymous().GetAsync("/api/track/NOPE1234");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await response.Content.ReadAsStringAsync()).Should().Contain("No shipment found");
    }

    [Fact]
    public async Task In_transit_delivery_shows_only_an_approximate_location()
    {
        var when = DateTimeOffset.UtcNow;
        await fx.Api.Device().SendAsync(Ping("TRK-101", (43.64321, -79.38765), when: when));
        await fx.Api.Dispatcher().WaitForLiveAsync("TRK-101", when);

        var tracking = await fx.Api.Anonymous().GetAsync<Tracking>("/api/track/fp7k2m9q");   // codes are case-insensitive

        tracking.TrackingCode.Should().Be("FP7K2M9Q");
        tracking.Status.Should().BeOneOf("InTransit", "Delayed");
        tracking.ApproximateLocation.Should().Be(new Location(43.64, -79.39), "position is rounded to about 1 km");
        tracking.DestinationName.Should().Be("Union Station, Toronto");
    }

    [Fact]
    public async Task Scheduled_delivery_shows_no_location()
    {
        await fx.WithDbAsync(async db =>
        {
            db.Shipments.Add(new Shipment
            {
                Id = Guid.NewGuid(), TrackingCode = "FPTEST01", CustomerName = "Test", DestinationName = "Somewhere",
                Destination = new Point(-79.4, 43.7) { SRID = 4326 }, PromisedBy = DateTimeOffset.UtcNow.AddHours(4),
            });
            return await db.SaveChangesAsync();
        });

        var tracking = await fx.Api.Anonymous().GetAsync<Tracking>("/api/track/FPTEST01");

        tracking.Status.Should().Be("Scheduled");
        tracking.ApproximateLocation.Should().BeNull();
    }

    [Fact]
    public async Task Public_lookups_are_rate_limited_per_client()
    {
        // A separate host instance gets fresh rate-limiter state, so other tests are unaffected.
        await using var isolated = fx.Api.WithWebHostBuilder(_ => { });
        var client = isolated.CreateClient();

        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < 31; i++) statuses.Add((await client.GetAsync("/api/track/NOPE1234")).StatusCode);

        statuses.Take(30).Should().AllBeEquivalentTo(HttpStatusCode.NotFound);
        statuses.Last().Should().Be(HttpStatusCode.TooManyRequests);
    }
}
