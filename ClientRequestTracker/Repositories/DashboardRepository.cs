using ClientRequestTracker.Data;
using ClientRequestTracker.Models;
using ClientRequestTracker.Models.ViewModels;
using ClientRequestTracker.Services;
using Dapper;
using Microsoft.Extensions.Caching.Memory;

namespace ClientRequestTracker.Repositories
{
    public interface IDashboardRepository
    {
        Task<DashboardViewModel> GetAsync(ICurrentUser user, CancellationToken ct = default);
    }

    /// <summary>
    /// Loads every dashboard metric in a single round-trip and caches the result briefly
    /// so many concurrent users opening the dashboard do not hammer the database.
    /// </summary>
    public sealed class DashboardRepository : IDashboardRepository
    {
        private static readonly TimeSpan CacheDuration = TimeSpan.FromSeconds(45);
        private readonly IDbConnectionFactory _db;
        private readonly IMemoryCache _cache;

        public DashboardRepository(IDbConnectionFactory db, IMemoryCache cache)
        {
            _db = db;
            _cache = cache;
        }

        public async Task<DashboardViewModel> GetAsync(ICurrentUser user, CancellationToken ct = default)
        {
            var key = user.SeesAllTickets ? "dash:all" : $"dash:user:{user.Id}";
            var result = await _cache.GetOrCreateAsync(key, entry =>
            {
                entry.AbsoluteExpirationRelativeToNow = CacheDuration;
                return LoadAsync(user, ct);
            });
            return result!;
        }

