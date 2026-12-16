using System.Data;
using System.Text;
using ClientRequestTracker.Data;
using ClientRequestTracker.Models;
using ClientRequestTracker.Models.ViewModels;
using ClientRequestTracker.Services;
using Dapper;

namespace ClientRequestTracker.Repositories
{
    public interface ITicketRepository
    {
        Task<PagedResult<ClientRequest>> SearchAsync(TicketQuery query, ICurrentUser user, CancellationToken ct = default);
        Task<Dictionary<string, int>> GetViewCountsAsync(ICurrentUser user, CancellationToken ct = default);
        Task<IReadOnlyList<ClientRequest>> GetForExportAsync(TicketQuery query, ICurrentUser user, int maxRows, CancellationToken ct = default);
        Task<ClientRequest?> GetAsync(int id, CancellationToken ct = default);
        /// <summary>Loads a ticket only when it is inside the user's row-level scope and not archived.</summary>
        Task<ClientRequest?> GetScopedAsync(int id, ICurrentUser user, CancellationToken ct = default);
        Task<int> CreateAsync(ClientRequest ticket, int actorId);
        Task UpdateAsync(ClientRequest updated, ClientRequest original, int actorId);
        Task ChangeStatusAsync(ClientRequest ticket, string status, int actorId);
        Task AssignAsync(ClientRequest ticket, int? assigneeId, string? assigneeName, int actorId);
        Task SetArchivedAsync(int id, bool archived, int actorId);

        Task<IReadOnlyList<RequestComment>> GetCommentsAsync(int requestId, bool includeInternal);
        Task AddCommentAsync(int requestId, int userId, string body, bool isInternal);
        /// <summary>Adds a client's reply. A ticket that was waiting for the client goes back to In Progress.</summary>
        Task AddClientReplyAsync(int requestId, int userId, string body);
        Task<IReadOnlyList<RequestHistoryEntry>> GetHistoryAsync(int requestId);

        Task<IReadOnlyList<RequestAttachment>> GetAttachmentsAsync(int requestId);
        Task<RequestAttachment?> GetAttachmentAsync(int attachmentId);
        Task AddAttachmentAsync(RequestAttachment attachment);
        Task DeleteAttachmentAsync(RequestAttachment attachment, int actorId);
    }

    public sealed class TicketRepository : ITicketRepository
    {
        private readonly IDbConnectionFactory _db;

        public TicketRepository(IDbConnectionFactory db) => _db = db;

        private const string ClosedList = "('Completed','Rejected')";

        private const string SelectColumns = @"
            r.Id, r.RequestCode, COALESCE(co.Name, r.ClientName) AS ClientName, r.CompanyId, co.Name AS CompanyName, r.RequestDate, r.RequestType, r.Priority, r.Title,
            r.AssignedTo, r.Status, r.TargetDate, r.CompletionDate, r.CreatedBy, r.CreatedDate,
            r.UpdatedDate, r.IsArchived, r.AssignedToUserId, r.CreatedByUserId, r.TeamId, r.ManagerUserId,
            r.SlaDueDate, r.FirstResponseDate,
            au.FullName AS AssignedToName, cu.FullName AS CreatedByName, CASE WHEN r.RequestDate < cu.ClientSince THEN 'Agent' ELSE cu.Role END AS CreatedByRole, mu.FullName AS ManagerName, tm.Name AS TeamName";

        private const string Joins = @"
            FROM dbo.ClientRequests r
            LEFT JOIN dbo.Users au ON au.Id = r.AssignedToUserId
            LEFT JOIN dbo.Users cu ON cu.Id = r.CreatedByUserId
            LEFT JOIN dbo.Users mu ON mu.Id = COALESCE(r.ManagerUserId, au.ManagerUserId)
            LEFT JOIN dbo.Teams tm ON tm.Id = r.TeamId
            LEFT JOIN dbo.Companies co ON co.Id = r.CompanyId";

