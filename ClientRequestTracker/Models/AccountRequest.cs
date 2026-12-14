namespace ClientRequestTracker.Models
{
    public class AccountRequest
    {
        public int Id { get; set; }
        public string FullName { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public string? DesiredUsername { get; set; }
        public string RequestedRole { get; set; } = Roles.Agent;
        public int? TeamId { get; set; }
        public string? TeamName { get; set; }
        public string? JobTitle { get; set; }
        public string? PhoneNumber { get; set; }
        public string Justification { get; set; } = string.Empty;
        public string Status { get; set; } = "Pending"; // Pending, Approved, Rejected
        public string? AdminNotes { get; set; }
        public int? ProcessedByUserId { get; set; }
        public string? ProcessedByUserName { get; set; }
        public DateTime? ProcessedDate { get; set; }
        public DateTime CreatedDate { get; set; }
    }
}
