using ClientRequestTracker.Data;
using ClientRequestTracker.Models;
using ClientRequestTracker.Models.ViewModels;
using ClientRequestTracker.Repositories;
using ClientRequestTracker.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.Data.SqlClient;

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
        private readonly ICompanyRepository _companies;
        private readonly IAccountRequestRepository _accountRequests;
        private readonly ICurrentUser _currentUser;
        private readonly IPasswordHasher<AppUser> _hasher;
        private readonly ILogger<UsersController> _logger;

        public UsersController(
            IUserRepository users,
            ITeamRepository teams,
            ICompanyRepository companies,
            IAccountRequestRepository accountRequests,
            ICurrentUser currentUser,
            IPasswordHasher<AppUser> hasher,
            ILogger<UsersController> logger)
        {
            _users = users;
            _teams = teams;
            _companies = companies;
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
                ? allUsers.Where(u => !u.ManagerUserId.HasValue && u.Role != Roles.Admin && u.Role != Roles.Client).ToList()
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

        /// <param name="companyId">Opens the form ready to add a client user for this company.</param>
        [HttpGet]
        public async Task<IActionResult> Create(int? fromRequestId = null, int? companyId = null)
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
                ManagerOptions = _currentUser.IsAdmin ? await BuildManagerOptionsAsync() : Enumerable.Empty<SelectListItem>(),
                CompanyOptions = _currentUser.IsAdmin ? await BuildCompanyOptionsAsync(companyId) : Enumerable.Empty<SelectListItem>()
            };
            if (_currentUser.IsAdmin && companyId.HasValue)
            {
                vm.Role = Roles.Client;
                vm.CompanyId = companyId;
                vm.RoleOptions = BuildRoleOptions(Roles.Client);
            }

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
            await ApplyRoleRulesAsync(model);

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

            await CheckTeamAndManagerAsync(model);
            if (!string.IsNullOrWhiteSpace(model.Username) && await _users.UsernameExistsAsync(model.Username))
            {
                ModelState.AddModelError(nameof(model.Username), "This username is already taken.");
            }


            if (!ModelState.IsValid)
            {
                return await ShowCreateAgainAsync(model);
            }

            var user = new AppUser
            {
                Username = model.Username.Trim().ToLowerInvariant(),
                FullName = model.FullName.Trim(),
                Email = string.IsNullOrWhiteSpace(model.Email) ? null : model.Email.Trim().ToLowerInvariant(),
                Role = model.Role,
                TeamId = model.TeamId,
                CompanyId = model.CompanyId,
                CreatedByUserId = _currentUser.Id,
                ManagerUserId = _currentUser.IsAdmin ? model.ManagerUserId : _currentUser.Id,
                IsActive = model.IsActive,
                MustChangePassword = model.MustChangePassword
            };

            user.PasswordHash = _hasher.HashPassword(user, model.Password!);

            int? id;
            try
            {
                id = await _users.CreateAsync(user, model.FromRequestId);
            }
            catch (SqlException e) when (e.IsDuplicateKey())
            {
                ModelState.AddModelError(nameof(model.Username), "This username is already taken.");
                return await ShowCreateAgainAsync(model);
            }
            if (id == null)
            {
                ModelState.AddModelError(string.Empty, "This access request has already been processed.");
                return await ShowCreateAgainAsync(model);
            }
            _logger.LogInformation("{Actor} registered user {Username} (Role: {Role}, TeamId: {TeamId}, ManagerId: {ManagerId}, Id: {Id})",
                _currentUser.IsAdmin ? "Admin" : "Manager", user.Username, user.Role, user.TeamId, user.ManagerUserId, id);

            if (model.FromRequestId.HasValue)
            {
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

            // AdminNotes holds 500 characters.
            var note = string.IsNullOrWhiteSpace(notes) ? "Rejected by department management." : Text.Truncate(notes.Trim(), 499);
            if (!await _accountRequests.SetStatusAsync(id, "Rejected", _currentUser.Id, note))
            {
                TempData["ErrorMessage"] = "This access request has already been processed.";
                return RedirectToAction(nameof(Requests));
            }
            _logger.LogInformation("{Actor} rejected account request #{RequestId} for {Applicant}", _currentUser.FullName, id, Text.OneLine(req.FullName));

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
                CompanyId = user.CompanyId,
                CompanyOptions = _currentUser.IsAdmin ? await BuildCompanyOptionsAsync(user.CompanyId) : Enumerable.Empty<SelectListItem>(),
                RoleOptions = BuildRoleOptions(user.Role, user.Role),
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
            // An external account must never gain staff access, and a staff account has staff-only history.
            if ((model.Role == Roles.Client) != (user.Role == Roles.Client))
            {
                ModelState.AddModelError(nameof(model.Role), user.Role == Roles.Client
                    ? "A client account cannot become a staff account. Create a new account."
                    : "To make this user a client, open Client Companies and choose Add user.");
            }
            await ApplyRoleRulesAsync(model, user.CompanyId);

            if (string.IsNullOrWhiteSpace(model.Email))
            {
                ModelState.AddModelError(nameof(model.Email), "Email address is required.");
            }

            await CheckTeamAndManagerAsync(model, user);
            // The signed-in admin always stays an active admin, so the site can never be left without one.
            if (user.Id == _currentUser.Id && (model.Role != user.Role || !model.IsActive))
            {
                ModelState.AddModelError(nameof(model.Role), "You cannot change your own role or deactivate your own account. Ask another admin.");
            }
            if (!string.IsNullOrWhiteSpace(model.Username) && await _users.UsernameExistsAsync(model.Username, model.Id))
            {
                ModelState.AddModelError(nameof(model.Username), "This username is already taken by another user.");
            }


            if (!ModelState.IsValid)
            {
                return await ShowEditAgainAsync(model, user);
            }

            user.Username = model.Username.Trim().ToLowerInvariant();
            user.FullName = model.FullName.Trim();
            user.Email = string.IsNullOrWhiteSpace(model.Email) ? null : model.Email.Trim().ToLowerInvariant();
            user.Role = model.Role;
            if (_currentUser.IsAdmin)
            {
                user.TeamId = model.TeamId;
                user.ManagerUserId = model.ManagerUserId;
                user.CompanyId = model.CompanyId;
            }
            user.IsActive = model.IsActive;

            try
            {
                await _users.UpdateAsync(user);
            }
            catch (SqlException e) when (e.IsDuplicateKey())
            {
                ModelState.AddModelError(nameof(model.Username), "This username is already taken by another user.");
                return await ShowEditAgainAsync(model, user);
            }
            _logger.LogInformation("{Actor} updated user {Username} (Id: {Id}, Role: {Role}, Active: {Active}, password changed: {PasswordChanged})",
                _currentUser.Username, user.Username, user.Id, user.Role, user.IsActive, !string.IsNullOrWhiteSpace(model.Password));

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

            if (string.IsNullOrWhiteSpace(newPassword) || newPassword.Length is < 8 or > 100)
            {
                TempData["ErrorMessage"] = "Password must be 8 to 100 characters.";
                return RedirectToAction(nameof(Index));
            }

            var hash = _hasher.HashPassword(user, newPassword);
            await _users.SetPasswordAsync(user.Id, hash, mustChange);
            _logger.LogInformation("{Actor} reset password for user {Username} (Id: {Id})",
                _currentUser.IsAdmin ? "Admin" : "Manager", user.Username, id);

            TempData["SuccessMessage"] = $"Password for '{user.Username}' has been reset.";
            return RedirectToAction(nameof(Index));
        }

        private async Task<IActionResult> ShowCreateAgainAsync(UserFormViewModel model)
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
            model.CompanyOptions = _currentUser.IsAdmin ? await BuildCompanyOptionsAsync(model.CompanyId) : Enumerable.Empty<SelectListItem>();
            return View(model);
        }

        private async Task<IActionResult> ShowEditAgainAsync(UserFormViewModel model, AppUser user)
        {
            model.TeamName = user.TeamName;
            model.IsManagerMode = !_currentUser.IsAdmin;
            model.CompanyOptions = _currentUser.IsAdmin ? await BuildCompanyOptionsAsync(model.CompanyId) : Enumerable.Empty<SelectListItem>();
            model.RoleOptions = BuildRoleOptions(model.Role, user.Role);
            model.TeamOptions = _currentUser.IsAdmin ? await BuildTeamOptionsAsync(model.TeamId) : Enumerable.Empty<SelectListItem>();
            model.ManagerOptions = _currentUser.IsAdmin ? await BuildManagerOptionsAsync(model.ManagerUserId) : Enumerable.Empty<SelectListItem>();
            return View(model);
        }

        /// <summary>The team and manager lists are only suggestions to the browser, so check what was posted.</summary>
        private async Task CheckTeamAndManagerAsync(UserFormViewModel model, AppUser? existing = null)
        {
            if (!_currentUser.IsAdmin) return; // set by the server for managers
            if (model.TeamId.HasValue && await _teams.GetAsync(model.TeamId.Value) == null)
                ModelState.AddModelError(nameof(model.TeamId), "Choose a team from the list.");
            // Keeping the current manager is allowed even if they were deactivated later.
            if (model.ManagerUserId.HasValue && model.ManagerUserId != existing?.ManagerUserId
                && !(await _users.GetManagersAsync()).Any(m => m.Id == model.ManagerUserId))
                ModelState.AddModelError(nameof(model.ManagerUserId), "Choose a manager from the list.");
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
            if (user.Role is Roles.Admin or Roles.Manager or Roles.Client) return false;
            return user.ManagerUserId == _currentUser.Id ||
                   user.CreatedByUserId == _currentUser.Id ||
                   (_currentUser.TeamId.HasValue && user.TeamId == _currentUser.TeamId);
        }

        /// <summary>
        /// A client has a company instead of a team and manager; staff have no company.
        /// Clears whichever fields do not apply and checks the rest.
        /// </summary>
        private async Task ApplyRoleRulesAsync(UserFormViewModel model, int? currentCompanyId = null)
        {
            if (!Roles.All.Contains(model.Role))
            {
                ModelState.AddModelError(nameof(model.Role), "Choose a role from the list.");
                return;
            }
            if (model.Role != Roles.Client)
            {
                model.CompanyId = null;
                return;
            }

            model.TeamId = null;
            model.ManagerUserId = null;
            var company = model.CompanyId.HasValue ? await _companies.GetAsync(model.CompanyId.Value) : null;
            if (company == null || (!company.IsActive && company.Id != currentCompanyId))
                ModelState.AddModelError(nameof(model.CompanyId), "Choose an active company for this client.");
        }

        private async Task<IEnumerable<SelectListItem>> BuildCompanyOptionsAsync(int? selectedId = null)
        {
            var list = new List<SelectListItem> { new() { Value = "", Text = "-- Choose a company --" } };
            list.AddRange((await _companies.GetAllAsync())
                .Where(c => c.IsActive || c.Id == selectedId)
                .Select(c => new SelectListItem(c.Name + (c.IsActive ? "" : " (inactive)"), c.Id.ToString(), c.Id == selectedId)));
            return list;
        }

        /// <param name="currentRole">Role of the account being edited; null for a new account.</param>
        private IEnumerable<SelectListItem> BuildRoleOptions(string? selectedRole = null, string? currentRole = null)
        {
            var clientOption = new SelectListItem("Client (Company portal only)", Roles.Client, selectedRole == Roles.Client);
            if (_currentUser.IsAdmin && currentRole == Roles.Client)
            {
                return new List<SelectListItem> { clientOption };
            }
            if (_currentUser.IsAdmin)
            {
                var options = new List<SelectListItem>
                {
                    new() { Value = Roles.Agent, Text = "Agent (Assigned & created tickets)", Selected = selectedRole == Roles.Agent },
                    new() { Value = Roles.Manager, Text = "Manager (Team tickets, assign & staff)", Selected = selectedRole == Roles.Manager },
                    new() { Value = Roles.Admin, Text = "Admin (Full system access)", Selected = selectedRole == Roles.Admin },
                    new() { Value = Roles.Viewer, Text = "Viewer (Read only)", Selected = selectedRole == Roles.Viewer }
                };
                if (currentRole == null) options.Add(clientOption);
                return options;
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
