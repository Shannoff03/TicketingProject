using System.ComponentModel.DataAnnotations;

namespace ClientRequestTracker.Models.ViewModels
{
    // ------------------------------------------------------------------
    // Client portal
    // ------------------------------------------------------------------
    public class PortalListViewModel
    {
        public string CompanyName { get; init; } = string.Empty;
        public PagedResult<ClientRequest> Result { get; init; } = new();
        public TicketQuery Query { get; init; } = new();
        public Dictionary<string, int> ViewCounts { get; init; } = new();
    }

    /// <summary>Holds only what a client may choose. Company, status and assignee are set by the server.</summary>
    public class PortalTicketFormViewModel
    {
        public const int MaxFiles = 10;

        [Required(ErrorMessage = "Enter a short title."), StringLength(200), Display(Name = "Title")]
        public string Title { get; set; } = string.Empty;

        [Required(ErrorMessage = "Choose a type."), Display(Name = "Type")]
        public string RequestType { get; set; } = string.Empty;

        [Required]
        public string Priority { get; set; } = TicketPriority.Medium;

        [Required(ErrorMessage = "Describe the issue or request."), StringLength(8000)]
        public string Description { get; set; } = string.Empty;

        public List<IFormFile>? Files { get; set; }
    }

    public class PortalDetailsViewModel
    {
        public ClientRequest Ticket { get; init; } = new();
        public IReadOnlyList<RequestComment> Comments { get; init; } = Array.Empty<RequestComment>();
        public IReadOnlyList<RequestAttachment> Attachments { get; init; } = Array.Empty<RequestAttachment>();
        /// <summary>False once the ticket is closed: a reply there would go unnoticed.</summary>
        public bool CanReply => !Ticket.IsClosed;
    }

    // ------------------------------------------------------------------
    // Company administration
    // ------------------------------------------------------------------
    public class CompanyFormViewModel
    {
        public int Id { get; set; }

        [Required, StringLength(150), Display(Name = "Company name")]
        public string Name { get; set; } = string.Empty;

        public bool IsActive { get; set; } = true;
    }

    public class CompanyAddUserViewModel
    {
        public Company Company { get; init; } = new();
        /// <summary>Accounts that can be moved to this company: agents, viewers, and clients of other companies.</summary>
        public IReadOnlyList<AppUser> Accounts { get; init; } = Array.Empty<AppUser>();
    }

    public class CompaniesViewModel
    {
        public IReadOnlyList<Company> Companies { get; init; } = Array.Empty<Company>();
        public IReadOnlyList<UnlinkedClientName> Unlinked { get; init; } = Array.Empty<UnlinkedClientName>();
    }
}
