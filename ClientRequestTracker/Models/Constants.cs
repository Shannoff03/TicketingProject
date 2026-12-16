namespace ClientRequestTracker.Models
{
    /// <summary>Application roles. Stored as plain strings in dbo.Users.Role.</summary>
    public static class Roles
    {
        public const string Admin = "Admin";
        public const string Manager = "Manager";
        public const string Agent = "Agent";
        public const string Viewer = "Viewer";
        /// <summary>External user. Belongs to a company and may use only the client portal.</summary>
        public const string Client = "Client";

        public static readonly string[] All = { Admin, Manager, Agent, Viewer, Client };
        /// <summary>Internal FMS Tech roles. Everything outside the portal requires one of these.</summary>
        public static readonly string[] Staff = { Admin, Manager, Agent, Viewer };

        /// <summary>Roles that can own a ticket.</summary>
        public static bool CanBeAssigned(string? role) => role is Admin or Manager or Agent;

        public static string Describe(string role) => role switch
        {
            Admin => "Full access, including users, teams and system settings.",
            Manager => "Sees every ticket, assigns work, archives, exports and views team analytics.",
            Agent => "Works on tickets assigned to or created by them.",
            Viewer => "Read-only access to tickets and dashboards.",
            Client => "Raises and follows their own company's tickets in the client portal.",
            _ => string.Empty
        };
    }

    /// <summary>Authorization policy names.</summary>
    public static class Policies
    {
        public const string AdminOnly = "AdminOnly";
        /// <summary>Admin + Manager: assign, archive, restore, export, see all tickets.</summary>
        public const string ManageTickets = "ManageTickets";
        /// <summary>Admin + Manager + Agent: create, edit, comment.</summary>
        public const string WorkTickets = "WorkTickets";
        /// <summary>Admins, plus any user granted <see cref="Permissions.SlaGenerator"/>.</summary>
        public const string SlaGenerator = "SlaGenerator";
        /// <summary>Client accounts only: the client portal.</summary>
        public const string ClientPortal = "ClientPortal";
    }

    /// <summary>
    /// Feature permissions granted per user in dbo.UserPermissions, on top of the user's role.
    /// Admins hold every permission implicitly, so they never need a row.
    /// </summary>
    public static class Permissions
    {
        public const string SlaGenerator = "SlaGenerator";

        public static readonly string[] All = { SlaGenerator };

        public static string Describe(string permission) => permission switch
        {
            SlaGenerator => "Use the Software Support SLA Generator.",
            _ => string.Empty
        };
    }

    public static class TicketStatus
    {
        public const string Open = "Open";
        public const string InProgress = "In Progress";
        public const string WaitingForClient = "Waiting for Client";
        public const string Completed = "Completed";
        public const string Rejected = "Rejected";

        public static readonly string[] All = { Open, InProgress, WaitingForClient, Completed, Rejected };
        public static readonly string[] Closed = { Completed, Rejected };

        public static bool IsClosed(string? status) => status == Completed || status == Rejected;

        public static string CssClass(string? status) => status switch
        {
            InProgress => "status-progress",
            WaitingForClient => "status-waiting",
            Completed => "status-completed",
            Rejected => "status-rejected",
            _ => "status-open"
        };
    }

    public static class TicketPriority
    {
        public const string Low = "Low";
        public const string Medium = "Medium";
        public const string High = "High";
        public const string Critical = "Critical";

        public static readonly string[] All = { Low, Medium, High, Critical };

        public static string CssClass(string? priority) => priority switch
        {
            Critical => "prio-critical",
            High => "prio-high",
            Medium => "prio-medium",
            _ => "prio-low"
        };
    }

    public static class TicketTypes
    {
        public static readonly string[] All =
        {
            "Bug", "Change Request", "Report Request", "Data Issue", "Support", "New Feature"
        };
    }

    public enum SlaState
    {
        None,
        OnTrack,
        AtRisk,
        Breached,
        Met,
        Missed
    }
}
