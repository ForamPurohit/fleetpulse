using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using FleetPulse.Api.Telemetry;

namespace FleetPulse.IntegrationTests.Infrastructure;

/// <summary>Known places inside and outside the seeded geofences.</summary>
public static class Places
{
    public static readonly (double Lat, double Lng) Depot = (43.6430, -79.6990);
    public static readonly (double Lat, double Lng) Downtown = (43.6480, -79.3850);
    public static readonly (double Lat, double Lng) PearsonAirside = (43.6820, -79.6200);
    public static readonly (double Lat, double Lng) Open = (43.7500, -79.4500);   // in no zone
}

public static class TestApi
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    public static object Ping(string code, (double Lat, double Lng) at, double speed = 40, double heading = 90, DateTimeOffset? when = null) =>
        new { vehicleCode = code, lat = at.Lat, lng = at.Lng, speedKph = speed, heading, recordedAt = when ?? DateTimeOffset.UtcNow };

    public static Task<HttpResponseMessage> SendAsync(this HttpClient device, params object[] pings) =>
        device.PostAsJsonAsync("/api/telemetry", pings, Json);

    public static async Task<T> ReadAsync<T>(this HttpResponseMessage r) => (await r.Content.ReadFromJsonAsync<T>(Json))!;

    public static async Task<T> GetAsync<T>(this HttpClient client, string url)
    {
        var response = await client.GetAsync(url);
        response.EnsureSuccessStatusCode();
        return await response.ReadAsync<T>();
    }

    /// <summary>
    /// Waits until the processor has applied the ping with exactly this timestamp. An "at least" check is not
    /// enough: the six seeded trucks are shared by all tests, so an earlier test may already have left a truck
    /// with a newer timestamp, and the wait would return before this test's pings were processed.
    /// </summary>
    public static Task WaitForLiveAsync(this HttpClient dispatcher, string code, DateTimeOffset at) =>
        EventuallyAsync(async () =>
        {
            var live = await dispatcher.GetAsync<List<VehicleLive>>("/api/vehicles/live");
            return live.Any(v => v.Code == code && Math.Abs((v.At - at).TotalMilliseconds) < 1);
        }, because: $"{code}'s ping at {at:O} should be applied to live state");

    public static async Task<List<AlertDto>> AlertsAsync(this HttpClient dispatcher, string code) =>
        (await dispatcher.GetAsync<List<AlertDto>>("/api/alerts?take=200")).Where(a => a.VehicleCode == code).ToList();

    public static async Task EventuallyAsync(Func<Task<bool>> condition, int timeoutSeconds = 20, string because = "")
    {
        var deadline = DateTime.UtcNow.AddSeconds(timeoutSeconds);
        while (DateTime.UtcNow < deadline)
        {
            if (await condition()) return;
            await Task.Delay(200);
        }
        throw new TimeoutException($"Condition not met within {timeoutSeconds}s. {because}");
    }
}
