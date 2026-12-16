using ClientRequestTracker.Data;
using ClientRequestTracker.Models;
using Dapper;
using Microsoft.Extensions.Caching.Memory;

namespace ClientRequestTracker.Repositories
{
    public interface ICompanyRepository
    {
        Task<IReadOnlyList<Company>> GetAllAsync();
        Task<Company?> GetAsync(int id);
        Task<bool> NameExistsAsync(string name, int excludeId = 0);
        Task<int> CreateAsync(Company company);
        Task UpdateAsync(Company company);
        Task<IReadOnlyList<UnlinkedClientName>> GetUnlinkedNamesAsync();
        /// <summary>Links every unlinked ticket with this client name to the company. Returns the number of tickets.</summary>
        Task<int> LinkClientNameAsync(string clientName, Company company, int actorId);
        /// <summary>
        /// Moves an existing Agent, Viewer or Client account to the company. A staff account becomes a client and
        /// loses its team, manager, feature permissions and open tickets. Returns the number of tickets unassigned,
        /// or null if the account cannot be moved.
        /// </summary>
        Task<int?> AddExistingUserAsync(int userId, Company company, int actorId);
    }

    public sealed class CompanyRepository : ICompanyRepository
    {
        private readonly IDbConnectionFactory _db;
        private readonly IMemoryCache _cache;

        public CompanyRepository(IDbConnectionFactory db, IMemoryCache cache)
        {
            _db = db;
            _cache = cache;
        }

