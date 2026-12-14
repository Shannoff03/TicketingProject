using ClientRequestTracker.Models;
using ClientRequestTracker.Models.ViewModels;
using ClientRequestTracker.Repositories;
using ClientRequestTracker.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;

/// <summary>
/// User management and access request administration.
/// </summary>
namespace ClientRequestTracker.Controllers
{
    [Authorize(Policy = Policies.ManageTickets)]
    public class UsersController : Controller
    {
        private readonly IUserRepository _users;
        private readonly ITeamRepository _teams;
        private readonly IAccountRequestRepository _accountRequests;
        private readonly ICurrentUser _currentUser;
        private readonly IPasswordHasher<AppUser> _hasher;
        private readonly ILogger<UsersController> _logger;

        public UsersController(
            IUserRepository users,
            ITeamRepository teams,
            IAccountRequestRepository accountRequests,
            ICurrentUser currentUser,
            IPasswordHasher<AppUser> hasher,
            ILogger<UsersController> logger)
        {
            _users = users;
            _teams = teams;
            _accountRequests = accountRequests;
            _currentUser = currentUser;
            _hasher = hasher;
            _logger = logger;
        }

        public async Task<IActionResult> Index(
            string? search = null,
            string? role = null,
            int? teamId = null,
            int? managerId = null,
            string? status = null,
            string? tickets = null,
            string? activity = null,
            string? sortBy = null)
        {
            ViewBag.IsAdmin = _currentUser.IsAdmin;
            ViewBag.Search = search;
            ViewBag.Role = role;
            ViewBag.TeamId = teamId;
            ViewBag.ManagerId = managerId;
            ViewBag.Status = status;
            ViewBag.Tickets = tickets;
            ViewBag.Activity = activity;
            ViewBag.SortBy = sortBy;
            ViewBag.PendingRequestsCount = await _accountRequests.GetPendingCountAsync(!_currentUser.IsAdmin, _currentUser.TeamId);

            // Populate filter select options
            var teams = await _teams.GetAllAsync();
            ViewBag.TeamOptions = teams;

            var managers = await _users.GetManagersAsync();
            ViewBag.ManagerOptions = managers;

            // Count active filters
            int activeFilterCount = 0;
            if (!string.IsNullOrWhiteSpace(search)) activeFilterCount++;
            if (!string.IsNullOrWhiteSpace(role)) activeFilterCount++;
            if (teamId.HasValue) activeFilterCount++;
            if (managerId.HasValue) activeFilterCount++;
            if (!string.IsNullOrWhiteSpace(status)) activeFilterCount++;
            if (!string.IsNullOrWhiteSpace(tickets)) activeFilterCount++;
            if (!string.IsNullOrWhiteSpace(activity)) activeFilterCount++;
            ViewBag.ActiveFilterCount = activeFilterCount;

            if (_currentUser.IsAdmin)
            {
                var list = await _users.GetAllAsync(
                    search: search,
                    role: role,
                    teamId: teamId,
                    managerId: managerId,
                    status: status,
                    tickets: tickets,
                    activity: activity,
                    sortBy: sortBy);
                return View(list);
            }

            // Manager flow: can only see/manage staff under them, created by them, or on their team
            string? teamName = null;
            if (_currentUser.TeamId.HasValue)
            {
                var team = await _teams.GetAsync(_currentUser.TeamId.Value);
                teamName = team?.Name;
            }
            ViewBag.TeamName = teamName ?? "My Department";

            var staffList = await _users.GetAllAsync(
                search: search,
                role: role,
                teamId: teamId,
                managerId: managerId,
                status: status,
                tickets: tickets,
                activity: activity,
                sortBy: sortBy,
                scopedManagerUserId: _currentUser.Id,
                scopedTeamId: _currentUser.TeamId);

            return View(staffList);
        }