        /// <summary>Whitelisted sort expressions (never concatenate user input into SQL).</summary>
        private static readonly Dictionary<string, string> SortMap = new(StringComparer.OrdinalIgnoreCase)
        {
            ["code"] = "r.Id",
            ["client"] = "COALESCE(co.Name, r.ClientName)",
            ["title"] = "r.Title",
            ["type"] = "r.RequestType",
            ["priority"] = "CASE r.Priority WHEN 'Critical' THEN 4 WHEN 'High' THEN 3 WHEN 'Medium' THEN 2 ELSE 1 END",
            ["status"] = "r.Status",
            ["assignee"] = "r.AssignedTo",
            ["created"] = "r.RequestDate",
            ["due"] = "r.SlaDueDate",
            ["target"] = "r.TargetDate",
            ["updated"] = "COALESCE(r.UpdatedDate, r.CreatedDate)",
        };

        // ------------------------------------------------------------------
        // Query building
        // ------------------------------------------------------------------
        private static (string Where, DynamicParameters Params) BuildWhere(TicketQuery q, ICurrentUser user)
        {
            var sb = new StringBuilder("WHERE r.IsArchived = @Archived");
            var p = new DynamicParameters();
            p.Add("Archived", q.Archived);
            p.Add("Me", user.Id);
            p.Add("MyCompany", user.CompanyId);
            p.Add("Now", DateTime.Now);

            // Row-level security: agents see tickets they are involved in, clients see their company's.
            sb.Append(TicketAccess.SqlScope(user));

            if (!q.Archived)
            {
                switch (q.View?.ToLowerInvariant())
                {
                    case "mine": sb.Append($" AND r.AssignedToUserId = @Me AND r.Status NOT IN {ClosedList}"); break;
                    case "unassigned": sb.Append($" AND r.AssignedToUserId IS NULL AND ISNULL(r.AssignedTo,'') = '' AND r.Status NOT IN {ClosedList}"); break;
                    case "overdue": sb.Append($" AND r.Status NOT IN {ClosedList} AND (r.SlaDueDate < @Now OR r.TargetDate < CAST(@Now AS date))"); break;
                    case "waiting": sb.Append(" AND r.Status = 'Waiting for Client'"); break;
                    case "closed": sb.Append($" AND r.Status IN {ClosedList}"); break;
                    case "all": break;
                    default: sb.Append($" AND r.Status NOT IN {ClosedList}"); break; // "active"
                }
            }

            if (q.Search != null)
            {
                sb.Append(" AND (r.RequestCode LIKE @Search OR r.Title LIKE @Search");
                // Clients cannot search staff names or the original client name.
                if (!user.IsClient)
                    sb.Append(" OR r.ClientName LIKE @Search OR r.AssignedTo LIKE @Search OR r.CompanyId IN (SELECT Id FROM dbo.Companies WHERE Name LIKE @Search)");
                if (int.TryParse(q.Search, out var idSearch))
                {
                    sb.Append(" OR r.Id = @IdSearch");
                    p.Add("IdSearch", idSearch);
                }
                sb.Append(')');
                p.Add("Search", "%" + EscapeLike(q.Search) + "%");
            }
            if (!string.IsNullOrEmpty(q.Status)) { sb.Append(" AND r.Status = @Status"); p.Add("Status", q.Status); }
            if (!string.IsNullOrEmpty(q.Priority)) { sb.Append(" AND r.Priority = @Priority"); p.Add("Priority", q.Priority); }
            if (!string.IsNullOrEmpty(q.RequestType)) { sb.Append(" AND r.RequestType = @RequestType"); p.Add("RequestType", q.RequestType); }
            if (q.AssigneeId == -1) sb.Append(" AND r.AssignedToUserId IS NULL");
            else if (q.AssigneeId.HasValue) { sb.Append(" AND r.AssignedToUserId = @AssigneeId"); p.Add("AssigneeId", q.AssigneeId); }
            if (q.TeamId.HasValue) { sb.Append(" AND r.TeamId = @TeamId"); p.Add("TeamId", q.TeamId); }
            if (q.CompanyId.HasValue) { sb.Append(" AND r.CompanyId = @CompanyId"); p.Add("CompanyId", q.CompanyId); }
            // Sargable date range (no CAST on the column so indexes can be used).
            if (q.DateFrom.HasValue) { sb.Append(" AND r.RequestDate >= @DateFrom"); p.Add("DateFrom", q.DateFrom.Value.Date); }
            if (q.DateTo.HasValue) { sb.Append(" AND r.RequestDate < @DateTo"); p.Add("DateTo", q.DateTo.Value.Date.AddDays(1)); }

            return (sb.ToString(), p);
        }

        private static string EscapeLike(string s) =>
            s.Replace("[", "[[]").Replace("%", "[%]").Replace("_", "[_]");

