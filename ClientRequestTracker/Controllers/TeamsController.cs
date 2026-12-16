using ClientRequestTracker.Data;
using ClientRequestTracker.Models;
using ClientRequestTracker.Models.ViewModels;
using ClientRequestTracker.Repositories;
using ClientRequestTracker.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;

namespace ClientRequestTracker.Controllers
{
    [Authorize(Policy = Policies.ManageTickets)]
    public class TeamsController : Controller
    {
        private readonly ITeamRepository _teams;
        private readonly IUserRepository _users;
        private readonly ICurrentUser _currentUser;

        public TeamsController(
            ITeamRepository teams,
            IUserRepository users,
            ICurrentUser currentUser)
        {
            _teams = teams;
            _users = users;
            _currentUser = currentUser;
        }

        public async Task<IActionResult> Index()
        {
            ViewBag.IsAdmin = _currentUser.IsAdmin;
            ViewBag.UserTeamId = _currentUser.TeamId;

            var list = await _teams.GetAllAsync();

            // Load users for each team to display in quick view & modals
            IReadOnlyList<AppUser> allUsers;
            if (_currentUser.IsAdmin)
            {
                allUsers = await _users.GetAllAsync();
            }
            else
            {
                allUsers = await _users.GetAllAsync(
                    scopedManagerUserId: _currentUser.Id,
                    scopedTeamId: _currentUser.TeamId);
            }

            ViewBag.TeamUsersMap = allUsers
                .Where(u => u.TeamId.HasValue)
                .GroupBy(u => u.TeamId!.Value)
                .ToDictionary(g => g.Key, g => (IReadOnlyList<AppUser>)g.ToList());

            return View(list);
        }

        [HttpGet]
        [Authorize(Policy = Policies.AdminOnly)]
        public IActionResult Create()
        {
            return View(new TeamFormViewModel { IsActive = true });
        }

        [HttpPost]
        [Authorize(Policy = Policies.AdminOnly)]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(TeamFormViewModel model)
        {
            if (ModelState.IsValid && await _teams.NameExistsAsync(model.Name))
            {
                ModelState.AddModelError(nameof(model.Name), "A team with this name already exists.");
            }

            if (!ModelState.IsValid)
            {
                return View(model);
            }

            var team = new Team
            {
                Name = model.Name.Trim(),
                Description = model.Description?.Trim(),
                IsActive = model.IsActive
            };

            try
            {
                await _teams.CreateAsync(team);
            }
            catch (SqlException e) when (e.IsDuplicateKey())
            {
                ModelState.AddModelError(nameof(model.Name), "A team with this name already exists.");
                return View(model);
            }
            TempData["SuccessMessage"] = $"Team '{team.Name}' created.";
            return RedirectToAction(nameof(Index));
        }

        [HttpGet]
        [Authorize(Policy = Policies.AdminOnly)]
        public async Task<IActionResult> Edit(int id)
        {
            var team = await _teams.GetAsync(id);
            if (team == null) return NotFound();

            var vm = new TeamFormViewModel
            {
                Id = team.Id,
                Name = team.Name,
                Description = team.Description,
                IsActive = team.IsActive
            };
            return View(vm);
        }

        [HttpPost]
        [Authorize(Policy = Policies.AdminOnly)]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(TeamFormViewModel model)
        {
            var team = await _teams.GetAsync(model.Id);
            if (team == null) return NotFound();

            if (ModelState.IsValid && await _teams.NameExistsAsync(model.Name, model.Id))
            {
                ModelState.AddModelError(nameof(model.Name), "A team with this name already exists.");
            }

            if (!ModelState.IsValid)
            {
                return View(model);
            }

            team.Name = model.Name.Trim();
            team.Description = model.Description?.Trim();
            team.IsActive = model.IsActive;

            try
            {
                await _teams.UpdateAsync(team);
            }
            catch (SqlException e) when (e.IsDuplicateKey())
            {
                ModelState.AddModelError(nameof(model.Name), "A team with this name already exists.");
                return View(model);
            }
            TempData["SuccessMessage"] = $"Team '{team.Name}' updated.";
            return RedirectToAction(nameof(Index));
        }
    }
}