        private async Task<DashboardViewModel> LoadAsync(ICurrentUser user, CancellationToken ct)
        {
            const string closed = "('Completed','Rejected')";
            var scope = TicketAccess.SqlScope(user);
            var now = DateTime.Now;

            var sql = $@"
                -- 1. KPIs
                SELECT
                    ISNULL(SUM(CASE WHEN r.Status NOT IN {closed} THEN 1 ELSE 0 END),0) AS TotalActive,
                    ISNULL(SUM(CASE WHEN r.Status = 'Open' THEN 1 ELSE 0 END),0) AS [Open],
                    ISNULL(SUM(CASE WHEN r.Status = 'In Progress' THEN 1 ELSE 0 END),0) AS InProgress,
                    ISNULL(SUM(CASE WHEN r.Status = 'Waiting for Client' THEN 1 ELSE 0 END),0) AS Waiting,
                    ISNULL(SUM(CASE WHEN r.Priority = 'Critical' AND r.Status NOT IN {closed} THEN 1 ELSE 0 END),0) AS Critical,
                    ISNULL(SUM(CASE WHEN r.AssignedToUserId IS NULL AND ISNULL(r.AssignedTo,'') = '' AND r.Status NOT IN {closed} THEN 1 ELSE 0 END),0) AS Unassigned,
                    ISNULL(SUM(CASE WHEN r.Status NOT IN {closed} AND r.SlaDueDate < @Now THEN 1 ELSE 0 END),0) AS SlaBreached,
                    ISNULL(SUM(CASE WHEN r.Status NOT IN {closed} AND r.SlaDueDate >= @Now
                              AND DATEDIFF(MINUTE, @Now, r.SlaDueDate) < 0.25 * NULLIF(DATEDIFF(MINUTE, r.RequestDate, r.SlaDueDate),0)
                              THEN 1 ELSE 0 END),0) AS SlaAtRisk,
                    ISNULL(SUM(CASE WHEN r.CompletionDate >= @Since7 THEN 1 ELSE 0 END),0) AS ResolvedLast7Days,
                    ISNULL(SUM(CASE WHEN r.RequestDate >= @Since7 THEN 1 ELSE 0 END),0) AS CreatedLast7Days,
                    AVG(CASE WHEN r.CompletionDate >= @Since30 THEN CAST(DATEDIFF(MINUTE, r.RequestDate, r.CompletionDate) AS FLOAT) / 60.0 END) AS AvgResolutionHours,
                    ISNULL(SUM(CASE WHEN r.CompletionDate >= @Since30 AND r.SlaDueDate IS NOT NULL THEN 1 ELSE 0 END),0) AS ClosedWithSla,
                    ISNULL(SUM(CASE WHEN r.CompletionDate >= @Since30 AND r.CompletionDate <= r.SlaDueDate THEN 1 ELSE 0 END),0) AS MetSla
                FROM dbo.ClientRequests r
                WHERE r.IsArchived = 0{scope};

                -- 2. By status
                SELECT r.Status AS Label, COUNT(*) AS [Count]
                FROM dbo.ClientRequests r WHERE r.IsArchived = 0{scope}
                GROUP BY r.Status;

                -- 3. Active by priority
                SELECT r.Priority AS Label, COUNT(*) AS [Count]
                FROM dbo.ClientRequests r WHERE r.IsArchived = 0 AND r.Status NOT IN {closed}{scope}
                GROUP BY r.Priority;

                -- 4. Active by type
                SELECT r.RequestType AS Label, COUNT(*) AS [Count]
                FROM dbo.ClientRequests r WHERE r.IsArchived = 0 AND r.Status NOT IN {closed}{scope}
                GROUP BY r.RequestType ORDER BY COUNT(*) DESC;

                -- 5. Created per day (30 days)
                SELECT CAST(r.RequestDate AS date) AS Day, COUNT(*) AS [Count]
                FROM dbo.ClientRequests r WHERE r.RequestDate >= @Since30{scope}
                GROUP BY CAST(r.RequestDate AS date);

                -- 6. Resolved per day (30 days)
                SELECT CAST(r.CompletionDate AS date) AS Day, COUNT(*) AS [Count]
                FROM dbo.ClientRequests r WHERE r.CompletionDate >= @Since30{scope}
                GROUP BY CAST(r.CompletionDate AS date);

                -- 7. Urgent tickets (nearest SLA first)
                SELECT TOP (6) r.Id, r.RequestCode, r.Title, COALESCE(co.Name, r.ClientName) AS ClientName, r.Priority, r.Status, r.RequestDate,
                       r.SlaDueDate, r.TargetDate, r.AssignedTo, r.AssignedToUserId, au.FullName AS AssignedToName
                FROM dbo.ClientRequests r
                LEFT JOIN dbo.Users au ON au.Id = r.AssignedToUserId
                LEFT JOIN dbo.Companies co ON co.Id = r.CompanyId
                WHERE r.IsArchived = 0 AND r.Status NOT IN {closed} AND r.SlaDueDate IS NOT NULL{scope}
                ORDER BY r.SlaDueDate ASC;

                -- 8. Recent activity
                SELECT TOP (12) h.Id, h.RequestId, h.UserId, u.FullName AS UserFullName, h.Action, h.FieldName,
                       h.OldValue, h.NewValue, h.CreatedDate, r.RequestCode, r.Title AS RequestTitle
                FROM dbo.RequestHistory h
                JOIN dbo.ClientRequests r ON r.Id = h.RequestId
                LEFT JOIN dbo.Users u ON u.Id = h.UserId
                WHERE 1 = 1{scope}
                ORDER BY h.CreatedDate DESC, h.Id DESC;";

            if (user.SeesAllTickets)
            {
                sql += $@"
                -- 9. Workload per agent
                SELECT TOP (12) u.Id AS UserId, u.FullName AS Name,
                    ISNULL(SUM(CASE WHEN r.Status NOT IN {closed} THEN 1 ELSE 0 END),0) AS OpenCount,
                    ISNULL(SUM(CASE WHEN r.Status = 'In Progress' THEN 1 ELSE 0 END),0) AS InProgressCount,
                    ISNULL(SUM(CASE WHEN r.Status NOT IN {closed} AND r.SlaDueDate < @Now THEN 1 ELSE 0 END),0) AS BreachedCount,
                    ISNULL(SUM(CASE WHEN r.CompletionDate >= @Since30 THEN 1 ELSE 0 END),0) AS ResolvedLast30
                FROM dbo.Users u
                LEFT JOIN dbo.ClientRequests r ON r.AssignedToUserId = u.Id AND r.IsArchived = 0
                WHERE u.IsActive = 1 AND u.Role IN ('Admin','Manager','Agent')
                GROUP BY u.Id, u.FullName
                ORDER BY OpenCount DESC, u.FullName;";
            }

            var param = new { Me = user.Id, MyCompany = user.CompanyId, Now = now, Since7 = now.Date.AddDays(-6), Since30 = now.Date.AddDays(-29) };

            await using var con = await _db.OpenAsync(ct);
            using var m = await con.QueryMultipleAsync(new CommandDefinition(sql, param, commandTimeout: 60, cancellationToken: ct));

            var k = await m.ReadSingleAsync();
            var vm = new DashboardViewModel
            {
                IsScopedToUser = !user.SeesAllTickets,
                TotalActive = (int)k.TotalActive,
                Open = (int)k.Open,
                InProgress = (int)k.InProgress,
                Waiting = (int)k.Waiting,
                Critical = (int)k.Critical,
                Unassigned = (int)k.Unassigned,
                SlaBreached = (int)k.SlaBreached,
                SlaAtRisk = (int)k.SlaAtRisk,
                ResolvedLast7Days = (int)k.ResolvedLast7Days,
                CreatedLast7Days = (int)k.CreatedLast7Days,
                AvgResolutionHours = (double?)k.AvgResolutionHours,
            };
            int closedWithSla = (int)k.ClosedWithSla, metSla = (int)k.MetSla;
            vm.SlaComplianceRate = closedWithSla == 0 ? 100 : Math.Round(metSla * 100.0 / closedWithSla, 1);

            var byStatus = (await m.ReadAsync<LabelCount>()).ToDictionary(x => x.Label, x => x.Count);
            vm.ByStatus = TicketStatus.All.Select(s => new LabelCount { Label = s, Count = byStatus.GetValueOrDefault(s) }).ToList();

            var byPriority = (await m.ReadAsync<LabelCount>()).ToDictionary(x => x.Label, x => x.Count);
            vm.ByPriority = TicketPriority.All.Select(s => new LabelCount { Label = s, Count = byPriority.GetValueOrDefault(s) }).ToList();

            vm.ByType = (await m.ReadAsync<LabelCount>()).AsList();

            var created = (await m.ReadAsync<(DateTime Day, int Count)>()).ToDictionary(x => x.Day.Date, x => x.Count);
            var resolved = (await m.ReadAsync<(DateTime Day, int Count)>()).ToDictionary(x => x.Day.Date, x => x.Count);
            for (var d = param.Since30; d <= now.Date; d = d.AddDays(1))
                vm.Trend.Add(new TrendPoint { Day = d, Created = created.GetValueOrDefault(d), Resolved = resolved.GetValueOrDefault(d) });

            vm.UrgentTickets = (await m.ReadAsync<ClientRequest>()).AsList();
            vm.RecentActivity = (await m.ReadAsync<RequestHistoryEntry>()).AsList();
            if (user.SeesAllTickets)
                vm.Workload = (await m.ReadAsync<WorkloadRow>()).AsList();

            vm.GeneratedAt = now;
            return vm;
        }
    }
}