        public async Task<IReadOnlyList<Company>> GetAllAsync()
        {
            await using var con = await _db.OpenAsync();
            return (await con.QueryAsync<Company>(@"
                SELECT c.Id, c.Name, c.IsActive, c.CreatedDate,
                       (SELECT COUNT(*) FROM dbo.Users u WHERE u.CompanyId = c.Id AND u.IsActive = 1) AS UserCount,
                       (SELECT COUNT(*) FROM dbo.ClientRequests r WHERE r.CompanyId = c.Id) AS TicketCount,
                       (SELECT COUNT(*) FROM dbo.ClientRequests r WHERE r.CompanyId = c.Id AND r.IsArchived = 0
                            AND r.Status NOT IN ('Completed','Rejected')) AS OpenTicketCount
                FROM dbo.Companies c ORDER BY c.Name;")).AsList();
        }

        public async Task<Company?> GetAsync(int id)
        {
            await using var con = await _db.OpenAsync();
            return await con.QuerySingleOrDefaultAsync<Company>(
                "SELECT Id, Name, IsActive, CreatedDate FROM dbo.Companies WHERE Id = @Id;", new { Id = id });
        }

        public async Task<bool> NameExistsAsync(string name, int excludeId = 0)
        {
            await using var con = await _db.OpenAsync();
            return await con.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.Companies WHERE Name = @Name AND Id <> @Id;",
                new { Name = name.Trim(), Id = excludeId }) > 0;
        }

        public async Task<int> CreateAsync(Company c)
        {
            await using var con = await _db.OpenAsync();
            return await con.ExecuteScalarAsync<int>(
                "INSERT INTO dbo.Companies (Name, IsActive) VALUES (@Name, @IsActive); SELECT CAST(SCOPE_IDENTITY() AS INT);", c);
        }

        public async Task UpdateAsync(Company c)
        {
            // New security stamps end the open sessions of this company's users when it is deactivated.
            const string sql = @"
                UPDATE dbo.Companies SET Name = @Name, IsActive = @IsActive WHERE Id = @Id;
                IF @IsActive = 0
                    UPDATE dbo.Users SET SecurityStamp = NEWID() WHERE CompanyId = @Id;
                SELECT Id FROM dbo.Users WHERE CompanyId = @Id;";
            await using var con = await _db.OpenAsync();
            foreach (var userId in await con.QueryAsync<int>(sql, c))
                _cache.Remove(UserRepository.SecurityCacheKey(userId));
        }

        public async Task<IReadOnlyList<UnlinkedClientName>> GetUnlinkedNamesAsync()
        {
            await using var con = await _db.OpenAsync();
            return (await con.QueryAsync<UnlinkedClientName>(@"
                SELECT r.ClientName, COUNT(*) AS TicketCount,
                       SUM(c.N) AS PublicCommentCount, SUM(a.N) AS AttachmentCount
                FROM dbo.ClientRequests r
                CROSS APPLY (SELECT COUNT(*) AS N FROM dbo.RequestComments x WHERE x.RequestId = r.Id AND x.IsInternal = 0) c
                CROSS APPLY (SELECT COUNT(*) AS N FROM dbo.RequestAttachments x WHERE x.RequestId = r.Id) a
                WHERE r.CompanyId IS NULL
                GROUP BY r.ClientName ORDER BY r.ClientName;")).AsList();
        }

        public async Task<int> LinkClientNameAsync(string clientName, Company company, int actorId)
        {
            // ClientName keeps its original text, so the old name is never lost.
            const string sql = @"
                DECLARE @Linked TABLE (Id INT);
                UPDATE dbo.ClientRequests SET CompanyId = @CompanyId
                OUTPUT inserted.Id INTO @Linked
                WHERE CompanyId IS NULL AND ClientName = @ClientName;

                INSERT INTO dbo.RequestHistory (RequestId, UserId, Action, FieldName, OldValue, NewValue)
                SELECT Id, @ActorId, 'Updated', 'Company', NULL, @CompanyName FROM @Linked;

                SELECT COUNT(*) FROM @Linked;";
            await using var con = await _db.OpenAsync();
            await using var tx = await con.BeginTransactionAsync();
            var count = await con.ExecuteScalarAsync<int>(sql,
                new { CompanyId = company.Id, CompanyName = company.Name, ClientName = clientName, ActorId = actorId }, tx);
            await tx.CommitAsync();
            return count;
        }

        public async Task<int?> AddExistingUserAsync(int userId, Company company, int actorId)
        {
            // Role is checked in the UPDATE itself, so a promotion at the same moment cannot slip through.
            // The new security stamp ends open sessions, which still carry the old role.
            const string sql = @"
                DECLARE @WasStaff BIT, @Name NVARCHAR(200);
                DECLARE @Freed TABLE (Id INT);
                SELECT @WasStaff = CASE WHEN Role = 'Client' THEN 0 ELSE 1 END, @Name = FullName
                FROM dbo.Users WITH (UPDLOCK, HOLDLOCK) WHERE Id = @UserId;

                UPDATE dbo.Users SET
                    Role = 'Client', CompanyId = @CompanyId, TeamId = NULL, ManagerUserId = NULL,
                    ClientSince = CASE WHEN Role = 'Client' THEN ClientSince ELSE SYSDATETIME() END,
                    SecurityStamp = NEWID()
                WHERE Id = @UserId AND Role IN ('Agent','Viewer','Client');
                IF @@ROWCOUNT = 0
                BEGIN
                    SELECT CAST(NULL AS INT);
                    RETURN;
                END

                IF @WasStaff = 1
                BEGIN
                    DELETE FROM dbo.UserPermissions WHERE UserId = @UserId;
                    UPDATE dbo.Users SET ManagerUserId = NULL WHERE ManagerUserId = @UserId;

                    UPDATE dbo.ClientRequests SET AssignedToUserId = NULL
                    OUTPUT inserted.Id INTO @Freed
                    WHERE AssignedToUserId = @UserId AND Status NOT IN ('Completed','Rejected');

                    INSERT INTO dbo.RequestHistory (RequestId, UserId, Action, FieldName, OldValue, NewValue)
                    SELECT Id, @ActorId, 'Assigned', 'Assignee', @Name, NULL FROM @Freed;
                END
                SELECT COUNT(*) FROM @Freed;";
            await using var con = await _db.OpenAsync();
            await using var tx = await con.BeginTransactionAsync();
            var freed = await con.ExecuteScalarAsync<int?>(sql, new { UserId = userId, CompanyId = company.Id, ActorId = actorId }, tx);
            await tx.CommitAsync();
            _cache.Remove(UserRepository.AssignableCacheKey);
            _cache.Remove(UserRepository.SecurityCacheKey(userId));
            return freed;
        }
    }
}
