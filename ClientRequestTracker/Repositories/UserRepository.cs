using ClientRequestTracker.Data;
using ClientRequestTracker.Models;
using ClientRequestTracker.Services;
using ClientRequestTracker.Models.ViewModels;
using Dapper;
using Microsoft.Extensions.Caching.Memory;

namespace ClientRequestTracker.Repositories
{
    public interface IUserRepository
    {
        Task<IReadOnlyList<AppUser>> GetAllAsync(
            string? search = null,
            string? role = null,
            int? teamId = null,
            int? managerId = null,
            string? status = null,
            string? tickets = null,
            string? activity = null,
            string? sortBy = null,
            int? scopedManagerUserId = null,
            int? scopedTeamId = null);
        Task<IReadOnlyList<AppUser>> GetAssignableAsync();
        Task<IReadOnlyList<AppUser>> GetManagersAsync();
        Task<IReadOnlyList<ManagerOverviewItem>> GetManagersOverviewAsync();
        Task<AppUser?> GetAsync(int id);
        Task<AppUser?> GetByUsernameAsync(string username);
        Task<bool> UsernameExistsAsync(string username, int excludeId = 0);
        /// <summary>
        /// Adds the account and, when it comes from an access request, approves that request in the same transaction.
        /// Returns null, and adds nothing, when the request is no longer pending.
        /// </summary>
        Task<int?> CreateAsync(AppUser user, int? fromRequestId = null);
        Task UpdateAsync(AppUser user);
        Task RemoveFromTeamAsync(int userId);
        Task SetActiveStatusAsync(int userId, bool isActive);
        Task SetPasswordAsync(int userId, string hash, bool mustChange);
        Task RecordLoginAsync(int userId);
        Task<UserSecurityInfo?> GetSecurityInfoAsync(int userId);
        /// <summary>Ends one signed-in session, so a copy of its cookie stops working. Kept in the database, so it survives a restart.</summary>
        Task EndSessionAsync(string sessionId);
        Task<bool> IsSessionEndedAsync(string sessionId);
    }

    public sealed class UserSecurityInfo
    {
        public bool IsActive { get; set; }
        public Guid SecurityStamp { get; set; }
        public string Role { get; set; } = string.Empty;
    }

    public sealed class UserRepository : IUserRepository
    {
        internal const string AssignableCacheKey = "users:assignable";
        private readonly IDbConnectionFactory _db;
        private readonly IMemoryCache _cache;

        public UserRepository(IDbConnectionFactory db, IMemoryCache cache)
        {
            _db = db;
            _cache = cache;
        }

        private const string Select = @"
            SELECT u.Id, u.Username, u.FullName, u.Email, u.PasswordHash, u.Role, u.TeamId, t.Name AS TeamName,
                   u.CreatedByUserId, u.ManagerUserId, m.FullName AS ManagerName,
                   u.CompanyId, co.Name AS CompanyName, CAST(ISNULL(co.IsActive, 0) AS BIT) AS CompanyIsActive,
                   u.IsActive, u.MustChangePassword, u.SecurityStamp, u.LastLoginDate, u.CreatedDate
            FROM dbo.Users u
            LEFT JOIN dbo.Teams t ON t.Id = u.TeamId
            LEFT JOIN dbo.Users m ON m.Id = u.ManagerUserId
            LEFT JOIN dbo.Companies co ON co.Id = u.CompanyId";

