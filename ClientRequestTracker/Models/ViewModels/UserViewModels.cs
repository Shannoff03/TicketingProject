using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace ClientRequestTracker.Models.ViewModels
{
    // ------------------------------------------------------------------
    // User Management & Profiles
    // ------------------------------------------------------------------
    public class UserFormViewModel
    {
        public int Id { get; set; }

        [Required, StringLength(64), RegularExpression(@"^[a-zA-Z0-9._\-]+$", ErrorMessage = "Letters, numbers, dot, dash and underscore only.")]
        public string Username { get; set; } = string.Empty;

        // 100, not the column's 150: the name is copied to ClientRequests.AssignedTo and CreatedBy, which hold 100.
        [Required, StringLength(100), Display(Name = "Full name")]
        public string FullName { get; set; } = string.Empty;

        [Required(ErrorMessage = "Email address is required."), EmailAddress(ErrorMessage = "Please enter a valid email address."), StringLength(256), Display(Name = "Email Address")]
        public string Email { get; set; } = string.Empty;

        [Required]
        public string Role { get; set; } = Roles.Agent;

        [Display(Name = "Team")]
        public int? TeamId { get; set; }

        [Display(Name = "Active")]
        public bool IsActive { get; set; } = true;

        [DataType(DataType.Password), StringLength(100, MinimumLength = 8, ErrorMessage = "Password must be at least 8 characters.")]
        [Display(Name = "Password")]
        public string? Password { get; set; }

        [Display(Name = "Require password change at next login")]
        public bool MustChangePassword { get; set; } = true;

        [Display(Name = "Reporting Manager")]
        public int? ManagerUserId { get; set; }
        public string? ManagerName { get; set; }

        [Display(Name = "Company")]
        public int? CompanyId { get; set; }
        public IEnumerable<SelectListItem> CompanyOptions { get; set; } = Enumerable.Empty<SelectListItem>();

        public IEnumerable<SelectListItem> ManagerOptions { get; set; } = Enumerable.Empty<SelectListItem>();

        public IEnumerable<SelectListItem> TeamOptions { get; set; } = Enumerable.Empty<SelectListItem>();
        public IEnumerable<SelectListItem> RoleOptions { get; set; } = Enumerable.Empty<SelectListItem>();
        public bool IsEdit => Id > 0;
        public bool IsManagerMode { get; set; }
        public string? TeamName { get; set; }
        public int? FromRequestId { get; set; }
    }

    public class ManagerOverviewItem
    {
        public int Id { get; set; }
        public string FullName { get; set; } = string.Empty;
        public string Username { get; set; } = string.Empty;
        public string? Email { get; set; }
        public string Role { get; set; } = string.Empty;
        public int? TeamId { get; set; }
        public string? TeamName { get; set; }
        public bool IsActive { get; set; }
        public int DirectReportCount { get; set; }
        public int TeamOpenTicketCount { get; set; }
        public IReadOnlyList<AppUser> DirectReports { get; set; } = Array.Empty<AppUser>();
    }

    public class ManagersOverviewViewModel
    {
        public IReadOnlyList<ManagerOverviewItem> Managers { get; set; } = Array.Empty<ManagerOverviewItem>();
        public int UnassignedManagerUserCount { get; set; }
        public IReadOnlyList<AppUser> UnassignedUsers { get; set; } = Array.Empty<AppUser>();
        public bool IsAdmin { get; set; }
        public int? CurrentUserId { get; set; }
        public string? CurrentUserRole { get; set; }
    }
}
