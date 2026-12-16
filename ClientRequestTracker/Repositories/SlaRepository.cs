using ClientRequestTracker.Data;
using Dapper;

namespace ClientRequestTracker.Repositories
{
    public sealed class SlaTeamMember
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public string JobTitle { get; set; } = "";
        public string Email { get; set; } = "";
        public string Phone { get; set; } = "";
    }

    public sealed class SlaClientSummary
    {
        public int Id { get; set; }
        public string ClientName { get; set; } = "";
        public string ShortName { get; set; } = "";
        public DateTime UpdatedDate { get; set; }
        public string? UpdatedBy { get; set; }
    }

    /// <summary>
    /// SLA Generator data shared by everyone with access: FMS Tech people, the current team details
    /// and saved clients. Form answers are stored as the browser sends them (a JSON object);
    /// the server checks shape and size only, because the form owns the keys.
    /// </summary>
    public interface ISlaRepository
    {
        Task<IReadOnlyList<SlaTeamMember>> GetMembersAsync();
        Task UpsertMembersAsync(IEnumerable<SlaTeamMember> members, int userId);
        Task DeleteMemberAsync(int id);
        Task<string?> GetSettingAsync(string key);
        Task SetSettingAsync(string key, string value, int userId);
        Task<IReadOnlyList<SlaClientSummary>> GetClientsAsync();
        Task<string?> GetClientDataAsync(int id);
        Task<int> SaveClientAsync(string clientName, string shortName, string dataJson, int userId);
        Task DeleteClientAsync(int id);
    }

    public sealed class SlaRepository : ISlaRepository
    {
        public const string TeamDetailsKey = "TeamDetails";

        private readonly IDbConnectionFactory _db;
        public SlaRepository(IDbConnectionFactory db) => _db = db;

        public async Task<IReadOnlyList<SlaTeamMember>> GetMembersAsync()
        {
            await using var con = await _db.OpenAsync();
            return (await con.QueryAsync<SlaTeamMember>(
                "SELECT Id, Name, JobTitle, Email, Phone FROM dbo.SlaTeamMembers ORDER BY Name")).ToList();
        }

        // A blank value never overwrites a stored one: a slot that shows only a name
        // must not wipe that person's saved email or phone.
        public async Task UpsertMembersAsync(IEnumerable<SlaTeamMember> members, int userId)
        {
            await using var con = await _db.OpenAsync();
            await using var tx = await con.BeginTransactionAsync();
            foreach (var m in members)
            {
                await con.ExecuteAsync(@"
                    UPDATE dbo.SlaTeamMembers WITH (UPDLOCK, HOLDLOCK)
                    SET JobTitle = CASE WHEN @JobTitle = N'' THEN JobTitle ELSE @JobTitle END,
                        Email    = CASE WHEN @Email    = N'' THEN Email    ELSE @Email    END,
                        Phone    = CASE WHEN @Phone    = N'' THEN Phone    ELSE @Phone    END,
                        UpdatedByUserId = @userId, UpdatedDate = SYSDATETIME()
                    WHERE Name = @Name;
                    IF @@ROWCOUNT = 0
                        INSERT INTO dbo.SlaTeamMembers (Name, JobTitle, Email, Phone, UpdatedByUserId)
                        VALUES (@Name, @JobTitle, @Email, @Phone, @userId);",
                    new { m.Name, m.JobTitle, m.Email, m.Phone, userId }, tx);
            }
            await tx.CommitAsync();
        }

        public async Task DeleteMemberAsync(int id)
        {
            await using var con = await _db.OpenAsync();
            await con.ExecuteAsync("DELETE FROM dbo.SlaTeamMembers WHERE Id = @id", new { id });
        }

        public async Task<string?> GetSettingAsync(string key)
        {
            await using var con = await _db.OpenAsync();
            return await con.ExecuteScalarAsync<string?>(
                "SELECT Value FROM dbo.SlaSettings WHERE SettingKey = @key", new { key });
        }

        public async Task SetSettingAsync(string key, string value, int userId)
        {
            await using var con = await _db.OpenAsync();
            // The transaction holds the key lock until the INSERT, so two first saves at once cannot collide.
            await using var tx = await con.BeginTransactionAsync();
            await con.ExecuteAsync(@"
                UPDATE dbo.SlaSettings WITH (UPDLOCK, HOLDLOCK)
                SET Value = @value, UpdatedByUserId = @userId, UpdatedDate = SYSDATETIME()
                WHERE SettingKey = @key;
                IF @@ROWCOUNT = 0
                    INSERT INTO dbo.SlaSettings (SettingKey, Value, UpdatedByUserId) VALUES (@key, @value, @userId);",
                new { key, value, userId }, tx);
            await tx.CommitAsync();
        }

        public async Task<IReadOnlyList<SlaClientSummary>> GetClientsAsync()
        {
            await using var con = await _db.OpenAsync();
            return (await con.QueryAsync<SlaClientSummary>(@"
                SELECT c.Id, c.ClientName, c.ShortName, c.UpdatedDate, u.FullName AS UpdatedBy
                FROM dbo.SlaClients c
                LEFT JOIN dbo.Users u ON u.Id = c.UpdatedByUserId
                ORDER BY c.ClientName")).ToList();
        }

        public async Task<string?> GetClientDataAsync(int id)
        {
            await using var con = await _db.OpenAsync();
            return await con.ExecuteScalarAsync<string?>(
                "SELECT DataJson FROM dbo.SlaClients WHERE Id = @id", new { id });
        }

        public async Task<int> SaveClientAsync(string clientName, string shortName, string dataJson, int userId)
        {
            await using var con = await _db.OpenAsync();
            // The transaction holds the key lock until the INSERT, so two first saves at once cannot collide.
            await using var tx = await con.BeginTransactionAsync();
            var id = await con.ExecuteScalarAsync<int>(@"
                DECLARE @id INT;
                UPDATE dbo.SlaClients WITH (UPDLOCK, HOLDLOCK)
                SET @id = Id, ShortName = @shortName, DataJson = @dataJson,
                    UpdatedByUserId = @userId, UpdatedDate = SYSDATETIME()
                WHERE ClientName = @clientName;
                IF @id IS NULL
                BEGIN
                    INSERT INTO dbo.SlaClients (ClientName, ShortName, DataJson, CreatedByUserId, UpdatedByUserId)
                    VALUES (@clientName, @shortName, @dataJson, @userId, @userId);
                    SET @id = CAST(SCOPE_IDENTITY() AS INT);
                END
                SELECT @id;",
                new { clientName, shortName, dataJson, userId }, tx);
            await tx.CommitAsync();
            return id;
        }

        public async Task DeleteClientAsync(int id)
        {
            await using var con = await _db.OpenAsync();
            await con.ExecuteAsync("DELETE FROM dbo.SlaClients WHERE Id = @id", new { id });
        }
    }
}