        public async Task<IReadOnlyList<AppUser>> GetAllAsync(
            string? search = null,
            string? role = null,
            int? teamId = null,
            int? managerId = null,
            string? status = null,
            string? tickets = null,
            string? activity = null,
            string? sortBy = null,
            int? scopedManagerUserId = null,
            int? scopedTeamId = null)
        {
            var sql = @"
                WITH UserRoster AS (
                    SELECT u.Id, u.Username, u.FullName, u.Email, u.Role, u.TeamId, t.Name AS TeamName,
                           u.CreatedByUserId, u.ManagerUserId, m.FullName AS ManagerName,
                           u.CompanyId, co.Name AS CompanyName, CAST(ISNULL(co.IsActive, 0) AS BIT) AS CompanyIsActive,
                           u.IsActive, u.MustChangePassword, u.LastLoginDate, u.CreatedDate,
                           (SELECT COUNT(*) FROM dbo.ClientRequests r
                            WHERE r.AssignedToUserId = u.Id AND r.IsArchived = 0 AND r.Status NOT IN ('Completed','Rejected')) AS OpenTicketCount
                    FROM dbo.Users u
                    LEFT JOIN dbo.Teams t ON t.Id = u.TeamId
                    LEFT JOIN dbo.Users m ON m.Id = u.ManagerUserId
                    LEFT JOIN dbo.Companies co ON co.Id = u.CompanyId
                    WHERE 1 = 1";

            if (!string.IsNullOrWhiteSpace(search))
            {
                sql += " AND (u.FullName LIKE @Search OR u.Username LIKE @Search OR u.Email LIKE @Search OR co.Name LIKE @Search)";
            }

            if (!string.IsNullOrWhiteSpace(role))
            {
                sql += " AND u.Role = @Role";
            }

            if (teamId.HasValue)
            {
                if (teamId.Value == -1)
                {
                    sql += " AND u.TeamId IS NULL";
                }
                else if (teamId.Value > 0)
                {
                    sql += " AND u.TeamId = @TeamId";
                }
            }

            if (managerId.HasValue)
            {
                if (managerId.Value == -1)
                {
                    sql += " AND u.ManagerUserId IS NULL";
                }
                else if (managerId.Value > 0)
                {
                    sql += " AND u.ManagerUserId = @ManagerId";
                }
            }

            if (!string.IsNullOrWhiteSpace(status))
            {
                if (status.Equals("active", StringComparison.OrdinalIgnoreCase))
                {
                    sql += " AND u.IsActive = 1";
                }
                else if (status.Equals("inactive", StringComparison.OrdinalIgnoreCase) || status.Equals("deactivated", StringComparison.OrdinalIgnoreCase))
                {
                    sql += " AND u.IsActive = 0";
                }
            }

            if (!string.IsNullOrWhiteSpace(tickets))
            {
                if (tickets.Equals("open", StringComparison.OrdinalIgnoreCase) || tickets.Equals("has_open", StringComparison.OrdinalIgnoreCase))
                {
                    sql += @" AND (SELECT COUNT(*) FROM dbo.ClientRequests r
                                   WHERE r.AssignedToUserId = u.Id AND r.IsArchived = 0 AND r.Status NOT IN ('Completed','Rejected')) > 0";
                }
                else if (tickets.Equals("none", StringComparison.OrdinalIgnoreCase) || tickets.Equals("no_open", StringComparison.OrdinalIgnoreCase))
                {
                    sql += @" AND (SELECT COUNT(*) FROM dbo.ClientRequests r
                                   WHERE r.AssignedToUserId = u.Id AND r.IsArchived = 0 AND r.Status NOT IN ('Completed','Rejected')) = 0";
                }
            }

            if (!string.IsNullOrWhiteSpace(activity))
            {
                if (activity.Equals("active_30d", StringComparison.OrdinalIgnoreCase))
                {
                    sql += " AND u.LastLoginDate >= DATEADD(day, -30, SYSDATETIME())";
                }
                else if (activity.Equals("never", StringComparison.OrdinalIgnoreCase))
                {
                    sql += " AND u.LastLoginDate IS NULL";
                }
            }

            if (scopedManagerUserId.HasValue)
            {
                // Manager can only see users assigned to him, created by him, or on his team (excluding Admins, other Managers and client accounts)
                sql += @" AND (
                            u.ManagerUserId = @ScopedManagerUserId 
                            OR u.CreatedByUserId = @ScopedManagerUserId 
                            OR (u.TeamId = @ScopedTeamId AND @ScopedTeamId IS NOT NULL)
                         )
                         AND u.Role NOT IN ('Admin', 'Manager', 'Client')";
            }

            sql += @")
                SELECT * FROM UserRoster";

            var orderBy = (sortBy?.ToLowerInvariant()) switch
            {
                "name_desc" => "FullName DESC",
                "name_asc" => "FullName ASC",
                "username_desc" => "Username DESC",
                "username_asc" => "Username ASC",
                "role" => "Role ASC, FullName ASC",
                "role_desc" => "Role DESC, FullName ASC",
                "team" => "TeamName ASC, FullName ASC",
                "team_desc" => "TeamName DESC, FullName ASC",
                "manager" => "ManagerName ASC, FullName ASC",
                "manager_desc" => "ManagerName DESC, FullName ASC",
                "tickets_desc" => "OpenTicketCount DESC, FullName ASC",
                "tickets_asc" => "OpenTicketCount ASC, FullName ASC",
                "status" => "IsActive DESC, FullName ASC",
                "status_inactive" => "IsActive ASC, FullName ASC",
                "activity_recent" => "LastLoginDate DESC, FullName ASC",
                "activity_old" => "LastLoginDate ASC, FullName ASC",
                "created" => "CreatedDate DESC",
                _ => "IsActive DESC, FullName ASC"
            };