        private static string OrderBy(TicketQuery q)
        {
            var col = q.Sort != null && SortMap.TryGetValue(q.Sort, out var c) ? c : "r.RequestDate";
            var dir = q.Dir == "asc" ? "ASC" : "DESC";
            // r.Id is the tie-breaker; SQL Server rejects it twice in one ORDER BY (sorting by code is r.Id).
            return col == "r.Id" ? $"ORDER BY r.Id {dir}" : $"ORDER BY {col} {dir}, r.Id DESC";
        }

        // ------------------------------------------------------------------
        // Reads
        // ------------------------------------------------------------------
        public async Task<PagedResult<ClientRequest>> SearchAsync(TicketQuery q, ICurrentUser user, CancellationToken ct = default)
        {
            q.Normalize();
            var (where, p) = BuildWhere(q, user);
            p.Add("Skip", (q.Page - 1) * q.PageSize);
            p.Add("Take", q.PageSize);

            var sql = $@"
                SELECT {SelectColumns},
                       LEFT(r.Description, 160) AS Description,
                       (SELECT COUNT(*) FROM dbo.RequestComments c WHERE c.RequestId = r.Id) AS CommentCount,
                       (SELECT COUNT(*) FROM dbo.RequestAttachments a WHERE a.RequestId = r.Id) AS AttachmentCount
                {Joins}
                {where}
                {OrderBy(q)}
                OFFSET @Skip ROWS FETCH NEXT @Take ROWS ONLY;

                SELECT COUNT(*) FROM dbo.ClientRequests r {where};";

            await using var con = await _db.OpenAsync(ct);
            using var multi = await con.QueryMultipleAsync(new CommandDefinition(sql, p, cancellationToken: ct));
            var items = (await multi.ReadAsync<ClientRequest>()).AsList();
            var total = await multi.ReadSingleAsync<int>();

            // If the user is beyond the last page (e.g. after filtering), clamp and retry once.
            if (items.Count == 0 && total > 0 && q.Page > 1)
            {
                q.Page = (int)Math.Ceiling(total / (double)q.PageSize);
                return await SearchAsync(q, user, ct);
            }

            return new PagedResult<ClientRequest> { Items = items, TotalCount = total, Page = q.Page, PageSize = q.PageSize };
        }

        public async Task<Dictionary<string, int>> GetViewCountsAsync(ICurrentUser user, CancellationToken ct = default)
        {
            var scope = TicketAccess.SqlScope(user);
            var sql = $@"
                SELECT
                    SUM(CASE WHEN r.Status NOT IN {ClosedList} THEN 1 ELSE 0 END) AS active,
                    SUM(CASE WHEN r.Status NOT IN {ClosedList} AND r.AssignedToUserId = @Me THEN 1 ELSE 0 END) AS mine,
                    SUM(CASE WHEN r.Status NOT IN {ClosedList} AND r.AssignedToUserId IS NULL AND ISNULL(r.AssignedTo,'') = '' THEN 1 ELSE 0 END) AS unassigned,
                    SUM(CASE WHEN r.Status NOT IN {ClosedList} AND (r.SlaDueDate < @Now OR r.TargetDate < CAST(@Now AS date)) THEN 1 ELSE 0 END) AS overdue,
                    SUM(CASE WHEN r.Status = 'Waiting for Client' THEN 1 ELSE 0 END) AS waiting,
                    SUM(CASE WHEN r.Status IN {ClosedList} THEN 1 ELSE 0 END) AS closed,
                    COUNT(*) AS [all]
                FROM dbo.ClientRequests r
                WHERE r.IsArchived = 0{scope};";

            await using var con = await _db.OpenAsync(ct);
            var row = await con.QuerySingleAsync(new CommandDefinition(sql, new { Me = user.Id, MyCompany = user.CompanyId, Now = DateTime.Now }, cancellationToken: ct));
            var dict = new Dictionary<string, int>();
            foreach (var kv in (IDictionary<string, object>)row)
                dict[kv.Key] = kv.Value == null ? 0 : Convert.ToInt32(kv.Value);
            return dict;
        }

