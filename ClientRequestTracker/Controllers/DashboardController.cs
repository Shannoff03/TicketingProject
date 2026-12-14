using ClientRequestTracker.Models;
using ClientRequestTracker.Models.ViewModels;
using ClientRequestTracker.Repositories;
using ClientRequestTracker.Services;
using Microsoft.AspNetCore.Mvc;

namespace ClientRequestTracker.Controllers
{
    public class DashboardController : Controller
    {
        private readonly IDashboardRepository _dashboardRepo;
        private readonly ITicketRepository _ticketRepo;
        private readonly ICurrentUser _currentUser;

        public DashboardController(
            IDashboardRepository dashboardRepo,
            ITicketRepository ticketRepo,
            ICurrentUser currentUser)
        {
            _dashboardRepo = dashboardRepo;
            _ticketRepo = ticketRepo;
            _currentUser = currentUser;
        }

        public async Task<IActionResult> Index()
        {
            var vm = await _dashboardRepo.GetAsync(_currentUser);

            // Populate view counts for quick queue shortcut cards (My Queue, Active, Overdue, Closed)
            var counts = await _ticketRepo.GetViewCountsAsync(_currentUser);
            ViewBag.Counts = counts;

            // Populate recent tickets feed for the unified operations view
            var query = new TicketQuery
            {
                View = _currentUser.Role == Roles.Agent ? "mine" : "active",
                Page = 1,
                PageSize = 6
            };
            var recentResult = await _ticketRepo.SearchAsync(query, _currentUser);
            ViewBag.RecentTickets = recentResult.Items;

            return View(vm);
        }
    }
}