        [HttpGet("Users/Managers")]
        [HttpGet("Managers")]
        public async Task<IActionResult> Managers()
        {
            ViewBag.IsAdmin = _currentUser.IsAdmin;
            ViewBag.PendingRequestsCount = await _accountRequests.GetPendingCountAsync(!_currentUser.IsAdmin, _currentUser.TeamId);

            // Fetch all managers/admins
            var managers = await _users.GetManagersOverviewAsync();

            // Fetch all users to map direct reports and unassigned users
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

            // Map direct reports to each manager
            foreach (var mgr in managers)
            {
                mgr.DirectReports = allUsers.Where(u => u.ManagerUserId == mgr.Id).ToList();
            }

            // If Manager mode (not Admin), only show the current manager (or managers in the same team)
            var visibleManagers = _currentUser.IsAdmin
                ? managers
                : managers.Where(m => m.Id == _currentUser.Id || (_currentUser.TeamId.HasValue && m.TeamId == _currentUser.TeamId)).ToList();

            var unassignedUsers = _currentUser.IsAdmin
                ? allUsers.Where(u => !u.ManagerUserId.HasValue && u.Role != Roles.Admin).ToList()
                : (IReadOnlyList<AppUser>)Array.Empty<AppUser>();

            var vm = new ManagersOverviewViewModel
            {
                Managers = visibleManagers,
                UnassignedUsers = unassignedUsers,
                UnassignedManagerUserCount = unassignedUsers.Count,
                IsAdmin = _currentUser.IsAdmin,
                CurrentUserId = _currentUser.Id,
                CurrentUserRole = _currentUser.Role
            };

            return View(vm);
        }

        [HttpGet("Users/Register")]
        public Task<IActionResult> Register() => Create();

