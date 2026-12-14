using System.ComponentModel.DataAnnotations;

namespace ClientRequestTracker.Models.ViewModels
{
    // ------------------------------------------------------------------
    // Team Management
    // ------------------------------------------------------------------
    public class TeamFormViewModel
    {
        public int Id { get; set; }

        [Required, StringLength(100)]
        public string Name { get; set; } = string.Empty;

        [StringLength(400)]
        public string? Description { get; set; }

        [Display(Name = "Active")]
        public bool IsActive { get; set; } = true;
    }
}
