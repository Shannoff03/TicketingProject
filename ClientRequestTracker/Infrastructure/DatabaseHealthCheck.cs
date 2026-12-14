using ClientRequestTracker.Data;
using Dapper;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace ClientRequestTracker.Infrastructure
{
    /// <summary>
    /// Reports Unhealthy when SQL Server cannot be reached. The exception is logged, never returned,
    /// because /health is anonymous.
    /// </summary>
    public sealed class DatabaseHealthCheck : IHealthCheck
    {
        private readonly IDbConnectionFactory _db;
        private readonly ILogger<DatabaseHealthCheck> _logger;

        public DatabaseHealthCheck(IDbConnectionFactory db, ILogger<DatabaseHealthCheck> logger)
        {
            _db = db;
            _logger = logger;
        }

        public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
        {
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(5));
                await using var con = await _db.OpenAsync(timeout.Token);
                await con.ExecuteScalarAsync<int>(new CommandDefinition("SELECT 1", cancellationToken: timeout.Token));
                return HealthCheckResult.Healthy();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Health check: database unreachable.");
                return HealthCheckResult.Unhealthy();
            }
        }
    }
}