        public async Task<IReadOnlyList<ClientRequest>> GetForExportAsync(TicketQuery q, ICurrentUser user, int maxRows, CancellationToken ct = default)
        {
            q.Normalize();
            var (where, p) = BuildWhere(q, user);
            p.Add("Max", maxRows);
            var sql = $@"
                SELECT TOP (@Max) {SelectColumns}, r.Description{(user.IsClient ? "" : ", r.Remarks")}
                {Joins}
                {where}
                {OrderBy(q)};";

            await using var con = await _db.OpenAsync(ct);
            var rows = await con.QueryAsync<ClientRequest>(new CommandDefinition(sql, p, commandTimeout: 120, cancellationToken: ct));
            return rows.AsList();
        }

        public async Task<ClientRequest?> GetAsync(int id, CancellationToken ct = default)
        {
            var sql = $@"SELECT {SelectColumns}, r.Description, r.Remarks {Joins} WHERE r.Id = @Id;";
            await using var con = await _db.OpenAsync(ct);
            return await con.QuerySingleOrDefaultAsync<ClientRequest>(new CommandDefinition(sql, new { Id = id }, cancellationToken: ct));
        }

        public async Task<ClientRequest?> GetScopedAsync(int id, ICurrentUser user, CancellationToken ct = default)
        {
            var sql = $@"SELECT {SelectColumns}, r.Description {Joins} WHERE r.Id = @Id AND r.IsArchived = 0{TicketAccess.SqlScope(user)};";
            await using var con = await _db.OpenAsync(ct);
            return await con.QuerySingleOrDefaultAsync<ClientRequest>(new CommandDefinition(sql,
                new { Id = id, Me = user.Id, MyCompany = user.CompanyId }, cancellationToken: ct));
        }

