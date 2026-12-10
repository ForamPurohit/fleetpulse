using System.Text.Json;
using StackExchange.Redis;

namespace FleetPulse.Api.Telemetry;

/// <summary>
/// Hot state in Redis: the latest position of every vehicle and which geofences each vehicle is inside.
/// Shared by all API replicas, so a reconnecting dashboard gets a full picture instantly.
/// </summary>
public sealed class LiveStateStore(IConnectionMultiplexer redis)
{
    private const string LiveKey = "fleet:live";
    private static string InsideKey(Guid vehicleId) => $"fleet:inside:{vehicleId}";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private IDatabase Db => redis.GetDatabase();

    public Task SaveAsync(IEnumerable<VehicleLive> vehicles) =>
        Db.HashSetAsync(LiveKey, vehicles
            .Select(v => new HashEntry(v.Id.ToString(), JsonSerializer.Serialize(v, Json)))
            .ToArray());

    public async Task<IReadOnlyList<VehicleLive>> GetAllAsync()
    {
        var entries = await Db.HashGetAllAsync(LiveKey);
        return entries
            .Select(e => JsonSerializer.Deserialize<VehicleLive>(e.Value.ToString(), Json)!)
            .OrderBy(v => v.Code)
            .ToList();
    }

    public async Task<IReadOnlySet<Guid>> GetInsideAsync(Guid vehicleId)
    {
        var members = await Db.SetMembersAsync(InsideKey(vehicleId));
        return members.Select(m => Guid.Parse(m.ToString())).ToHashSet();
    }

    public async Task SetInsideAsync(Guid vehicleId, IReadOnlySet<Guid> fenceIds)
    {
        var tx = Db.CreateTransaction();
        _ = tx.KeyDeleteAsync(InsideKey(vehicleId));
        if (fenceIds.Count > 0)
            _ = tx.SetAddAsync(InsideKey(vehicleId), fenceIds.Select(id => (RedisValue)id.ToString()).ToArray());
        await tx.ExecuteAsync();
    }
}