            sql += $" ORDER BY {orderBy};";

            await using var con = await _db.OpenAsync();
            return (await con.QueryAsync<AppUser>(sql, new
            {
                Search = string.IsNullOrWhiteSpace(search) ? null : $"%{EscapeLike(search.Trim())}%",
                Role = role,
                TeamId = teamId,
                ManagerId = managerId,
                ScopedManagerUserId = scopedManagerUserId,
                ScopedTeamId = scopedTeamId
            })).AsList();
        }

        private static string EscapeLike(string s) =>
            s.Replace("[", "[[]").Replace("%", "[%]").Replace("_", "[_]");


        /// <summary>Active users that can own tickets. Cached because it feeds every form and filter.</summary>
        public async Task<IReadOnlyList<AppUser>> GetAssignableAsync()
        {
            var result = await _cache.GetOrCreateAsync(AssignableCacheKey, async entry =>
            {
                entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(5);
                await using var con = await _db.OpenAsync();
                return (IReadOnlyList<AppUser>)(await con.QueryAsync<AppUser>(@"
                    SELECT u.Id, u.FullName, u.Username, u.Role, u.TeamId, t.Name AS TeamName
                    FROM dbo.Users u LEFT JOIN dbo.Teams t ON t.Id = u.TeamId
                    WHERE u.IsActive = 1 AND u.Role IN ('Admin','Manager','Agent')
                    ORDER BY u.FullName;")).AsList();
            });
            return result!;
        }

        public async Task<IReadOnlyList<AppUser>> GetManagersAsync()
        {
            await using var con = await _db.OpenAsync();
            return (await con.QueryAsync<AppUser>(@"
                SELECT u.Id, u.FullName, u.Username, u.Role, u.TeamId, t.Name AS TeamName
                FROM dbo.Users u LEFT JOIN dbo.Teams t ON t.Id = u.TeamId
                WHERE u.IsActive = 1 AND u.Role IN ('Admin','Manager')
                ORDER BY u.FullName;")).AsList();
        }

        public async Task<IReadOnlyList<ManagerOverviewItem>> GetManagersOverviewAsync()
        {
            const string sql = @"
                SELECT u.Id, u.FullName, u.Username, u.Email, u.Role, u.TeamId, t.Name AS TeamName, u.IsActive,
                       (SELECT COUNT(*) FROM dbo.Users sub WHERE sub.ManagerUserId = u.Id AND sub.IsActive = 1) AS DirectReportCount,
                       (SELECT COUNT(*) FROM dbo.ClientRequests r 
                        INNER JOIN dbo.Users sub ON sub.Id = r.AssignedToUserId 
                        WHERE (sub.ManagerUserId = u.Id OR sub.Id = u.Id) AND r.IsArchived = 0 AND r.Status NOT IN ('Completed','Rejected')) AS TeamOpenTicketCount
                FROM dbo.Users u
                LEFT JOIN dbo.Teams t ON t.Id = u.TeamId
                WHERE u.Role IN ('Admin', 'Manager')
                ORDER BY u.IsActive DESC, u.Role ASC, u.FullName ASC;";

            await using var con = await _db.OpenAsync();
            return (await con.QueryAsync<ManagerOverviewItem>(sql)).AsList();
        }

        public async Task<AppUser?> GetAsync(int id)
        {
            await using var con = await _db.OpenAsync();
            return await con.QuerySingleOrDefaultAsync<AppUser>(Select + " WHERE u.Id = @Id;", new { Id = id });
        }

        public async Task<AppUser?> GetByUsernameAsync(string username)
        {
            await using var con = await _db.OpenAsync();
            return await con.QuerySingleOrDefaultAsync<AppUser>(Select + " WHERE u.Username = @Username;", new { Username = username.Trim() });
        }

        public async Task EndSessionAsync(string sessionId)
        {
            await using var con = await _db.OpenAsync();
            // A cookie lives at most 14 days, so older rows are no longer needed.
            await con.ExecuteAsync(@"
                DELETE FROM dbo.EndedSessions WHERE EndedDate < DATEADD(DAY, -15, SYSUTCDATETIME());
                IF NOT EXISTS (SELECT 1 FROM dbo.EndedSessions WHERE SessionId = @sessionId)
                    INSERT INTO dbo.EndedSessions (SessionId) VALUES (@sessionId);", new { sessionId });
            _cache.Set(AppClaims.EndedSessionKey(sessionId), true, TimeSpan.FromMinutes(1));
        }

        public async Task<bool> IsSessionEndedAsync(string sessionId)
        {
            var key = AppClaims.EndedSessionKey(sessionId);
            if (_cache.TryGetValue(key, out bool ended)) return ended;
            await using var con = await _db.OpenAsync();
            ended = await con.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.EndedSessions WHERE SessionId = @sessionId", new { sessionId }) > 0;
            // A sign-out that lands during this read must not be overwritten with "still active".
            return ended || !_cache.TryGetValue(key, out bool now) ? _cache.Set(key, ended, TimeSpan.FromMinutes(1)) : now;
        }

        public async Task<bool> UsernameExistsAsync(string username, int excludeId = 0)
        {
            await using var con = await _db.OpenAsync();
            return await con.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM dbo.Users WHERE Username = @Username AND Id <> @Id;",
                new { Username = username.Trim(), Id = excludeId }) > 0;
        }

        public async Task<int?> CreateAsync(AppUser u, int? fromRequestId = null)
        {
            const string sql = @"
                INSERT INTO dbo.Users (Username, FullName, Email, PasswordHash, Role, TeamId, CompanyId, CreatedByUserId, ManagerUserId, IsActive, MustChangePassword)
                VALUES (@Username, @FullName, @Email, @PasswordHash, @Role, @TeamId, @CompanyId, @CreatedByUserId, @ManagerUserId, @IsActive, @MustChangePassword);
                SELECT CAST(SCOPE_IDENTITY() AS INT);";
            await using var con = await _db.OpenAsync();
            await using var tx = await con.BeginTransactionAsync();
            if (fromRequestId.HasValue && await con.ExecuteAsync(@"
                    UPDATE dbo.AccountRequests
                    SET Status = 'Approved', ProcessedByUserId = @ActorId, ProcessedDate = SYSDATETIME(), AdminNotes = @Notes
                    WHERE Id = @Id AND Status = 'Pending';",
                    new { Id = fromRequestId, ActorId = u.CreatedByUserId, Notes = $"Account '{u.Username}' provisioned." }, tx) == 0)
            {
                return null;
            }
            var id = await con.ExecuteScalarAsync<int>(sql, u, tx);
            await tx.CommitAsync();
            // No legacy name linking here: a new account must not inherit tickets by name.
            _cache.Remove(AssignableCacheKey);
            return id;
        }

        public async Task UpdateAsync(AppUser u)
        {
            // Rotating the security stamp forces existing sessions to re-validate (role / status changes apply immediately).
            const string sql = @"
                UPDATE dbo.Users SET
                    Username = @Username, FullName = @FullName, Email = @Email, Role = @Role,
                    TeamId = @TeamId, CompanyId = @CompanyId, ManagerUserId = @ManagerUserId, IsActive = @IsActive, SecurityStamp = NEWID()
                WHERE Id = @Id;";
            await using var con = await _db.OpenAsync();
            await con.ExecuteAsync(sql, u);
            _cache.Remove(AssignableCacheKey);
            _cache.Remove(SecurityCacheKey(u.Id));
        }

        public async Task SetPasswordAsync(int userId, string hash, bool mustChange)
        {
            await using var con = await _db.OpenAsync();
            await con.ExecuteAsync(
                "UPDATE dbo.Users SET PasswordHash = @Hash, MustChangePassword = @MustChange, SecurityStamp = NEWID() WHERE Id = @Id;",
                new { Id = userId, Hash = hash, MustChange = mustChange });
            _cache.Remove(SecurityCacheKey(userId));
        }

        public async Task RemoveFromTeamAsync(int userId)
        {
            await using var con = await _db.OpenAsync();
            await con.ExecuteAsync("UPDATE dbo.Users SET TeamId = NULL, SecurityStamp = NEWID() WHERE Id = @Id;", new { Id = userId });
            _cache.Remove(SecurityCacheKey(userId));
            _cache.Remove(AssignableCacheKey);
        }

        public async Task SetActiveStatusAsync(int userId, bool isActive)
        {
            await using var con = await _db.OpenAsync();
            await con.ExecuteAsync("UPDATE dbo.Users SET IsActive = @IsActive, SecurityStamp = NEWID() WHERE Id = @Id;", new { Id = userId, IsActive = isActive });
            _cache.Remove(SecurityCacheKey(userId));
            _cache.Remove(AssignableCacheKey);
        }

        public async Task RecordLoginAsync(int userId)
        {
            await using var con = await _db.OpenAsync();
            await con.ExecuteAsync("UPDATE dbo.Users SET LastLoginDate = SYSDATETIME() WHERE Id = @Id;", new { Id = userId });
        }

        public async Task<UserSecurityInfo?> GetSecurityInfoAsync(int userId)
        {
            return await _cache.GetOrCreateAsync(SecurityCacheKey(userId), async entry =>
            {
                entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(2);
                await using var con = await _db.OpenAsync();
                return await con.QuerySingleOrDefaultAsync<UserSecurityInfo>(
                    // A client is active only while their company is.
                    @"SELECT CAST(CASE WHEN u.IsActive = 1 AND (u.Role <> 'Client' OR co.IsActive = 1) THEN 1 ELSE 0 END AS BIT) AS IsActive,
                             u.SecurityStamp, u.Role
                      FROM dbo.Users u LEFT JOIN dbo.Companies co ON co.Id = u.CompanyId
                      WHERE u.Id = @Id;", new { Id = userId });
            });
        }

        internal static string SecurityCacheKey(int id) => $"users:sec:{id}";
    }

    public interface ITeamRepository
    {
        Task<IReadOnlyList<Team>> GetAllAsync(bool activeOnly = false);
        Task<Team?> GetAsync(int id);
        Task<int> CreateAsync(Team team);
        Task UpdateAsync(Team team);
        Task<bool> NameExistsAsync(string name, int excludeId = 0);
    }

    public sealed class TeamRepository : ITeamRepository
    {
        private const string CacheKey = "teams:all";
        private readonly IDbConnectionFactory _db;
        private readonly IMemoryCache _cache;

        public TeamRepository(IDbConnectionFactory db, IMemoryCache cache)
        {
            _db = db;
            _cache = cache;
        }

        public async Task<IReadOnlyList<Team>> GetAllAsync(bool activeOnly = false)
        {
            var all = await _cache.GetOrCreateAsync(CacheKey, async entry =>
            {
                entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(5);
                await using var con = await _db.OpenAsync();
                return (IReadOnlyList<Team>)(await con.QueryAsync<Team>(@"
                    SELECT t.Id, t.Name, t.Description, t.IsActive, t.CreatedDate,
                           (SELECT COUNT(*) FROM dbo.Users u WHERE u.TeamId = t.Id AND u.IsActive = 1) AS MemberCount,
                           (SELECT COUNT(*) FROM dbo.ClientRequests r WHERE r.TeamId = t.Id AND r.IsArchived = 0
                                AND r.Status NOT IN ('Completed','Rejected')) AS OpenTicketCount
                    FROM dbo.Teams t ORDER BY t.Name;")).AsList();
            });
            return activeOnly ? all!.Where(t => t.IsActive).ToList() : all!;
        }

        public async Task<Team?> GetAsync(int id)
        {
            await using var con = await _db.OpenAsync();
            return await con.QuerySingleOrDefaultAsync<Team>("SELECT Id, Name, Description, IsActive, CreatedDate FROM dbo.Teams WHERE Id = @Id;", new { Id = id });
        }

        public async Task<int> CreateAsync(Team t)
        {
            await using var con = await _db.OpenAsync();
            var id = await con.ExecuteScalarAsync<int>(
                "INSERT INTO dbo.Teams (Name, Description, IsActive) VALUES (@Name, @Description, @IsActive); SELECT CAST(SCOPE_IDENTITY() AS INT);", t);
            _cache.Remove(CacheKey);
            return id;
        }

        public async Task UpdateAsync(Team t)
        {
            await using var con = await _db.OpenAsync();
            await con.ExecuteAsync("UPDATE dbo.Teams SET Name = @Name, Description = @Description, IsActive = @IsActive WHERE Id = @Id;", t);
            _cache.Remove(CacheKey);
        }

        public async Task<bool> NameExistsAsync(string name, int excludeId = 0)
        {
            await using var con = await _db.OpenAsync();
            return await con.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.Teams WHERE Name = @Name AND Id <> @Id;",
                new { Name = name.Trim(), Id = excludeId }) > 0;
        }
    }
}
