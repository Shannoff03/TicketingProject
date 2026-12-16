using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace ClientRequestTracker.Models.ViewModels
{
    // ------------------------------------------------------------------
    // Ticket list query (bound from the query string)
    // ------------------------------------------------------------------
    public class TicketQuery
    {
        public const int MaxPageSize = 100;
        private const int MaxPage = 1_000_000; // keeps (Page - 1) * PageSize inside an int

        // SQL Server's datetime starts in 1753, and the search adds one day to DateTo.
        private static readonly DateTime MinDate = new(1753, 1, 1), MaxDate = new(9999, 12, 30);
        private static DateTime? Clamp(DateTime? d) => d < MinDate ? MinDate : d > MaxDate ? MaxDate : d;

        /// <summary>Quick view: all, mine, unassigned, overdue, waiting, open, closed.</summary>
        public string? View { get; set; }
        public string? Search { get; set; }
        public string? Status { get; set; }
        public string? Priority { get; set; }
        public string? RequestType { get; set; }
        /// <summary>User id; -1 means "unassigned".</summary>
        public int? AssigneeId { get; set; }
        public int? TeamId { get; set; }
        public int? CompanyId { get; set; }
        public DateTime? DateFrom { get; set; }
        public DateTime? DateTo { get; set; }
        public string? Sort { get; set; }
        public string? Dir { get; set; }
        public int Page { get; set; } = 1;
        public int PageSize { get; set; } = 25;
        public bool Archived { get; set; }

        public void Normalize()
        {
            Page = Math.Clamp(Page, 1, MaxPage);
            DateFrom = Clamp(DateFrom);
            DateTo = Clamp(DateTo);
            if (PageSize < 10) PageSize = 10;
            if (PageSize > MaxPageSize) PageSize = MaxPageSize;
            Search = string.IsNullOrWhiteSpace(Search) ? null : Search.Trim();
            if (Search?.Length > 100) Search = Search[..100];
            Dir = string.Equals(Dir, "asc", StringComparison.OrdinalIgnoreCase) ? "asc" : "desc";
        }

        public bool HasAdvancedFilters =>
            !string.IsNullOrEmpty(Status) || !string.IsNullOrEmpty(Priority) || !string.IsNullOrEmpty(RequestType)
            || AssigneeId.HasValue || TeamId.HasValue || CompanyId.HasValue || DateFrom.HasValue || DateTo.HasValue;

        /// <summary>Route values used to rebuild links (sorting / paging) keeping current filters.</summary>
        public Dictionary<string, string?> ToRouteValues(int? page = null, string? sort = null, string? dir = null, string? view = null)
        {
            var d = new Dictionary<string, string?>();
            void Add(string k, string? v) { if (!string.IsNullOrEmpty(v)) d[k] = v; }
            Add("view", view ?? View);
            Add("search", Search);
            Add("status", Status);
            Add("priority", Priority);
            Add("requestType", RequestType);
            Add("assigneeId", AssigneeId?.ToString());
            Add("teamId", TeamId?.ToString());
            Add("companyId", CompanyId?.ToString());
            Add("dateFrom", DateFrom?.ToString("yyyy-MM-dd"));
            Add("dateTo", DateTo?.ToString("yyyy-MM-dd"));
            Add("sort", sort ?? Sort);
            Add("dir", dir ?? Dir);
            if ((page ?? Page) > 1) d["page"] = (page ?? Page).ToString();
            if (PageSize != 25) d["pageSize"] = PageSize.ToString();
            return d;
        }
    }

    public class TicketListViewModel
    {
        public PagedResult<ClientRequest> Result { get; init; } = new();
        public TicketQuery Query { get; init; } = new();
        public IReadOnlyList<AppUser> Assignees { get; init; } = Array.Empty<AppUser>();
        public IReadOnlyList<Team> Teams { get; init; } = Array.Empty<Team>();
        public IReadOnlyList<Company> Companies { get; init; } = Array.Empty<Company>();
        public Dictionary<string, int> ViewCounts { get; init; } = new();
    }

    // ------------------------------------------------------------------
    // Ticket create / edit form
    // ------------------------------------------------------------------
    public class TicketFormViewModel
    {
        public const int MaxTextLength = 20_000;
        public const int MaxFiles = 10;

        public int Id { get; set; }
        public string? RequestCode { get; set; }

        /// <summary>Registered client company. When set, the client name comes from the company.</summary>
        [Display(Name = "Client company")]
        public int? CompanyId { get; set; }

        /// <summary>Required only when no company is chosen; the controller checks it.</summary>
        [StringLength(150), Display(Name = "Client name")]
        public string? ClientName { get; set; }

        [Required, StringLength(200), Display(Name = "Subject")]
        public string Title { get; set; } = string.Empty;

        [Required, Display(Name = "Request type")]
        public string RequestType { get; set; } = string.Empty;

        [Required]
        public string Priority { get; set; } = TicketPriority.Medium;

        public string Status { get; set; } = TicketStatus.Open;

        [Display(Name = "Assignee")]
        public int? AssignedToUserId { get; set; }

        [Display(Name = "Team")]
        public int? TeamId { get; set; }

        [Display(Name = "Target date"), DataType(DataType.Date)]
        public DateTime? TargetDate { get; set; }

        [Required, StringLength(MaxTextLength)]
        public string Description { get; set; } = string.Empty;

        [StringLength(MaxTextLength), Display(Name = "Internal remarks")]
        public string? Remarks { get; set; }

        public List<IFormFile>? Files { get; set; }

        // Select lists
        public IEnumerable<SelectListItem> AssigneeOptions { get; set; } = Enumerable.Empty<SelectListItem>();
        public IEnumerable<SelectListItem> TeamOptions { get; set; } = Enumerable.Empty<SelectListItem>();
        public IEnumerable<SelectListItem> CompanyOptions { get; set; } = Enumerable.Empty<SelectListItem>();
        public bool CanAssign { get; set; }
        /// <summary>Changing the company changes which client can see the ticket, so only managers may do it on edit.</summary>
        public bool CanChangeCompany { get; set; } = true;
        public bool IsEdit => Id > 0;
    }

    // ------------------------------------------------------------------
    // Ticket details view
    // ------------------------------------------------------------------
    public class TicketDetailsViewModel
    {
        public ClientRequest Ticket { get; init; } = new();
        public IReadOnlyList<RequestComment> Comments { get; init; } = Array.Empty<RequestComment>();
        public IReadOnlyList<RequestHistoryEntry> History { get; init; } = Array.Empty<RequestHistoryEntry>();
        public IReadOnlyList<RequestAttachment> Attachments { get; init; } = Array.Empty<RequestAttachment>();
        public IReadOnlyList<AppUser> Assignees { get; init; } = Array.Empty<AppUser>();
        public bool CanEdit { get; init; }
        public bool CanManage { get; init; }
        public bool CanComment { get; init; }
        public bool CanSeeInternal { get; init; }
    }
}