        // ------------------------------------------------------------------
        // Writes
        // ------------------------------------------------------------------
        public async Task<int> CreateAsync(ClientRequest t, int actorId)
        {
            const string sql = @"
                INSERT INTO dbo.ClientRequests
                    (ClientName, RequestType, Priority, Title, Description, AssignedTo, Status, TargetDate,
                     CompletionDate, Remarks, CreatedBy, AssignedToUserId, CreatedByUserId, TeamId, CompanyId, SlaDueDate, ManagerUserId)
                VALUES
                    (@ClientName, @RequestType, @Priority, @Title, @Description, @AssignedTo, @Status, @TargetDate,
                     CASE WHEN @Status IN ('Completed', 'Closed', 'Resolved') THEN GETDATE() ELSE NULL END,
                     @Remarks, @CreatedBy, @AssignedToUserId, @CreatedByUserId, @TeamId, @CompanyId, @SlaDueDate,
                     (SELECT ManagerUserId FROM dbo.Users WHERE Id = @AssignedToUserId));

                DECLARE @NewId INT = CAST(SCOPE_IDENTITY() AS INT);
                IF @NewId IS NULL SET @NewId = CAST(IDENT_CURRENT('dbo.ClientRequests') AS INT);

                -- Generate a request code unless the column is computed / filled by a trigger.
                IF COLUMNPROPERTY(OBJECT_ID('dbo.ClientRequests'), 'RequestCode', 'IsComputed') = 0
                    EXEC sp_executesql
                        N'UPDATE dbo.ClientRequests
                          SET RequestCode = ''REQ-'' + RIGHT(''00000'' + CAST(Id AS VARCHAR(10)), 5)
                          WHERE Id = @Id AND (RequestCode IS NULL OR RequestCode = '''')',
                        N'@Id INT', @Id = @NewId;

                INSERT INTO dbo.RequestHistory (RequestId, UserId, Action) VALUES (@NewId, @CreatedByUserId, 'Created');
                IF @AssignedToUserId IS NOT NULL
                    INSERT INTO dbo.RequestHistory (RequestId, UserId, Action, FieldName, NewValue)
                    VALUES (@NewId, @CreatedByUserId, 'Assigned', 'Assignee', @AssignedTo);

                SELECT @NewId;";

            t.CreatedByUserId = actorId;
            await using var con = await _db.OpenAsync();
            await using var tx = await con.BeginTransactionAsync();
            var id = await con.ExecuteScalarAsync<int>(sql, t, tx);
            await tx.CommitAsync();
            return id;
        }

        public async Task UpdateAsync(ClientRequest u, ClientRequest o, int actorId)
        {
            var changes = new List<object>();
            void Track(string field, string? oldV, string? newV)
            {
                if (!string.Equals(oldV ?? "", newV ?? "", StringComparison.Ordinal))
                {
                    var action = field switch
                    {
                        "Status" => HistoryActions.StatusChanged,
                        "Assignee" => HistoryActions.Assigned,
                        _ => HistoryActions.Updated
                    };
                    changes.Add(new { RequestId = o.Id, UserId = actorId, Action = action, FieldName = field, OldValue = Clip(oldV), NewValue = Clip(newV) });
                }
            }

            Track("Status", o.Status, u.Status);
            Track("Priority", o.Priority, u.Priority);
            Track("Assignee", o.DisplayAssignee, u.AssignedTo);
            Track("Team", o.TeamName, u.TeamName);
            Track("Subject", o.Title, u.Title);
            Track("Client", o.ClientName, u.ClientName);
            Track("Company", o.CompanyName, u.CompanyName);
            Track("Type", o.RequestType, u.RequestType);
            Track("Target date", o.TargetDate?.ToString("dd MMM yyyy"), u.TargetDate?.ToString("dd MMM yyyy"));
            if (!string.Equals(o.Description, u.Description, StringComparison.Ordinal)) Track("Description", "(previous)", "(edited)");
            if (!string.Equals(o.Remarks ?? "", u.Remarks ?? "", StringComparison.Ordinal)) Track("Remarks", "(previous)", "(edited)");

            if (changes.Count == 0) return;

            const string sql = @"
                UPDATE dbo.ClientRequests SET
                    ClientName = @ClientName,
                    CompanyId = @CompanyId,
                    RequestType = @RequestType,
                    Priority = @Priority,
                    Title = @Title,
                    Description = @Description,
                    AssignedTo = @AssignedTo,
                    AssignedToUserId = @AssignedToUserId,
                    ManagerUserId = (SELECT ManagerUserId FROM dbo.Users WHERE Id = @AssignedToUserId),
                    TeamId = @TeamId,
                    Status = @Status,
                    TargetDate = @TargetDate,
                    SlaDueDate = @SlaDueDate,
                    CompletionDate = CASE
                        WHEN @Status IN ('Completed', 'Closed', 'Resolved') AND CompletionDate IS NULL THEN GETDATE()
                        WHEN @Status NOT IN ('Completed', 'Closed', 'Resolved') THEN NULL
                        ELSE CompletionDate END,
                    FirstResponseDate = CASE
                        WHEN FirstResponseDate IS NULL AND @Status <> 'Open' THEN SYSDATETIME()
                        ELSE FirstResponseDate END,
                    Remarks = @Remarks,
                    UpdatedDate = GETDATE()
                WHERE Id = @Id;";

            const string historySql = @"
                INSERT INTO dbo.RequestHistory (RequestId, UserId, Action, FieldName, OldValue, NewValue)
                VALUES (@RequestId, @UserId, @Action, @FieldName, @OldValue, @NewValue);";

            await using var con = await _db.OpenAsync();
            await using var tx = await con.BeginTransactionAsync();
            await con.ExecuteAsync(sql, u, tx);
            await con.ExecuteAsync(historySql, changes, tx);
            await tx.CommitAsync();
        }

        public async Task ChangeStatusAsync(ClientRequest t, string status, int actorId)
        {
            if (t.Status == status) return;
            const string sql = @"
                UPDATE dbo.ClientRequests SET
                    Status = @Status,
                    CompletionDate = CASE
                        WHEN @Status IN ('Completed', 'Closed', 'Resolved') AND CompletionDate IS NULL THEN GETDATE()
                        WHEN @Status NOT IN ('Completed', 'Closed', 'Resolved') THEN NULL
                        ELSE CompletionDate END,
                    FirstResponseDate = CASE WHEN FirstResponseDate IS NULL AND @Status <> 'Open' THEN SYSDATETIME() ELSE FirstResponseDate END,
                    UpdatedDate = GETDATE()
                WHERE Id = @Id;

                INSERT INTO dbo.RequestHistory (RequestId, UserId, Action, FieldName, OldValue, NewValue)
                VALUES (@Id, @ActorId, 'Status', 'Status', @OldStatus, @Status);";

            await using var con = await _db.OpenAsync();
            await using var tx = await con.BeginTransactionAsync();
            await con.ExecuteAsync(sql, new { t.Id, Status = status, OldStatus = t.Status, ActorId = actorId }, tx);
            await tx.CommitAsync();
        }

        public async Task AssignAsync(ClientRequest t, int? assigneeId, string? assigneeName, int actorId)
        {
            if (t.AssignedToUserId == assigneeId) return;
            const string sql = @"
                UPDATE dbo.ClientRequests SET
                    AssignedToUserId = @AssigneeId,
                    AssignedTo = @AssigneeName,
                    ManagerUserId = (SELECT ManagerUserId FROM dbo.Users WHERE Id = @AssigneeId),
                    UpdatedDate = GETDATE()
                WHERE Id = @Id;

                INSERT INTO dbo.RequestHistory (RequestId, UserId, Action, FieldName, OldValue, NewValue)
                VALUES (@Id, @ActorId, 'Assigned', 'Assignee', @OldName, @AssigneeName);";

            await using var con = await _db.OpenAsync();
            await using var tx = await con.BeginTransactionAsync();
            await con.ExecuteAsync(sql, new { t.Id, AssigneeId = assigneeId, AssigneeName = assigneeName, OldName = t.DisplayAssignee, ActorId = actorId }, tx);
            await tx.CommitAsync();
        }

        public async Task SetArchivedAsync(int id, bool archived, int actorId)
        {
            const string sql = @"
                UPDATE dbo.ClientRequests SET IsArchived = @Archived, UpdatedDate = GETDATE() WHERE Id = @Id;
                INSERT INTO dbo.RequestHistory (RequestId, UserId, Action) VALUES (@Id, @ActorId, @Action);";

            await using var con = await _db.OpenAsync();
            await con.ExecuteAsync(sql, new
            {
                Id = id,
                Archived = archived,
                ActorId = actorId,
                Action = archived ? HistoryActions.Archived : HistoryActions.Restored
            });
        }

        // ------------------------------------------------------------------
        // Comments / history
        // ------------------------------------------------------------------
        public async Task<IReadOnlyList<RequestComment>> GetCommentsAsync(int requestId, bool includeInternal)
        {
            var sql = @"
                SELECT c.Id, c.RequestId, c.UserId, u.FullName AS UserFullName, CASE WHEN c.CreatedDate < u.ClientSince THEN 'Agent' ELSE u.Role END AS UserRole,
                       c.Body, c.IsInternal, c.CreatedDate
                FROM dbo.RequestComments c
                JOIN dbo.Users u ON u.Id = c.UserId
                WHERE c.RequestId = @RequestId" + (includeInternal ? "" : " AND c.IsInternal = 0") + @"
                ORDER BY c.CreatedDate, c.Id;";
            await using var con = await _db.OpenAsync();
            return (await con.QueryAsync<RequestComment>(sql, new { RequestId = requestId })).AsList();
        }

        public async Task AddCommentAsync(int requestId, int userId, string body, bool isInternal)
        {
            const string sql = @"
                INSERT INTO dbo.RequestComments (RequestId, UserId, Body, IsInternal) VALUES (@RequestId, @UserId, @Body, @IsInternal);
                UPDATE dbo.ClientRequests
                SET UpdatedDate = GETDATE(),
                    FirstResponseDate = COALESCE(FirstResponseDate, SYSDATETIME())
                WHERE Id = @RequestId;
                INSERT INTO dbo.RequestHistory (RequestId, UserId, Action, NewValue)
                VALUES (@RequestId, @UserId, 'Commented', CASE WHEN @IsInternal = 1 THEN 'Internal note' ELSE 'Reply' END);";
            await using var con = await _db.OpenAsync();
            await using var tx = await con.BeginTransactionAsync();
            await con.ExecuteAsync(sql, new { RequestId = requestId, UserId = userId, Body = body, IsInternal = isInternal }, tx);
            await tx.CommitAsync();
        }

        public async Task AddClientReplyAsync(int requestId, int userId, string body)
        {
            // FirstResponseDate is left alone: it measures the first answer from staff.
            const string sql = @"
                INSERT INTO dbo.RequestComments (RequestId, UserId, Body, IsInternal) VALUES (@RequestId, @UserId, @Body, 0);

                DECLARE @Old NVARCHAR(50);
                UPDATE dbo.ClientRequests
                SET @Old = Status,
                    Status = CASE WHEN Status = @Waiting THEN @InProgress ELSE Status END,
                    UpdatedDate = GETDATE()
                WHERE Id = @RequestId;

                INSERT INTO dbo.RequestHistory (RequestId, UserId, Action, NewValue)
                VALUES (@RequestId, @UserId, 'Commented', 'Client reply');
                IF @Old = @Waiting
                    INSERT INTO dbo.RequestHistory (RequestId, UserId, Action, FieldName, OldValue, NewValue)
                    VALUES (@RequestId, @UserId, 'Status', 'Status', @Waiting, @InProgress);";
            await using var con = await _db.OpenAsync();
            await using var tx = await con.BeginTransactionAsync();
            await con.ExecuteAsync(sql, new
            {
                RequestId = requestId, UserId = userId, Body = body,
                Waiting = TicketStatus.WaitingForClient, InProgress = TicketStatus.InProgress
            }, tx);
            await tx.CommitAsync();
        }

        public async Task<IReadOnlyList<RequestHistoryEntry>> GetHistoryAsync(int requestId)
        {
            const string sql = @"
                SELECT TOP (500) h.Id, h.RequestId, h.UserId, u.FullName AS UserFullName, h.Action,
                       h.FieldName, h.OldValue, h.NewValue, h.CreatedDate
                FROM dbo.RequestHistory h
                LEFT JOIN dbo.Users u ON u.Id = h.UserId
                WHERE h.RequestId = @RequestId
                ORDER BY h.CreatedDate DESC, h.Id DESC;";
            await using var con = await _db.OpenAsync();
            return (await con.QueryAsync<RequestHistoryEntry>(sql, new { RequestId = requestId })).AsList();
        }

        // ------------------------------------------------------------------
        // Attachments
        // ------------------------------------------------------------------
        private const string AttachmentSelect = @"
            SELECT a.Id, a.RequestId, a.FileName, a.StoredFileName, a.ContentType, a.SizeBytes,
                   a.UploadedByUserId, u.FullName AS UploadedByName, a.UploadedDate
            FROM dbo.RequestAttachments a
            LEFT JOIN dbo.Users u ON u.Id = a.UploadedByUserId";

        public async Task<IReadOnlyList<RequestAttachment>> GetAttachmentsAsync(int requestId)
        {
            await using var con = await _db.OpenAsync();
            return (await con.QueryAsync<RequestAttachment>(AttachmentSelect + " WHERE a.RequestId = @RequestId ORDER BY a.UploadedDate DESC;", new { RequestId = requestId })).AsList();
        }

        public async Task<RequestAttachment?> GetAttachmentAsync(int attachmentId)
        {
            await using var con = await _db.OpenAsync();
            return await con.QuerySingleOrDefaultAsync<RequestAttachment>(AttachmentSelect + " WHERE a.Id = @Id;", new { Id = attachmentId });
        }

        public async Task AddAttachmentAsync(RequestAttachment a)
        {
            const string sql = @"
                INSERT INTO dbo.RequestAttachments (RequestId, FileName, StoredFileName, ContentType, SizeBytes, UploadedByUserId)
                VALUES (@RequestId, @FileName, @StoredFileName, @ContentType, @SizeBytes, @UploadedByUserId);
                INSERT INTO dbo.RequestHistory (RequestId, UserId, Action, NewValue) VALUES (@RequestId, @UploadedByUserId, 'Attached', @ShortName);
                UPDATE dbo.ClientRequests SET UpdatedDate = GETDATE() WHERE Id = @RequestId;";
            await using var con = await _db.OpenAsync();
            await con.ExecuteAsync(sql, new
            {
                a.RequestId, a.FileName, a.StoredFileName, a.ContentType, a.SizeBytes, a.UploadedByUserId,
                ShortName = Clip(a.FileName)
            });
        }

        public async Task DeleteAttachmentAsync(RequestAttachment a, int actorId)
        {
            const string sql = @"
                DELETE FROM dbo.RequestAttachments WHERE Id = @Id;
                INSERT INTO dbo.RequestHistory (RequestId, UserId, Action, OldValue) VALUES (@RequestId, @ActorId, 'AttachmentRemoved', @ShortName);";
            await using var con = await _db.OpenAsync();
            await con.ExecuteAsync(sql, new { a.Id, a.RequestId, ActorId = actorId, ShortName = Clip(a.FileName) });
        }

        private static string? Clip(string? s) => s == null ? null : s.Length <= 400 ? s : s[..397] + "...";
    }
}
