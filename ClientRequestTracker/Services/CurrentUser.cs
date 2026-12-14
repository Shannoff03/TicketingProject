using System.Security.Claims;
using ClientRequestTracker.Models;

namespace ClientRequestTracker.Services
{
    public static class AppClaims
    {
        public const string FullName = "crt:fullname";
        public const string TeamId = "crt:team";
        public const string SecurityStamp = "crt:stamp";
        public const string MustChangePassword = "crt:mustchange";
    }

    /// <summary>Strongly-typed view of the signed-in user.</summary>
    public interface ICurrentUser
    {
        bool IsAuthenticated { get; }
        int Id { get; }
        string Username { get; }
        string FullName { get; }
        string Role { get; }
        int? TeamId { get; }
        bool IsAdmin { get; }
        /// <summary>Admin or Manager.</summary>
        bool CanManage { get; }
        /// <summary>Admin, Manager or Agent (i.e. not a Viewer).</summary>
        bool CanWork { get; }
        /// <summary>Can see all tickets (everyone except Agents).</summary>
        bool SeesAllTickets { get; }
        string Initials { get; }
    }

    public sealed class CurrentUser : ICurrentUser
    {
        private readonly ClaimsPrincipal _principal;

        public CurrentUser(IHttpContextAccessor accessor)
        {
            _principal = accessor.HttpContext?.User ?? new ClaimsPrincipal();
        }

        public bool IsAuthenticated => _principal.Identity?.IsAuthenticated == true;
        public int Id => int.TryParse(_principal.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : 0;
        public string Username => _principal.Identity?.Name ?? string.Empty;
        public string FullName => _principal.FindFirstValue(AppClaims.FullName) ?? Username;
        public string Role => _principal.FindFirstValue(ClaimTypes.Role) ?? string.Empty;
        public int? TeamId => int.TryParse(_principal.FindFirstValue(AppClaims.TeamId), out var t) ? t : null;

        public bool IsAdmin => Role == Roles.Admin;
        public bool CanManage => Role is Roles.Admin or Roles.Manager;
        public bool CanWork => Role is Roles.Admin or Roles.Manager or Roles.Agent;
        public bool SeesAllTickets => Role != Roles.Agent;
        public string Initials => Text.Initials(FullName);
    }

    /// <summary>
    /// Row-level access rules. Keep every permission decision here so the
    /// controller and views stay consistent.
    /// </summary>
    public static class TicketAccess
    {
        public static bool CanView(ICurrentUser user, ClientRequest t) =>
            user.SeesAllTickets || IsInvolved(user, t);

        public static bool CanEdit(ICurrentUser user, ClientRequest t) =>
            !t.IsArchived && (user.CanManage || (user.Role == Roles.Agent && IsInvolved(user, t)));

        public static bool CanComment(ICurrentUser user, ClientRequest t) =>
            !t.IsArchived && user.CanWork && CanView(user, t);

        public static bool CanSeeInternal(ICurrentUser user) => user.CanWork;

        private static bool IsInvolved(ICurrentUser user, ClientRequest t) =>
            t.AssignedToUserId == user.Id || t.CreatedByUserId == user.Id;
    }

    public static class Text
    {
        public static string Initials(string? name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "?";
            var parts = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            return parts.Length == 1
                ? parts[0][..Math.Min(2, parts[0].Length)].ToUpperInvariant()
                : $"{char.ToUpperInvariant(parts[0][0])}{char.ToUpperInvariant(parts[^1][0])}";
        }

        /// <summary>Deterministic avatar colour from a name (keeps the palette on-brand).</summary>
        public static string AvatarColor(string? name)
        {
            string[] palette = { "#40909B", "#2F6F78", "#5B7DB1", "#7A6BB0", "#C0794A", "#4E9F6E", "#B05C7A", "#5F6B7A" };
            if (string.IsNullOrEmpty(name)) return palette[^1];
            var hash = 0;
            foreach (var c in name) hash = (hash * 31 + c) & 0x7FFFFFFF;
            return palette[hash % palette.Length];
        }

        public static string Truncate(string? s, int max) =>
            string.IsNullOrEmpty(s) ? string.Empty : s.Length <= max ? s : s[..max].TrimEnd() + "…";

        public static string FileSize(long bytes) => bytes switch
        {
            < 1024 => $"{bytes} B",
            < 1024 * 1024 => $"{bytes / 1024d:0.#} KB",
            _ => $"{bytes / 1024d / 1024d:0.#} MB"
        };

        public static string Relative(DateTime when)
        {
            var span = DateTime.Now - when;
            if (span.TotalSeconds < 0)
            {
                span = span.Negate();
                if (span.TotalMinutes < 60) return $"in {Math.Max(1, (int)span.TotalMinutes)}m";
                if (span.TotalHours < 24) return $"in {(int)span.TotalHours}h {span.Minutes}m";
                return $"in {(int)span.TotalDays}d";
            }
            if (span.TotalMinutes < 1) return "just now";
            if (span.TotalMinutes < 60) return $"{(int)span.TotalMinutes}m ago";
            if (span.TotalHours < 24) return $"{(int)span.TotalHours}h ago";
            if (span.TotalDays < 7) return $"{(int)span.TotalDays}d ago";
            return when.ToString("dd MMM yyyy");
        }
    }
}
