using System.Data.Common;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using ClientRequestTracker.Models;
using Dapper;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;

namespace ClientRequestTracker.Data
{
    public interface IDbConnectionFactory
    {
        Task<DbConnection> OpenAsync(CancellationToken ct = default);
    }

    /// <summary>
    /// Creates pooled SQL connections. ADO.NET connection pooling is on by default,
    /// so opening/closing per operation is cheap and scales well under load.
    /// </summary>
    public sealed class SqlConnectionFactory : IDbConnectionFactory
    {
        private readonly string _connectionString;

        public SqlConnectionFactory(IConfiguration configuration)
        {
            _connectionString = configuration.GetConnectionString("DefaultConnection")
                ?? throw new InvalidOperationException("Connection string 'DefaultConnection' is missing.");
        }

        public async Task<DbConnection> OpenAsync(CancellationToken ct = default)
        {
            var con = new SqlConnection(_connectionString);
            await con.OpenAsync(ct);
            return con;
        }
    }

    public static class SqlErrors
    {
        /// <summary>True when a unique index refused the row, for example when two people save the same name at once.</summary>
        public static bool IsDuplicateKey(this SqlException e) => e.Number is 2601 or 2627;
    }

    /// <summary>
    /// Runs the embedded idempotent schema script and seeds the first admin account.
    /// </summary>
    public static class DbInitializer
    {
        public const string DefaultAdminUsername = "admin";

