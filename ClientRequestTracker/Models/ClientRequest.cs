using System.ComponentModel.DataAnnotations;

namespace ClientRequestTracker.Models
{
    public class ClientRequest
    {
        public int Id { get; set; }

        public string? RequestCode { get; set; }

        [Required, StringLength(200)]
        [Display(Name = "Client Name")]
        public string ClientName { get; set; } = string.Empty;

        [Display(Name = "Request Date")]
        public DateTime RequestDate { get; set; }

        [Required]
        [Display(Name = "Request Type")]
        public string RequestType { get; set; } = string.Empty;

        [Required]
        public string Priority { get; set; } = TicketPriority.Medium;

        [Required, StringLength(250)]
        public string Title { get; set; } = string.Empty;

        [Required]
        public string Description { get; set; } = string.Empty;

        /// <summary>Legacy free-text assignee. Kept in sync with <see cref="AssignedToUserId"/>.</summary>
        [Display(Name = "Assigned To")]
        public string? AssignedTo { get; set; }

        public string Status { get; set; } = TicketStatus.Open;

        [Display(Name = "Target Date")]
        [DataType(DataType.Date)]
        public DateTime? TargetDate { get; set; }

        [Display(Name = "Completion Date")]
        public DateTime? CompletionDate { get; set; }

        public string? Remarks { get; set; }

        [Display(Name = "Created By")]
        public string? CreatedBy { get; set; }

        [Display(Name = "Created Date")]
        public DateTime CreatedDate { get; set; }

        [Display(Name = "Updated Date")]
        public DateTime? UpdatedDate { get; set; }

        public bool IsArchived { get; set; }

        // ---- Extended fields (added by Database/Schema.sql) ----

        [Display(Name = "Assignee")]
        public int? AssignedToUserId { get; set; }

        public int? CreatedByUserId { get; set; }

        [Display(Name = "Team")]
        public int? TeamId { get; set; }

        [Display(Name = "Manager")]
        public int? ManagerUserId { get; set; }

        [Display(Name = "SLA Due")]
        public DateTime? SlaDueDate { get; set; }

        public DateTime? FirstResponseDate { get; set; }

        /// <summary>Company whose client users may see this ticket. Null means staff only.</summary>
        public int? CompanyId { get; set; }

        // ---- Read-only, populated by joins ----
        public string? AssignedToName { get; set; }
        public string? CreatedByName { get; set; }
        public string? ManagerName { get; set; }
        public string? TeamName { get; set; }
        public string? CompanyName { get; set; }
        public string? CreatedByRole { get; set; }
        public bool RaisedByClient => CreatedByRole == Roles.Client;
        public int CommentCount { get; set; }
        public int AttachmentCount { get; set; }

        public bool IsClosed => TicketStatus.IsClosed(Status);

        public bool IsTargetOverdue =>
            TargetDate.HasValue && TargetDate.Value.Date < DateTime.Today && !IsClosed;

        public SlaState Sla
        {
            get
            {
                if (!SlaDueDate.HasValue) return SlaState.None;
                var due = SlaDueDate.Value;
                if (IsClosed)
                {
                    var closedAt = CompletionDate ?? UpdatedDate ?? DateTime.Now;
                    return closedAt <= due ? SlaState.Met : SlaState.Missed;
                }
                var now = DateTime.Now;
                if (now > due) return SlaState.Breached;
                var window = (due - RequestDate).TotalMinutes;
                var remaining = (due - now).TotalMinutes;
                return window > 0 && remaining / window < 0.25 ? SlaState.AtRisk : SlaState.OnTrack;
            }
        }

        public string DisplayAssignee => AssignedToName ?? AssignedTo ?? string.Empty;
        public string DisplayCreator => CreatedByName ?? CreatedBy ?? string.Empty;
    }
}