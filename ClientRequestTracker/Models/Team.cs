namespace ClientRequestTracker.Models
{
    public class Team
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public string? Description { get; set; }
        public bool IsActive { get; set; } = true;
        public DateTime CreatedDate { get; set; }
        public int MemberCount { get; set; }
        public int OpenTicketCount { get; set; }
    }
}
