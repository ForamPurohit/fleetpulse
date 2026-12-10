using FleetPulse.Api.Data;
using FleetPulse.Api.Geo;
using Microsoft.EntityFrameworkCore;

namespace FleetPulse.Api.Telemetry;

/// <summary>Geofences change rarely and are checked on every ping, so they live in memory.</summary>
public sealed class GeofenceCache(IServiceScopeFactory scopes)
{
    private IReadOnlyList<GeofenceShape>? _fences;
    private readonly SemaphoreSlim _lock = new(1, 1);

    public async Task<IReadOnlyList<GeofenceShape>> GetAsync(CancellationToken ct)
    {
        if (_fences is not null) return _fences;
        await _lock.WaitAsync(ct);
        try
        {
            if (_fences is null)
            {
                using var scope = scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<FleetDbContext>();
                _fences = await db.Geofences.AsNoTracking()
                    .Select(g => new GeofenceShape(g.Id, g.Name, g.Kind.ToString(), g.Area))
                    .ToListAsync(ct);
            }
            return _fences;
        }
        finally { _lock.Release(); }
    }

    public void Invalidate() => _fences = null;
}
