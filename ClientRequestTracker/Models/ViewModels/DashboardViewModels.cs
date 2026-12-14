namespace ClientRequestTracker.Models.ViewModels
{
    // ------------------------------------------------------------------
    // Operations & Metrics Dashboard
    // ------------------------------------------------------------------
    public class DashboardViewModel
    {
        public bool IsScopedToUser { get; set; }
        public int TotalActive { get; set; }
        public int Open { get; set; }
        public int InProgress { get; set; }
        public int Waiting { get; set; }
        public int Critical { get; set; }
        public int Unassigned { get; set; }
        public int SlaBreached { get; set; }
        public int SlaAtRisk { get; set; }
        public int ResolvedLast7Days { get; set; }
        public int CreatedLast7Days { get; set; }
        public double? AvgResolutionHours { get; set; }
        public double SlaComplianceRate { get; set; }

        public List<LabelCount> ByStatus { get; set; } = new();
        public List<LabelCount> ByPriority { get; set; } = new();
        public List<LabelCount> ByType { get; set; } = new();
        public List<TrendPoint> Trend { get; set; } = new();
        public List<WorkloadRow> Workload { get; set; } = new();
        public List<RequestHistoryEntry> RecentActivity { get; set; } = new();
        public List<ClientRequest> UrgentTickets { get; set; } = new();
        public DateTime GeneratedAt { get; set; } = DateTime.Now;
    }

    public class LabelCount
    {
        public string Label { get; set; } = string.Empty;
        public int Count { get; set; }
    }

    public class TrendPoint
    {
        public DateTime Day { get; set; }
        public int Created { get; set; }
        public int Resolved { get; set; }
    }

    public class WorkloadRow
    {
        public int? UserId { get; set; }
        public string Name { get; set; } = string.Empty;
        public int OpenCount { get; set; }
        public int InProgressCount { get; set; }
        public int BreachedCount { get; set; }
        public int ResolvedLast30 { get; set; }
    }
}
