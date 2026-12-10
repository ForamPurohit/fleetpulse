using FleetPulse.Api.Domain;
using FleetPulse.Api.Security;
using FleetPulse.Api.Telemetry;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Configuration;
using NetTopologySuite.Geometries;
using Xunit;

namespace FleetPulse.Tests;

public class TelemetryPointTests
{
    private static TelemetryPoint P(string code = "TRK-1", double lat = 43.7, double lng = -79.4, double speed = 50, DateTimeOffset? at = null) =>
        new(code, lat, lng, speed, 90, at ?? DateTimeOffset.UtcNow);

    [Fact]
    public void Valid_point_passes() => P().IsValid(out var e).Should().BeTrue(e);

    [Theory]
    [InlineData("", 43.7, -79.4, 50, "vehicleCode")]
    [InlineData("TRK-1", -91, -79.4, 50, "lat")]
    [InlineData("TRK-1", 91, -79.4, 50, "lat")]
    [InlineData("TRK-1", 43.7, -181, 50, "lng")]
    [InlineData("TRK-1", 43.7, 181, 50, "lng")]
    [InlineData("TRK-1", 43.7, -79.4, -1, "speedKph")]
    [InlineData("TRK-1", 43.7, -79.4, 251, "speedKph")]
    public void Invalid_fields_are_named_in_the_error(string code, double lat, double lng, double speed, string field)
    {
        P(code, lat, lng, speed).IsValid(out var error).Should().BeFalse();
        error.Should().StartWith(field);
    }

    [Fact]
    public void Small_clock_skew_is_tolerated_but_far_future_is_not()
    {
        P(at: DateTimeOffset.UtcNow.AddMinutes(2)).IsValid(out _).Should().BeTrue();
        P(at: DateTimeOffset.UtcNow.AddMinutes(10)).IsValid(out var error).Should().BeFalse();
        error.Should().Contain("future");
    }

    [Fact]
    public void Boundary_values_are_valid()
    {
        P(lat: 90, lng: 180, speed: 0).IsValid(out _).Should().BeTrue();
        P(lat: -90, lng: -180, speed: 250).IsValid(out _).Should().BeTrue();
    }
}

public class TelemetryQueueTests
{
    [Fact]
    public void Accepts_until_full_then_applies_backpressure()
    {
        var queue = new TelemetryQueue();
        var point = new TelemetryPoint("TRK-1", 43.7, -79.4, 10, 0, DateTimeOffset.UtcNow);

        for (var i = 0; i < 10_000; i++) queue.TryEnqueue(point).Should().BeTrue();

        queue.TryEnqueue(point).Should().BeFalse();
    }

    [Fact]
    public void Items_come_out_in_order()
    {
        var queue = new TelemetryQueue();
        queue.TryEnqueue(new TelemetryPoint("A", 0, 0, 0, 0, DateTimeOffset.UtcNow));
        queue.TryEnqueue(new TelemetryPoint("B", 0, 0, 0, 0, DateTimeOffset.UtcNow));

        queue.Reader.TryRead(out var first).Should().BeTrue();
        queue.Reader.TryRead(out var second).Should().BeTrue();
        (first!.VehicleCode, second!.VehicleCode).Should().Be(("A", "B"));
    }
}

public class DeviceKeyFilterTests
{
    private static readonly object Passed = new();

    private static async Task<object?> Run(string? configuredKey, string? headerKey)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Telemetry:DeviceKey"] = configuredKey })
            .Build();
        var http = new DefaultHttpContext();
        if (headerKey is not null) http.Request.Headers["X-Device-Key"] = headerKey;

        return await new DeviceKeyFilter(config).InvokeAsync(
            new DefaultEndpointFilterInvocationContext(http), _ => ValueTask.FromResult<object?>(Passed));
    }

    [Fact]
    public async Task Correct_key_passes() => (await Run("secret", "secret")).Should().BeSameAs(Passed);

    [Theory]
    [InlineData("secret", null)]
    [InlineData("secret", "")]
    [InlineData("secret", "Secret")]
    [InlineData("secret", "secret ")]
    [InlineData(null, "anything")]   // no key configured: fail closed
    [InlineData("", "")]
    public async Task Anything_else_is_401(string? configured, string? header)
    {
        (await Run(configured, header)).Should().BeOfType<ProblemHttpResult>().Which.StatusCode.Should().Be(401);
    }
}

public class ShipmentMappingTests
{
    [Fact]
    public void Maps_point_to_lat_lng_and_status_to_text()
    {
        var s = new Shipment
        {
            Id = Guid.NewGuid(), TrackingCode = "FP1", CustomerName = "C", DestinationName = "D",
            Destination = new Point(-79.38, 43.64) { SRID = 4326 }, Status = ShipmentStatus.Delayed,
        };

        var dto = ShipmentMapping.ToDto(s);

        (dto.DestLat, dto.DestLng).Should().Be((43.64, -79.38));
        dto.Status.Should().Be("Delayed");
    }
}
