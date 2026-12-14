using ClientRequestTracker.Models;
using Microsoft.Extensions.Options;

namespace ClientRequestTracker.Services
{
    /// <summary>Resolution targets (hours) per priority. Bound from appsettings "Sla".</summary>
    public class SlaOptions
    {
        public int Critical { get; set; } = 4;
        public int High { get; set; } = 24;
        public int Medium { get; set; } = 72;
        public int Low { get; set; } = 120;

        public int HoursFor(string? priority) => priority switch
        {
            TicketPriority.Critical => Critical,
            TicketPriority.High => High,
            TicketPriority.Medium => Medium,
            _ => Low
        };
    }

    public interface ISlaService
    {
        DateTime CalculateDue(DateTime start, string priority);
        int HoursFor(string priority);
    }

    public sealed class SlaService : ISlaService
    {
        private readonly SlaOptions _options;
        public SlaService(IOptions<SlaOptions> options) => _options = options.Value;

        public DateTime CalculateDue(DateTime start, string priority) => start.AddHours(_options.HoursFor(priority));
        public int HoursFor(string priority) => _options.HoursFor(priority);
    }
}