        public static async Task InitializeAsync(IServiceProvider services)
        {
            using var scope = services.CreateScope();
            var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("DbInitializer");
            var factory = scope.ServiceProvider.GetRequiredService<IDbConnectionFactory>();
            var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher<AppUser>>();
            var env = scope.ServiceProvider.GetRequiredService<IHostEnvironment>();
            var config = scope.ServiceProvider.GetRequiredService<IConfiguration>();

            try
            {
                await using var con = await factory.OpenAsync();

                await con.ExecuteAsync(@"
                    IF OBJECT_ID('dbo.AppMigrations') IS NULL
                        CREATE TABLE dbo.AppMigrations (Name NVARCHAR(100) NOT NULL PRIMARY KEY, AppliedDate DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME());");

                // A script that this database already has is skipped. It recreates triggers, which needs more rights than
                // an IIS app pool account should have. A changed script runs once, so start that build first with an
                // account that owns the database.
                var script = ReadEmbeddedScript().Replace("\r\n", "\n");
                var version = "Schema:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(script)));
                if (await con.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.AppMigrations WHERE Name = @version", new { version }) == 0)
                {
                    var batches = Regex.Split(script, @"^\s*GO\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase);
                    foreach (var batch in batches)
                    {
                        if (string.IsNullOrWhiteSpace(batch)) continue;
                        await con.ExecuteAsync(batch, commandTimeout: 300);
                    }
                    await con.ExecuteAsync(@"
                        IF NOT EXISTS (SELECT 1 FROM dbo.AppMigrations WHERE Name = @version)
                            INSERT INTO dbo.AppMigrations (Name) VALUES (@version);", new { version });
                }

                // Ensure standard teams exist
                var teamCount = await con.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.Teams");
                if (teamCount == 0)
                {
                    await con.ExecuteAsync(@"
                        INSERT INTO dbo.Teams (Name, Description, IsActive)
                        VALUES ('Fleet Support Operations', 'Tier 1 & Tier 2 Telematics Fleet Support', 1),
                               ('Technical Incident Response', 'Critical Hardware, Firmware & Server Integrations', 1);");
                    logger.LogInformation("Seeded standard teams.");
                }

                var defaultTeamId = await con.ExecuteScalarAsync<int?>("SELECT TOP 1 Id FROM dbo.Teams WHERE Name = 'Fleet Support Operations'");

                // Ensure standard role accounts exist for demonstration and operations
                var seedAccounts = new[]
                {
                    new { Username = DefaultAdminUsername, FullName = "System Administrator", Role = Roles.Admin, Password = config["Seed:AdminPassword"], MustChange = 1, TeamId = (int?)null },
                    new { Username = "manager", FullName = "Sarah Jenkins (Operations Manager)", Role = Roles.Manager, Password = config["Seed:DemoPasswords:manager"], MustChange = 0, TeamId = defaultTeamId },
                    new { Username = "employee", FullName = "David Miller (Support Employee)", Role = Roles.Agent, Password = config["Seed:DemoPasswords:employee"], MustChange = 0, TeamId = defaultTeamId },
                    new { Username = "viewer", FullName = "Alex Reed (Executive Viewer)", Role = Roles.Viewer, Password = config["Seed:DemoPasswords:viewer"], MustChange = 0, TeamId = defaultTeamId }
                };

                // No password lives in the code. Each account is created only when its password is configured:
                // Seed:AdminPassword (env var Seed__AdminPassword, or user-secrets in Development) and, in
                // Development only, Seed:DemoPasswords:<username>. The seeded admin must change the password at first sign-in.
                var accountsToSeed = seedAccounts
                    .Where(a => !string.IsNullOrWhiteSpace(a.Password))
                    .Where(a => env.IsDevelopment() || a.Username == DefaultAdminUsername)
                    .ToArray();
                if (!accountsToSeed.Any(a => a.Username == DefaultAdminUsername) &&
                    await con.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.Users WHERE Role = 'Admin'") == 0)
                {
                    logger.LogWarning("No admin account exists. Set Seed:AdminPassword to create the first admin.");
                }

                foreach (var acc in accountsToSeed)
                {
                    var exists = await con.ExecuteScalarAsync<int>(
                        "SELECT COUNT(*) FROM dbo.Users WHERE Username = @Username",
                        new { acc.Username });
                    if (exists == 0)
                    {
                        var u = new AppUser { Username = acc.Username, FullName = acc.FullName };
                        var hash = hasher.HashPassword(u, acc.Password!);
                        await con.ExecuteAsync(@"
                            INSERT INTO dbo.Users (Username, FullName, PasswordHash, Role, TeamId, IsActive, MustChangePassword)
                            VALUES (@Username, @FullName, @Hash, @Role, @TeamId, 1, @MustChange)",
                            new { acc.Username, acc.FullName, Hash = hash, Role = acc.Role, acc.TeamId, MustChange = acc.MustChange });
                        logger.LogInformation("Seeded standard account '{User}' ({Role}).", acc.Username, acc.Role);
                    }
                }

                if (defaultTeamId.HasValue)
                {
                    await con.ExecuteAsync(@"
                        UPDATE dbo.Users SET TeamId = @TeamId
                        WHERE Username IN ('manager', 'employee', 'viewer') AND TeamId IS NULL;",
                        new { TeamId = defaultTeamId.Value });
                }

                var managerId = await con.ExecuteScalarAsync<int?>("SELECT TOP 1 Id FROM dbo.Users WHERE Username = 'manager'");
                if (managerId.HasValue)
                {
                    await con.ExecuteAsync(@"
                        UPDATE dbo.Users SET ManagerUserId = @MgrId
                        WHERE Username = 'employee' AND ManagerUserId IS NULL;",
                        new { MgrId = managerId.Value });
                }

                // Link legacy free-text assignees / creators to user accounts where names match.
                // Runs once per database (recorded in dbo.AppMigrations), so a user renamed later
                // can never pick up old tickets on a restart.
                if (await con.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.AppMigrations WHERE Name = 'LegacyUserLink'") == 0)
                {
                    await con.ExecuteAsync(UserLinkSql);
                    await con.ExecuteAsync("INSERT INTO dbo.AppMigrations (Name) VALUES ('LegacyUserLink');");
                }

                logger.LogInformation("Database schema verified.");
            }
            catch (Exception ex)
            {
                logger.LogCritical(ex, "Database initialization failed. Check the 'DefaultConnection' connection string.");
                throw;
            }
        }

        public const string UserLinkSql = @"
            -- Legacy free-text names are linked only when exactly one user has that name and that
            -- user existed before the ticket, so a later look-alike account never gains old tickets.
            UPDATE r SET AssignedToUserId = u.Id
            FROM dbo.ClientRequests r
            JOIN dbo.Users u ON u.FullName = r.AssignedTo AND u.CreatedDate <= r.CreatedDate
            WHERE r.AssignedToUserId IS NULL AND r.AssignedTo IS NOT NULL AND r.AssignedTo <> ''
              AND (SELECT COUNT(*) FROM dbo.Users x WHERE x.FullName = r.AssignedTo) = 1;

            UPDATE r SET CreatedByUserId = u.Id
            FROM dbo.ClientRequests r
            JOIN dbo.Users u ON u.FullName = r.CreatedBy AND u.CreatedDate <= r.CreatedDate
            WHERE r.CreatedByUserId IS NULL AND r.CreatedBy IS NOT NULL AND r.CreatedBy <> ''
              AND (SELECT COUNT(*) FROM dbo.Users x WHERE x.FullName = r.CreatedBy) = 1;

            UPDATE r SET ManagerUserId = u.ManagerUserId
            FROM dbo.ClientRequests r
            JOIN dbo.Users u ON u.Id = r.AssignedToUserId
            WHERE r.ManagerUserId IS NULL AND u.ManagerUserId IS NOT NULL;";

        private static string ReadEmbeddedScript()
        {
            var asm = Assembly.GetExecutingAssembly();
            var name = asm.GetManifestResourceNames().Single(n => n.EndsWith("Schema.sql", StringComparison.OrdinalIgnoreCase));
            using var stream = asm.GetManifestResourceStream(name)!;
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
    }
}
