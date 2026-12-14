namespace ClientRequestTracker.Models
{
    public class AppUser
    {
        public int Id { get; set; }
        public string Username { get; set; } = string.Empty;
        public string FullName { get; set; } = string.Empty;
        public string? Email { get; set; }
        public string PasswordHash { get; set; } = string.Empty;
        public string Role { get; set; } = Roles.Agent;
        public int? TeamId { get; set; }
        public string? TeamName { get; set; }
        public bool IsActive { get; set; } = true;
        public bool MustChangePassword { get; set; }
        public Guid SecurityStamp { get; set; }
        public DateTime? LastLoginDate { get; set; }
        public DateTime CreatedDate { get; set; }

        public int? CreatedByUserId { get; set; }
        public int? ManagerUserId { get; set; }
        public string? ManagerName { get; set; }

        public int OpenTicketCount { get; set; }
    }
}