        [HttpGet]
        public async Task<IActionResult> Create(int? fromRequestId = null)
        {
            string? teamName = null;
            if (!_currentUser.IsAdmin && _currentUser.TeamId.HasValue)
            {
                var team = await _teams.GetAsync(_currentUser.TeamId.Value);
                teamName = team?.Name;
            }

            var vm = new UserFormViewModel
            {
                Role = Roles.Agent,
                TeamId = _currentUser.IsAdmin ? null : _currentUser.TeamId,
                ManagerUserId = _currentUser.IsAdmin ? null : _currentUser.Id,
                ManagerName = _currentUser.IsAdmin ? null : _currentUser.FullName,
                IsActive = true,
                MustChangePassword = true,
                IsManagerMode = !_currentUser.IsAdmin,
                TeamName = teamName,
                RoleOptions = BuildRoleOptions(Roles.Agent),
                TeamOptions = _currentUser.IsAdmin ? await BuildTeamOptionsAsync() : Enumerable.Empty<SelectListItem>(),
                ManagerOptions = _currentUser.IsAdmin ? await BuildManagerOptionsAsync() : Enumerable.Empty<SelectListItem>()
            };

            if (fromRequestId.HasValue)
            {
                var req = await _accountRequests.GetAsync(fromRequestId.Value);
                if (req != null && !CanHandleRequest(req)) return Forbid();
                if (req != null && req.Status == "Pending")
                {
                    vm.FullName = req.FullName;
                    vm.Email = req.Email;
                    vm.Username = req.DesiredUsername ?? req.Email.Split('@')[0].Replace(".", "");
                    vm.Role = req.RequestedRole;
                    if (_currentUser.IsAdmin && req.TeamId.HasValue)
                    {
                        vm.TeamId = req.TeamId;
                        vm.TeamOptions = await BuildTeamOptionsAsync(req.TeamId);
                    }
                    vm.RoleOptions = BuildRoleOptions(req.RequestedRole);
                    vm.FromRequestId = req.Id;
                }
            }

            return View(vm);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(UserFormViewModel model)
        {
            if (!_currentUser.IsAdmin)
            {
                // Force team and reporting manager to current manager
                model.TeamId = _currentUser.TeamId;
                model.ManagerUserId = _currentUser.Id;
                model.IsManagerMode = true;

                // Managers can only create staff (Agent / Viewer)
                if (model.Role != Roles.Agent && model.Role != Roles.Viewer)
                {
                    ModelState.AddModelError(nameof(model.Role), "Managers can only add staff with Agent or Viewer roles.");
                }
            }

            if (string.IsNullOrWhiteSpace(model.Password))
            {
                ModelState.AddModelError(nameof(model.Password), "Password is required when creating a new user.");
            }

            // Approving a request: it must exist, still be pending, and be one this user may handle.
            if (model.FromRequestId.HasValue)
            {
                var sourceRequest = await _accountRequests.GetAsync(model.FromRequestId.Value);
                if (sourceRequest == null) return NotFound();
                if (!CanHandleRequest(sourceRequest)) return Forbid();
                if (sourceRequest.Status != "Pending")
                {
                    ModelState.AddModelError(string.Empty, "This access request has already been processed.");
                }
            }

            if (string.IsNullOrWhiteSpace(model.Email))
            {
                ModelState.AddModelError(nameof(model.Email), "Email address is required.");
            }

            if (await _users.UsernameExistsAsync(model.Username))
            {
                ModelState.AddModelError(nameof(model.Username), "This username is already taken.");
            }


            if (!ModelState.IsValid)
            {
                if (!_currentUser.IsAdmin && _currentUser.TeamId.HasValue)
                {
                    var team = await _teams.GetAsync(_currentUser.TeamId.Value);
                    model.TeamName = team?.Name;
                }
                model.IsManagerMode = !_currentUser.IsAdmin;
                model.RoleOptions = BuildRoleOptions(model.Role);
                model.TeamOptions = _currentUser.IsAdmin ? await BuildTeamOptionsAsync(model.TeamId) : Enumerable.Empty<SelectListItem>();
                model.ManagerOptions = _currentUser.IsAdmin ? await BuildManagerOptionsAsync(model.ManagerUserId) : Enumerable.Empty<SelectListItem>();
                return View(model);
            }

            var user = new AppUser
            {
                Username = model.Username.Trim().ToLowerInvariant(),
                FullName = model.FullName.Trim(),
                Email = string.IsNullOrWhiteSpace(model.Email) ? null : model.Email.Trim().ToLowerInvariant(),
                Role = model.Role,
                TeamId = model.TeamId,
                CreatedByUserId = _currentUser.Id,
                ManagerUserId = _currentUser.IsAdmin ? model.ManagerUserId : _currentUser.Id,
                IsActive = model.IsActive,
                MustChangePassword = model.MustChangePassword
            };

            user.PasswordHash = _hasher.HashPassword(user, model.Password!);

            var id = await _users.CreateAsync(user);
            _logger.LogInformation("{Actor} registered user {Username} (Role: {Role}, TeamId: {TeamId}, ManagerId: {ManagerId}, Id: {Id})",
                _currentUser.IsAdmin ? "Admin" : "Manager", user.Username, user.Role, user.TeamId, user.ManagerUserId, id);

            if (model.FromRequestId.HasValue)
            {
                await _accountRequests.SetStatusAsync(model.FromRequestId.Value, "Approved", _currentUser.Id, $"Account '{user.Username}' provisioned.");
                _logger.LogInformation("Account request #{RequestId} approved by {Actor} via user creation", model.FromRequestId.Value, _currentUser.FullName);
            }

            TempData["SuccessMessage"] = $"User '{user.FullName}' ({user.Username}) registered successfully.";
            return RedirectToAction(nameof(Index));
        }

        [HttpGet]
        public async Task<IActionResult> Requests(string? status = "Pending")
        {
            ViewBag.IsAdmin = _currentUser.IsAdmin;
            ViewBag.CurrentStatus = status;
            ViewBag.PendingCount = await _accountRequests.GetPendingCountAsync(!_currentUser.IsAdmin, _currentUser.TeamId);

            var list = await _accountRequests.GetAllAsync(
                status: string.IsNullOrWhiteSpace(status) ? null : status,
                managerScope: !_currentUser.IsAdmin,
                teamId: _currentUser.TeamId
            );

            return View(list);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> RejectRequest(int id, string? notes = null)
        {
            var req = await _accountRequests.GetAsync(id);
            if (req == null) return NotFound();

            if (!CanHandleRequest(req))
            {
                return Forbid();
            }

            if (req.Status != "Pending")
            {
                TempData["ErrorMessage"] = "This access request has already been processed.";
                return RedirectToAction(nameof(Requests));
            }

            await _accountRequests.SetStatusAsync(id, "Rejected", _currentUser.Id, notes ?? "Rejected by department management.");
            _logger.LogInformation("{Actor} rejected account request #{RequestId} for {Applicant}", _currentUser.FullName, id, req.FullName);

            TempData["SuccessMessage"] = $"Access request for '{req.FullName}' has been marked as Rejected.";
            return RedirectToAction(nameof(Requests));
        }

        [HttpGet]
        public async Task<IActionResult> Edit(int id)
        {
            var user = await _users.GetAsync(id);
            if (user == null) return NotFound();

            if (!CanManageUser(user))
            {
                return Forbid();
            }

            var vm = new UserFormViewModel
            {
                Id = user.Id,
                Username = user.Username,
                FullName = user.FullName,
                Email = user.Email ?? string.Empty,
                Role = user.Role,
                TeamId = user.TeamId,
                TeamName = user.TeamName,
                ManagerUserId = user.ManagerUserId,
                ManagerName = user.ManagerName ?? (_currentUser.IsAdmin ? null : _currentUser.FullName),
                IsActive = user.IsActive,
                MustChangePassword = user.MustChangePassword,
                IsManagerMode = !_currentUser.IsAdmin,
                RoleOptions = BuildRoleOptions(user.Role),
                TeamOptions = _currentUser.IsAdmin ? await BuildTeamOptionsAsync(user.TeamId) : Enumerable.Empty<SelectListItem>(),
                ManagerOptions = _currentUser.IsAdmin ? await BuildManagerOptionsAsync(user.ManagerUserId) : Enumerable.Empty<SelectListItem>()
            };
            return View(vm);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(UserFormViewModel model)
        {
            var user = await _users.GetAsync(model.Id);
            if (user == null) return NotFound();

            if (!CanManageUser(user))
            {
                return Forbid();
            }

            if (!_currentUser.IsAdmin)
            {
                model.TeamId = _currentUser.TeamId;
                model.ManagerUserId = _currentUser.Id;
                model.IsManagerMode = true;

                if (model.Role != Roles.Agent && model.Role != Roles.Viewer)
                {
                    ModelState.AddModelError(nameof(model.Role), "Managers can only assign Agent or Viewer roles.");
                }
            }

            if (string.IsNullOrWhiteSpace(model.Email))
            {
                ModelState.AddModelError(nameof(model.Email), "Email address is required.");
            }

            if (await _users.UsernameExistsAsync(model.Username, model.Id))
            {
                ModelState.AddModelError(nameof(model.Username), "This username is already taken by another user.");
            }


            if (!ModelState.IsValid)
            {
                model.TeamName = user.TeamName;
                model.IsManagerMode = !_currentUser.IsAdmin;
                model.RoleOptions = BuildRoleOptions(model.Role);
                model.TeamOptions = _currentUser.IsAdmin ? await BuildTeamOptionsAsync(model.TeamId) : Enumerable.Empty<SelectListItem>();
                model.ManagerOptions = _currentUser.IsAdmin ? await BuildManagerOptionsAsync(model.ManagerUserId) : Enumerable.Empty<SelectListItem>();
                return View(model);
            }

            user.Username = model.Username.Trim().ToLowerInvariant();
            user.FullName = model.FullName.Trim();
            user.Email = string.IsNullOrWhiteSpace(model.Email) ? null : model.Email.Trim().ToLowerInvariant();
            user.Role = model.Role;
            if (_currentUser.IsAdmin)
            {
                user.TeamId = model.TeamId;
                user.ManagerUserId = model.ManagerUserId;
            }
            user.IsActive = model.IsActive;

            await _users.UpdateAsync(user);

            // If a new password was provided
            if (!string.IsNullOrWhiteSpace(model.Password))
            {
                var hash = _hasher.HashPassword(user, model.Password);
                await _users.SetPasswordAsync(user.Id, hash, model.MustChangePassword);
            }

            TempData["SuccessMessage"] = $"User '{user.FullName}' updated successfully.";
            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> RemoveFromTeam(int id)
        {
            var user = await _users.GetAsync(id);
            if (user == null) return NotFound();

            if (!CanManageUser(user))
            {
                return Forbid();
            }

            await _users.RemoveFromTeamAsync(id);
            _logger.LogInformation("{Actor} removed user {Username} (Id: {Id}) from team",
                _currentUser.IsAdmin ? "Admin" : "Manager", user.Username, id);

            TempData["SuccessMessage"] = $"'{user.FullName}' has been removed from the team.";
            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ToggleStatus(int id)
        {
            var user = await _users.GetAsync(id);
            if (user == null) return NotFound();

            if (user.Id == _currentUser.Id)
            {
                TempData["ErrorMessage"] = "You cannot deactivate your own account.";
                return RedirectToAction(nameof(Index));
            }

            if (!CanManageUser(user))
            {
                return Forbid();
            }

            var newStatus = !user.IsActive;
            await _users.SetActiveStatusAsync(id, newStatus);
            _logger.LogInformation("{Actor} set user {Username} (Id: {Id}) active status to {Status}",
                _currentUser.IsAdmin ? "Admin" : "Manager", user.Username, id, newStatus);

            TempData["SuccessMessage"] = $"'{user.FullName}' has been {(newStatus ? "activated" : "deactivated")}.";
            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ResetPassword(int id, string newPassword, bool mustChange = true)
        {
            var user = await _users.GetAsync(id);
            if (user == null) return NotFound();

            if (!CanManageUser(user))
            {
                return Forbid();
            }

            if (string.IsNullOrWhiteSpace(newPassword) || newPassword.Length < 8)
            {
                TempData["ErrorMessage"] = "Password must be at least 8 characters.";
                return RedirectToAction(nameof(Index));
            }

            var hash = _hasher.HashPassword(user, newPassword);
            await _users.SetPasswordAsync(user.Id, hash, mustChange);
            _logger.LogInformation("{Actor} reset password for user {Username} (Id: {Id})",
                _currentUser.IsAdmin ? "Admin" : "Manager", user.Username, id);

            TempData["SuccessMessage"] = $"Password for '{user.Username}' has been reset.";
            return RedirectToAction(nameof(Index));
        }

        /// <summary>
        /// Admins handle every access request. A manager handles requests for their own team and
        /// Agent/Viewer requests that chose no team. A manager without a team gets only the latter.
        /// </summary>
        private bool CanHandleRequest(AccountRequest req)
        {
            if (_currentUser.IsAdmin) return true;
            if (req.TeamId == null)
                return req.RequestedRole == Roles.Agent || req.RequestedRole == Roles.Viewer;
            return _currentUser.TeamId.HasValue && req.TeamId == _currentUser.TeamId;
        }

        private bool CanManageUser(AppUser user)
        {
            if (_currentUser.IsAdmin) return true;
            if (user.Role == Roles.Admin || user.Role == Roles.Manager) return false;
            return user.ManagerUserId == _currentUser.Id ||
                   user.CreatedByUserId == _currentUser.Id ||
                   (_currentUser.TeamId.HasValue && user.TeamId == _currentUser.TeamId);
        }

        private IEnumerable<SelectListItem> BuildRoleOptions(string? selectedRole = null)
        {
            if (_currentUser.IsAdmin)
            {
                return new List<SelectListItem>
                {
                    new() { Value = Roles.Agent, Text = "Agent (Assigned & created tickets)", Selected = selectedRole == Roles.Agent },
                    new() { Value = Roles.Manager, Text = "Manager (Team tickets, assign & staff)", Selected = selectedRole == Roles.Manager },
                    new() { Value = Roles.Admin, Text = "Admin (Full system access)", Selected = selectedRole == Roles.Admin },
                    new() { Value = Roles.Viewer, Text = "Viewer (Read only)", Selected = selectedRole == Roles.Viewer }
                };
            }

            // Manager can only assign Agent or Viewer
            return new List<SelectListItem>
            {
                new() { Value = Roles.Agent, Text = "Agent (Can work & update tickets)", Selected = selectedRole == Roles.Agent },
                new() { Value = Roles.Viewer, Text = "Viewer (Read only)", Selected = selectedRole == Roles.Viewer }
            };
        }

        private async Task<IEnumerable<SelectListItem>> BuildTeamOptionsAsync(int? selectedId = null)
        {
            var teams = await _teams.GetAllAsync();
            var list = new List<SelectListItem>
            {
                new() { Value = "", Text = "-- No Team assigned --" }
            };
            list.AddRange(teams.Select(t => new SelectListItem
            {
                Value = t.Id.ToString(),
                Text = t.Name,
                Selected = selectedId.HasValue && selectedId.Value == t.Id
            }));
            return list;
        }

        private async Task<IEnumerable<SelectListItem>> BuildManagerOptionsAsync(int? selectedId = null)
        {
            var managers = await _users.GetManagersAsync();
            var list = new List<SelectListItem>
            {
                new() { Value = "", Text = "-- No Reporting Manager --" }
            };
            list.AddRange(managers.Select(m => new SelectListItem
            {
                Value = m.Id.ToString(),
                Text = $"{m.FullName} ({m.Role}{(m.TeamName != null ? $" - {m.TeamName}" : "")})",
                Selected = selectedId.HasValue && selectedId.Value == m.Id
            }));
            return list;
        }
    }
}
