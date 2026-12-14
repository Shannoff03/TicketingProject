using ClientRequestTracker.Data;
using Dapper;
using Microsoft.Extensions.Caching.Memory;

namespace ClientRequestTracker.Repositories
{
    /// <summary>
    /// Per-user feature permissions (dbo.UserPermissions). Role checks stay in the
    /// authorization policies; this only answers "was this user granted X".
    /// </summary>
    public interface IPermissionRepository
    {
        Task<bool> HasAsync(int userId, string permission);
        Task<IReadOnlyList<string>> GetForUserAsync(int userId);
        Task<IReadOnlyList<int>> GetUserIdsWithAsync(string permission);
        Task GrantAsync(int userId, string permission, int? grantedByUserId);
        Task RevokeAsync(int userId, string permission);
    }

    public sealed class PermissionRepository : IPermissionRepository
    {
        // Short cache: the layout asks on every page view. Grant/Revoke clear the entry,
        // so a change made through this repository applies at once; a change made
        // directly in SQL applies within this window.
        private static readonly TimeSpan CacheFor = TimeSpan.FromSeconds(60);

        private readonly IDbConnectionFactory _db;
        private readonly IMemoryCache _cache;

        public PermissionRepository(IDbConnectionFactory db, IMemoryCache cache)
        {
            _db = db;
            _cache = cache;
        }

        private static string Key(int userId) => $"perm:user:{userId}";

        public async Task<bool> HasAsync(int userId, string permission)
        {
            if (userId <= 0) return false;
            var granted = await GetForUserAsync(userId);
            return granted.Contains(permission, StringComparer.OrdinalIgnoreCase);
        }

        public async Task<IReadOnlyList<string>> GetForUserAsync(int userId)
        {
            if (_cache.TryGetValue(Key(userId), out IReadOnlyList<string>? cached) && cached != null)
                return cached;

            await using var con = await _db.OpenAsync();
            var list = (await con.QueryAsync<string>(
                "SELECT Permission FROM dbo.UserPermissions WHERE UserId = @userId",
                new { userId })).ToList();

            _cache.Set(Key(userId), (IReadOnlyList<string>)list, CacheFor);
            return list;
        }

        public async Task<IReadOnlyList<int>> GetUserIdsWithAsync(string permission)
        {
            await using var con = await _db.OpenAsync();
            return (await con.QueryAsync<int>(
                "SELECT UserId FROM dbo.UserPermissions WHERE Permission = @permission",
                new { permission })).ToList();
        }

        public async Task GrantAsync(int userId, string permission, int? grantedByUserId)
        {
            await using var con = await _db.OpenAsync();
            await con.ExecuteAsync(@"
                IF NOT EXISTS (SELECT 1 FROM dbo.UserPermissions WHERE UserId = @userId AND Permission = @permission)
                    INSERT INTO dbo.UserPermissions (UserId, Permission, GrantedByUserId)
                    VALUES (@userId, @permission, @grantedByUserId);",
                new { userId, permission, grantedByUserId });
            _cache.Remove(Key(userId));
        }

        public async Task RevokeAsync(int userId, string permission)
        {
            await using var con = await _db.OpenAsync();
            await con.ExecuteAsync(
                "DELETE FROM dbo.UserPermissions WHERE UserId = @userId AND Permission = @permission",
                new { userId, permission });
            _cache.Remove(Key(userId));
        }
    }
}
