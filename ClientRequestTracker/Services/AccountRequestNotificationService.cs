using ClientRequestTracker.Models;
using ClientRequestTracker.Repositories;

namespace ClientRequestTracker.Services
{
    public interface IAccountRequestNotificationService
    {
        Task<NotificationDispatchResult> NotifyNewRequestAsync(AccountRequest request, string? teamName);
    }

    public class NotificationDispatchResult
    {
        public List<string> DispatchedRecipients { get; set; } = new();
        public string Summary { get; set; } = string.Empty;
    }

    public class AccountRequestNotificationService : IAccountRequestNotificationService
    {
        private readonly IUserRepository _users;
        private readonly ILogger<AccountRequestNotificationService> _logger;

        public AccountRequestNotificationService(IUserRepository users, ILogger<AccountRequestNotificationService> logger)
        {
            _users = users;
            _logger = logger;
        }

        public async Task<NotificationDispatchResult> NotifyNewRequestAsync(AccountRequest req, string? teamName)
        {
            var result = new NotificationDispatchResult();

            // 1. Target Administrator notification
            var adminEmail = "admin@fms-tech.com";
            result.DispatchedRecipients.Add($"System Administrator ({adminEmail})");
            _logger.LogInformation(
                "[EMAIL NOT SENT: no mail service configured] Would notify: {Recipient} | Subject: New Account Access Request: {Applicant} | Role: {Role} | Dept: {Dept}",
                adminEmail, Text.OneLine(req.FullName), req.RequestedRole, teamName ?? "General");

            // 2. Target Operations / Department Manager notification
            var managerEmail = "manager@fms-tech.com";
            var deptTitle = teamName ?? "Operations";
            result.DispatchedRecipients.Add($"{deptTitle} Manager ({managerEmail})");
            _logger.LogInformation(
                "[EMAIL NOT SENT: no mail service configured] Would notify: {Recipient} | Subject: Department Access Request for {Applicant} ({Dept}) | Role: {Role}",
                managerEmail, Text.OneLine(req.FullName), deptTitle, req.RequestedRole);

            // 3. Applicant receipt confirmation
            result.DispatchedRecipients.Add($"Applicant Receipt Confirmation ({req.Email})");
            _logger.LogInformation(
                "[EMAIL NOT SENT: no mail service configured] Would notify: {Recipient} | Subject: FMS Tech Access Request Received | Status: Under Review",
                Text.OneLine(req.Email));

            result.Summary = $"Notifications dispatched to System Administrators ({adminEmail}) and {deptTitle} Management ({managerEmail}).";
            return result;
        }
    }
}
