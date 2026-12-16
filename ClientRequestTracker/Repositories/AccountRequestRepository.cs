using ClientRequestTracker.Data;
using ClientRequestTracker.Models;
using Dapper;

namespace ClientRequestTracker.Repositories
{
    public interface IAccountRequestRepository
    {
        Task<int> CreateAsync(AccountRequest request);
        Task<IReadOnlyList<AccountRequest>> GetAllAsync(string? status = null, bool managerScope = false, int? teamId = null);
        Task<AccountRequest?> GetAsync(int id);
        /// <summary>Returns false when someone else processed the request first.</summary>
        Task<bool> SetStatusAsync(int id, string status, int processedByUserId, string? notes = null);
        Task<int> GetPendingCountAsync(bool managerScope = false, int? teamId = null);
    }

    public sealed class AccountRequestRepository : IAccountRequestRepository
    {
        private readonly IDbConnectionFactory _db;

        public AccountRequestRepository(IDbConnectionFactory db)
        {
            _db = db;
        }

        public async Task<int> CreateAsync(AccountRequest r)
        {
            const string sql = @"
                INSERT INTO dbo.AccountRequests (
                    FullName, Email, DesiredUsername, RequestedRole, TeamId, JobTitle, PhoneNumber, Justification, Status
                ) VALUES (
                    @FullName, @Email, @DesiredUsername, @RequestedRole, @TeamId, @JobTitle, @PhoneNumber, @Justification, 'Pending'
                );
                SELECT CAST(SCOPE_IDENTITY() AS INT);";

            await using var con = await _db.OpenAsync();
            return await con.ExecuteScalarAsync<int>(sql, r);
        }

        public async Task<IReadOnlyList<AccountRequest>> GetAllAsync(string? status = null, bool managerScope = false, int? teamId = null)
        {
            var sql = @"
                SELECT r.Id, r.FullName, r.Email, r.DesiredUsername, r.RequestedRole, r.TeamId, t.Name AS TeamName,
                       r.JobTitle, r.PhoneNumber, r.Justification, r.Status, r.AdminNotes,
                       r.ProcessedByUserId, u.FullName AS ProcessedByUserName, r.ProcessedDate, r.CreatedDate
                FROM dbo.AccountRequests r
                LEFT JOIN dbo.Teams t ON t.Id = r.TeamId
                LEFT JOIN dbo.Users u ON u.Id = r.ProcessedByUserId
                WHERE 1 = 1";

            if (!string.IsNullOrWhiteSpace(status))
            {
                sql += " AND r.Status = @Status";
            }
            if (managerScope)
            {
                // A manager sees their own team's requests plus Agent/Viewer requests with no team.
                // A manager without a team (@TeamId NULL) matches only the no-team requests; it must never mean "all".
                sql += " AND (r.TeamId = @TeamId OR (r.TeamId IS NULL AND r.RequestedRole IN ('Agent', 'Viewer')))";
            }
            sql += " ORDER BY CASE WHEN r.Status = 'Pending' THEN 0 ELSE 1 END, r.CreatedDate DESC;";

            await using var con = await _db.OpenAsync();
            return (await con.QueryAsync<AccountRequest>(sql, new { Status = status, TeamId = teamId })).AsList();
        }

        public async Task<AccountRequest?> GetAsync(int id)
        {
            const string sql = @"
                SELECT r.Id, r.FullName, r.Email, r.DesiredUsername, r.RequestedRole, r.TeamId, t.Name AS TeamName,
                       r.JobTitle, r.PhoneNumber, r.Justification, r.Status, r.AdminNotes,
                       r.ProcessedByUserId, u.FullName AS ProcessedByUserName, r.ProcessedDate, r.CreatedDate
                FROM dbo.AccountRequests r
                LEFT JOIN dbo.Teams t ON t.Id = r.TeamId
                LEFT JOIN dbo.Users u ON u.Id = r.ProcessedByUserId
                WHERE r.Id = @Id;";

            await using var con = await _db.OpenAsync();
            return await con.QuerySingleOrDefaultAsync<AccountRequest>(sql, new { Id = id });
        }

        public async Task<bool> SetStatusAsync(int id, string status, int processedByUserId, string? notes = null)
        {
            const string sql = @"
                UPDATE dbo.AccountRequests
                SET Status = @Status,
                    ProcessedByUserId = @ProcessedByUserId,
                    ProcessedDate = SYSDATETIME(),
                    AdminNotes = @Notes
                WHERE Id = @Id AND Status = 'Pending';"; // a processed request is never rewritten

            await using var con = await _db.OpenAsync();
            return await con.ExecuteAsync(sql, new { Id = id, Status = status, ProcessedByUserId = processedByUserId, Notes = notes }) == 1;
        }

        public async Task<int> GetPendingCountAsync(bool managerScope = false, int? teamId = null)
        {
            var sql = "SELECT COUNT(*) FROM dbo.AccountRequests WHERE Status = 'Pending'";
            if (managerScope)
            {
                sql += " AND (TeamId = @TeamId OR (TeamId IS NULL AND RequestedRole IN ('Agent', 'Viewer')))";
            }
            await using var con = await _db.OpenAsync();
            return await con.ExecuteScalarAsync<int>(sql, new { TeamId = teamId });
        }
    }
}
