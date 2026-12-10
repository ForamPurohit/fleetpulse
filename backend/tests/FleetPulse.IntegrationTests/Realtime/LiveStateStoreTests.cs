using FleetPulse.Api.Telemetry;
using FleetPulse.IntegrationTests.Infrastructure;
using StackExchange.Redis;

namespace FleetPulse.IntegrationTests.Realtime;

[Collection(FleetCollection.Name)]
public class LiveStateStoreTests(FleetFixture fx) : IAsyncLifetime
{
    private ConnectionMultiplexer _redis = null!;
    private readonly List<Guid> _created = [];

    public async Task InitializeAsync() => _redis = await ConnectionMultiplexer.ConnectAsync(fx.RedisConnection);

    public async Task DisposeAsync()
    {
        // Remove test vehicles so they don't show up in other tests' live views.
        await _redis.GetDatabase().HashDeleteAsync("fleet:live", _created.Select(id => (RedisValue)id.ToString()).ToArray());
        await _redis.DisposeAsync();
    }

    private VehicleLive V(Guid id, string code, double lat) =>
        new(Track(id), code, "Van", "Test", lat, -79.1, 10, 90, DateTimeOffset.UtcNow);

    private Guid Track(Guid id) { _created.Add(id); return id; }

    [Fact]
    public async Task Saves_and_reads_vehicle_state_sorted_by_code()
    {
        var store = new LiveStateStore(_redis);
        var b = V(Guid.NewGuid(), "ZZZ-2", 43.1);
        var a = V(Guid.NewGuid(), "ZZZ-1", 43.2);

        await store.SaveAsync([b, a]);
        var all = await store.GetAllAsync();

        var mine = all.Where(v => v.Code.StartsWith("ZZZ-")).ToList();
        mine.Select(v => v.Code).Should().Equal("ZZZ-1", "ZZZ-2");
        mine[0].Should().Be(a);
    }

    [Fact]
    public async Task Saving_again_overwrites_the_previous_position()
    {
        var store = new LiveStateStore(_redis);
        var id = Guid.NewGuid();
        await store.SaveAsync([V(id, "ZZZ-9", 1)]);
        await store.SaveAsync([V(id, "ZZZ-9", 2)]);

        (await store.GetAllAsync()).Single(v => v.Id == id).Lat.Should().Be(2);
    }

    [Fact]
    public async Task Tracks_and_clears_which_zones_a_vehicle_is_inside()
    {
        var store = new LiveStateStore(_redis);
        var vehicle = Guid.NewGuid();
        var zones = new HashSet<Guid> { Guid.NewGuid(), Guid.NewGuid() };

        (await store.GetInsideAsync(vehicle)).Should().BeEmpty();

        await store.SetInsideAsync(vehicle, zones);
        (await store.GetInsideAsync(vehicle)).Should().BeEquivalentTo(zones);

        await store.SetInsideAsync(vehicle, new HashSet<Guid>());
        (await store.GetInsideAsync(vehicle)).Should().BeEmpty();
    }
}
