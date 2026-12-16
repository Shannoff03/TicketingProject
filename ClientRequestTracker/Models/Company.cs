namespace ClientRequestTracker.Models
{
    /// <summary>A client organisation. Its users see its tickets in the client portal.</summary>
    public class Company
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public bool IsActive { get; set; } = true;
        public DateTime CreatedDate { get; set; }

        // ---- Read-only, filled by list queries ----
        public int UserCount { get; set; }
        public int TicketCount { get; set; }
        public int OpenTicketCount { get; set; }
    }

    /// <summary>A free-text client name on tickets that are not linked to a company yet.</summary>
    public class UnlinkedClientName
    {
        public string ClientName { get; set; } = string.Empty;
        public int TicketCount { get; set; }
        public int PublicCommentCount { get; set; }
        public int AttachmentCount { get; set; }
    }
}
