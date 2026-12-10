using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

// GPS simulator: drives six vehicles along routes around the GTA and posts pings in batches,
// the same way an in-cab telematics device would. TIME_SCALE speeds up movement for demos.
var apiUrl = Environment.GetEnvironmentVariable("API_URL") ?? "http://localhost:5000";
var deviceKey = Environment.GetEnvironmentVariable("DEVICE_KEY") ?? "dev-device-key";
var timeScale = double.TryParse(Environment.GetEnvironmentVariable("TIME_SCALE"), out var ts) ? ts : 15;
var tick = TimeSpan.FromSeconds(2);

var depot = (Lat: 43.6430, Lng: -79.6990);
var vehicles = new List<SimVehicle>
{
    new("TRK-101", 70, [depot, (43.6330, -79.5500), (43.6400, -79.4500), (43.6453, -79.3806)]),         // Gardiner to Union
    new("TRK-102", 75, [depot, (43.6800, -79.6600), (43.7600, -79.5900), (43.8255, -79.5385)]),         // 410/400 to Vaughan
    new("TRK-103", 60, [depot, (43.6550, -79.5800), (43.7300, -79.4500), (43.7757, -79.2578)]),         // south of Pearson, then 401 east; starts late
    new("TRK-104", 50, [depot, (43.6200, -79.6700), (43.5933, -79.6425)]),                                // short hop to Square One
    new("TRK-105", 110, [depot, (43.6820, -79.6200), (43.7700, -79.4800), (43.8561, -79.3370)]),         // crosses Pearson airside, speeds on 407
    new("TRK-106", 0, [depot]),                                                                             // parked at depot
};

var json = new JsonSerializerOptions(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };
using var http = new HttpClient { BaseAddress = new Uri(apiUrl), Timeout = TimeSpan.FromSeconds(10) };
http.DefaultRequestHeaders.Add("X-Device-Key", deviceKey);

var rng = new Random(42);
Console.WriteLine($"Simulating {vehicles.Count} vehicles against {apiUrl} (time scale x{timeScale})");

while (true)
{
    var now = DateTimeOffset.UtcNow;
    var batch = vehicles.Select(v =>
    {
        v.Advance(tick.TotalHours * timeScale);
        var jitter = v.CruiseKph == 0 ? 0 : rng.NextDouble() * 8 - 4;
        return new
        {
            vehicleCode = v.Code,
            lat = v.Lat,
            lng = v.Lng,
            speedKph = Math.Max(0, v.CurrentKph + jitter),
            heading = v.Heading,
            recordedAt = now,
        };
    }).ToList();

    try
    {
        var res = await http.PostAsJsonAsync("/api/telemetry", batch, json);
        if (!res.IsSuccessStatusCode)
            Console.WriteLine($"{now:T} API returned {(int)res.StatusCode}: {await res.Content.ReadAsStringAsync()}");
    }
    catch (Exception ex)
    {
        Console.WriteLine($"{now:T} API not reachable yet ({ex.Message}); retrying");
    }

    await Task.Delay(tick);
}

/// <summary>Moves along a polyline at cruise speed, then turns around and drives back.</summary>
sealed class SimVehicle(string code, double cruiseKph, (double Lat, double Lng)[] route)
{
    private int _segment;
    private double _progress;     // 0..1 along the current segment
    private (double Lat, double Lng)[] _route = route;

    public string Code { get; } = code;
    public double CruiseKph { get; } = cruiseKph;
    public double Lat { get; private set; } = route[0].Lat;
    public double Lng { get; private set; } = route[0].Lng;
    public double Heading { get; private set; }
    public double CurrentKph { get; private set; }

    public void Advance(double hours)
    {
        if (_route.Length < 2 || CruiseKph <= 0) { CurrentKph = 0; return; }

        CurrentKph = CruiseKph;
        var remainingKm = CruiseKph * hours;
        while (remainingKm > 0)
        {
            var (a, b) = (_route[_segment], _route[_segment + 1]);
            var segKm = Km(a, b);
            var leftOnSeg = segKm * (1 - _progress);
            if (remainingKm < leftOnSeg)
            {
                _progress += remainingKm / segKm;
                remainingKm = 0;
            }
            else
            {
                remainingKm -= leftOnSeg;
                _progress = 0;
                _segment++;
                if (_segment >= _route.Length - 1)
                {
                    // Pause briefly at the end, then head back the other way.
                    _route = Enumerable.Reverse(_route).ToArray();
                    _segment = 0;
                    CurrentKph = 0;
                    break;
                }
            }
        }

        var (p, q) = (_route[_segment], _route[_segment + 1]);
        Lat = p.Lat + (q.Lat - p.Lat) * _progress;
        Lng = p.Lng + (q.Lng - p.Lng) * _progress;
        Heading = Bearing(p, q);
    }

    private static double Km((double Lat, double Lng) a, (double Lat, double Lng) b)
    {
        static double R(double d) => d * Math.PI / 180;
        var h = Math.Pow(Math.Sin(R(b.Lat - a.Lat) / 2), 2) +
                Math.Cos(R(a.Lat)) * Math.Cos(R(b.Lat)) * Math.Pow(Math.Sin(R(b.Lng - a.Lng) / 2), 2);
        return 2 * 6371 * Math.Asin(Math.Sqrt(h));
    }

    private static double Bearing((double Lat, double Lng) a, (double Lat, double Lng) b)
    {
        static double R(double d) => d * Math.PI / 180;
        var y = Math.Sin(R(b.Lng - a.Lng)) * Math.Cos(R(b.Lat));
        var x = Math.Cos(R(a.Lat)) * Math.Sin(R(b.Lat)) - Math.Sin(R(a.Lat)) * Math.Cos(R(b.Lat)) * Math.Cos(R(b.Lng - a.Lng));
        return (Math.Atan2(y, x) * 180 / Math.PI + 360) % 360;
    }
}
