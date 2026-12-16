using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace ClientRequestTracker.Models.ViewModels
{
    // ------------------------------------------------------------------
    // Authentication & Account Access
    // ------------------------------------------------------------------
    public class LoginViewModel
    {
        [Required, StringLength(64), Display(Name = "Username")]
        public string Username { get; set; } = string.Empty;

        [Required, StringLength(256), DataType(DataType.Password)]
        public string Password { get; set; } = string.Empty;

        [Display(Name = "Keep me signed in")]
        public bool RememberMe { get; set; }

        public string? ReturnUrl { get; set; }
    }

    public class ChangePasswordViewModel
    {
        [Required, StringLength(256), DataType(DataType.Password), Display(Name = "Current password")]
        public string CurrentPassword { get; set; } = string.Empty;

        [Required, DataType(DataType.Password), Display(Name = "New password")]
        [StringLength(100, MinimumLength = 8, ErrorMessage = "Password must be at least 8 characters.")]
        public string NewPassword { get; set; } = string.Empty;

        [Required, DataType(DataType.Password), Display(Name = "Confirm new password")]
        [Compare(nameof(NewPassword), ErrorMessage = "Passwords do not match.")]
        public string ConfirmPassword { get; set; } = string.Empty;

        public bool IsForced { get; set; }
    }

    public class AccountRequestViewModel
    {
        [Required, StringLength(150), Display(Name = "Full Name")]
        public string FullName { get; set; } = string.Empty;

        [Required, EmailAddress, StringLength(256), Display(Name = "Work Email Address")]
        public string Email { get; set; } = string.Empty;

        [StringLength(64), RegularExpression(@"^[a-zA-Z0-9._\-]*$", ErrorMessage = "Letters, numbers, dot, dash, and underscore only.")]
        [Display(Name = "Desired Username (Optional)")]
        public string? DesiredUsername { get; set; }

        [Required, Display(Name = "Requested Role")]
        public string RequestedRole { get; set; } = Roles.Agent;

        [Display(Name = "Department / Team")]
        public int? TeamId { get; set; }

        [StringLength(100), Display(Name = "Job Title / Designation")]
        public string? JobTitle { get; set; }

        [Phone, StringLength(50), Display(Name = "Phone Number (Optional)")]
        public string? PhoneNumber { get; set; }

        public IEnumerable<SelectListItem> TeamOptions { get; set; } = Enumerable.Empty<SelectListItem>();
        public IEnumerable<SelectListItem> RoleOptions { get; set; } = Enumerable.Empty<SelectListItem>();
    }

    public class AccountRequestConfirmationViewModel
    {
        public string FullName { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public string RequestedRole { get; set; } = string.Empty;
        public string? TeamName { get; set; }
        public DateTime SubmittedAt { get; set; } = DateTime.UtcNow;
    }
}
