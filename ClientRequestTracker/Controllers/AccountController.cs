using System.Security.Claims;
using ClientRequestTracker.Models;
using ClientRequestTracker.Models.ViewModels;
using ClientRequestTracker.Repositories;
using ClientRequestTracker.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Caching.Memory;

namespace ClientRequestTracker.Controllers
{
    // Any signed-in user, clients included. The fallback policy would admit staff only.
    [Authorize]
    public class AccountController : Controller
    {
        private readonly IUserRepository _users;
        private readonly ITeamRepository _teams;
        private readonly IAccountRequestRepository _accountRequests;
        private readonly IAccountRequestNotificationService _notifications;
        private readonly IPasswordHasher<AppUser> _hasher;
        private readonly ICurrentUser _currentUser;
        private readonly IMemoryCache _cache;
        private readonly ILogger<AccountController> _logger;

        public AccountController(
            IUserRepository users,
            ITeamRepository teams,
            IAccountRequestRepository accountRequests,
            IAccountRequestNotificationService notifications,
            IPasswordHasher<AppUser> hasher,
            ICurrentUser currentUser,
            IMemoryCache cache,
            ILogger<AccountController> logger)
        {
            _users = users;
            _teams = teams;
            _accountRequests = accountRequests;
            _notifications = notifications;
            _hasher = hasher;
            _currentUser = currentUser;
            _cache = cache;
            _logger = logger;
        }

        [HttpGet]
        [AllowAnonymous]
        public IActionResult Login(string? returnUrl = null)
        {
            if (User.Identity?.IsAuthenticated == true)
            {
                return RedirectToLocal(returnUrl, _currentUser.IsClient);
            }

            return View(new LoginViewModel { ReturnUrl = returnUrl });
        }

        [HttpGet]
        [AllowAnonymous]
        public async Task<IActionResult> RegisterRequest()
        {
            if (User.Identity?.IsAuthenticated == true)
            {
                return RedirectToAction("Index", "Home");
            }

            var teams = await _teams.GetAllAsync(activeOnly: true);
            var vm = new AccountRequestViewModel
            {
                RequestedRole = Roles.Agent,
                TeamOptions = BuildTeamOptions(teams),
                RoleOptions = BuildRequestedRoleOptions(Roles.Agent)
            };
            return View(vm);
        }

        [HttpPost]
        [AllowAnonymous]
        [ValidateAntiForgeryToken]
        [EnableRateLimiting("register")]
        public async Task<IActionResult> RegisterRequest(AccountRequestViewModel model)
        {
            var teams = await _teams.GetAllAsync(activeOnly: true);

            if (!string.IsNullOrWhiteSpace(model.DesiredUsername) && await _users.UsernameExistsAsync(model.DesiredUsername))
            {
                ModelState.AddModelError(nameof(model.DesiredUsername), "This username is already taken. Please choose another or leave it blank.");
            }

            // Never trust the posted values: Admin cannot be requested, and the team must be an active one.
            if (model.RequestedRole != Roles.Agent && model.RequestedRole != Roles.Viewer && model.RequestedRole != Roles.Manager)
            {
                ModelState.AddModelError(nameof(model.RequestedRole), "Choose Agent, Viewer or Manager.");
            }
            if (model.TeamId.HasValue && !teams.Any(t => t.Id == model.TeamId.Value))
            {
                ModelState.AddModelError(nameof(model.TeamId), "Choose a team from the list, or leave it blank.");
            }

            if (!ModelState.IsValid)
            {
                model.TeamOptions = BuildTeamOptions(teams, model.TeamId);
                model.RoleOptions = BuildRequestedRoleOptions(model.RequestedRole);
                return View(model);
            }

            var req = new AccountRequest
            {
                FullName = model.FullName.Trim(),
                Email = model.Email.Trim().ToLowerInvariant(),
                DesiredUsername = string.IsNullOrWhiteSpace(model.DesiredUsername) ? null : model.DesiredUsername.Trim().ToLowerInvariant(),
                RequestedRole = model.RequestedRole,
                TeamId = model.TeamId,
                JobTitle = string.IsNullOrWhiteSpace(model.JobTitle) ? null : model.JobTitle.Trim(),
                PhoneNumber = string.IsNullOrWhiteSpace(model.PhoneNumber) ? null : model.PhoneNumber.Trim(),
                // The form no longer asks for a justification; the column is NOT NULL, so store an empty string.
                Justification = string.Empty
            };

            var id = await _accountRequests.CreateAsync(req);
            var teamName = teams.FirstOrDefault(t => t.Id == model.TeamId)?.Name;

            // Dispatch notification to Admin and Manager
            await _notifications.NotifyNewRequestAsync(req, teamName);

            TempData["ApplicantFullName"] = req.FullName;
            TempData["ApplicantEmail"] = req.Email;
            TempData["ApplicantRole"] = req.RequestedRole;
            TempData["ApplicantTeam"] = teamName ?? "Not assigned yet";

            return RedirectToAction(nameof(RegisterRequestSuccess));
        }

        [HttpGet]
        [AllowAnonymous]
        public IActionResult RegisterRequestSuccess()
        {
            var vm = new AccountRequestConfirmationViewModel
            {
                FullName = TempData["ApplicantFullName"]?.ToString() ?? "Applicant",
                Email = TempData["ApplicantEmail"]?.ToString() ?? "corporate email",
                RequestedRole = TempData["ApplicantRole"]?.ToString() ?? "Agent",
                TeamName = TempData["ApplicantTeam"]?.ToString() ?? "Not assigned yet"
            };
            return View(vm);
        }

        private static IEnumerable<SelectListItem> BuildTeamOptions(IReadOnlyList<Team> teams, int? selectedId = null)
        {
            var list = new List<SelectListItem>
            {
                new() { Value = "", Text = "-- No team yet (assigned later) --" }
            };
            list.AddRange(teams.Select(t => new SelectListItem
            {
                Value = t.Id.ToString(),
                Text = t.Name,
                Selected = selectedId.HasValue && selectedId.Value == t.Id
            }));
            return list;
        }

        private static IEnumerable<SelectListItem> BuildRequestedRoleOptions(string? selectedRole = null)
        {
            return new List<SelectListItem>
            {
                new() { Value = Roles.Agent, Text = "Support Employee (Agent) - Work on tickets & triage", Selected = selectedRole == Roles.Agent },
                new() { Value = Roles.Viewer, Text = "Department Observer (Viewer) - Read-only inspection", Selected = selectedRole == Roles.Viewer },
                new() { Value = Roles.Manager, Text = "Operations Lead (Manager) - Team supervision", Selected = selectedRole == Roles.Manager }
            };
        }

        [HttpPost]
        [AllowAnonymous]
        [EnableRateLimiting("login")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Login(LoginViewModel model)
        {
            if (!ModelState.IsValid)
            {
                return View(model);
            }

            var logName = Text.OneLine(model.Username);
            var user = await _users.GetByUsernameAsync(model.Username);
            // Counted per account, not per spelling: SQL Server also matches other forms of a name, such as full-width letters.
            var account = user?.Id.ToString() ?? "unknown:" + model.Username.Trim().ToLowerInvariant();
            var failKey = $"login:failed:{HttpContext.Connection.RemoteIpAddress}:{account}";
            if (_cache.TryGetValue(failKey, out int failures) && failures >= MaxFailedSignIns)
            {
                _logger.LogWarning("Sign-in blocked for {Username} from {Ip}: too many failures.", logName, HttpContext.Connection.RemoteIpAddress);
                ModelState.AddModelError(string.Empty, "Too many failed attempts for this username. Wait 15 minutes, then try again.");
                return View(model);
            }

            if (user == null || !user.CanSignIn)
            {
                _hasher.VerifyHashedPassword(new AppUser(), TimingDummyHash, model.Password ?? string.Empty);
                // Audit trail for brute-force and disabled-account attempts (the username is not echoed to the user).
                _logger.LogWarning("Failed sign-in for {Username} from {Ip}: {Reason}.",
                    logName, HttpContext.Connection.RemoteIpAddress, user == null ? "unknown user" : "inactive account or company");
                _cache.Set(failKey, failures + 1, FailedSignInWindow);
                ModelState.AddModelError(string.Empty, "Invalid username or password.");
                return View(model);
            }

            var verification = _hasher.VerifyHashedPassword(user, user.PasswordHash, model.Password);
            if (verification == PasswordVerificationResult.Failed)
            {
                _logger.LogWarning("Failed sign-in for {Username} from {Ip}: wrong password.",
                    logName, HttpContext.Connection.RemoteIpAddress);
                _cache.Set(failKey, failures + 1, FailedSignInWindow);
                ModelState.AddModelError(string.Empty, "Invalid username or password.");
                return View(model);
            }

            _cache.Remove(failKey);
            await SignInUserAsync(user, model.RememberMe);

            if (user.MustChangePassword)
            {
                return RedirectToAction(nameof(ChangePassword));
            }

            return RedirectToLocal(model.ReturnUrl, user.Role == Roles.Client);
        }

        // Counted per username and address together: guessing is slowed down, and nobody can lock a colleague out from another place.
        private const int MaxFailedSignIns = 10;
        private static readonly TimeSpan FailedSignInWindow = TimeSpan.FromMinutes(15);

        // A real PBKDF2 hash of a random value, computed once; verifying against it costs the same as a real check.
        private static readonly string TimingDummyHash =
            new PasswordHasher<AppUser>().HashPassword(new AppUser(), Guid.NewGuid().ToString("N"));

        private static ClaimsPrincipal BuildPrincipal(AppUser user)
        {
            var claims = new List<Claim>
            {
                new(ClaimTypes.NameIdentifier, user.Id.ToString()),
                new(ClaimTypes.Name, user.Username),
                new(ClaimTypes.Role, user.Role),
                new(AppClaims.FullName, user.FullName),
                new(AppClaims.SecurityStamp, user.SecurityStamp.ToString()),
                new(AppClaims.SessionId, Guid.NewGuid().ToString("N")),
                new(AppClaims.MustChangePassword, user.MustChangePassword ? "true" : "false")
            };

            if (user.TeamId.HasValue)
            {
                claims.Add(new(AppClaims.TeamId, user.TeamId.Value.ToString()));
            }
            if (user.CompanyId.HasValue)
            {
                claims.Add(new(AppClaims.CompanyId, user.CompanyId.Value.ToString()));
            }

            return new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme));
        }

        private async Task SignInUserAsync(AppUser user, bool rememberMe)
        {
            var principal = BuildPrincipal(user);

            var authProps = new AuthenticationProperties
            {
                IsPersistent = rememberMe,
                ExpiresUtc = rememberMe ? DateTimeOffset.UtcNow.AddDays(14) : DateTimeOffset.UtcNow.AddHours(10)
            };

            await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, principal, authProps);
            await _users.RecordLoginAsync(user.Id);

            _logger.LogInformation("User {Username} logged in successfully.", user.Username);
        }

        [HttpGet]
        [Authorize]
        public async Task<IActionResult> Profile()
        {
            var user = await _users.GetAsync(_currentUser.Id);
            if (user == null)
            {
                await HttpContext.SignOutAsync();
                return RedirectToAction(nameof(Login));
            }

            ViewBag.IsAdmin = _currentUser.IsAdmin;
            ViewBag.CanManage = _currentUser.CanManage;
            ViewBag.CanWork = _currentUser.CanWork;
            return View(user);
        }

        [HttpGet]
        [Authorize]
        public async Task<IActionResult> HowToUse(string? role = null)
        {
            if (_currentUser.IsClient) return RedirectToAction("Help", "Portal");

            var user = await _users.GetAsync(_currentUser.Id);
            if (user == null)
            {
                await HttpContext.SignOutAsync();
                return RedirectToAction(nameof(Login));
            }

            // Non-admin users are strictly shown their assigned role guide.
            // System Admins can view any role guide (defaults to Admin).
            string targetRole = (_currentUser.IsAdmin && !string.IsNullOrWhiteSpace(role))
                ? role
                : _currentUser.Role;

            ViewBag.TargetRole = targetRole;
            ViewBag.UserRole = _currentUser.Role;
            ViewBag.IsAdmin = _currentUser.IsAdmin;
            ViewBag.CanManage = _currentUser.CanManage;
            ViewBag.CanWork = _currentUser.CanWork;

            return View(user);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Logout()
        {
            // Deleting the cookie does not stop a copy of it. 14 days is the longest life of a cookie.
            var sessionId = User.FindFirstValue(AppClaims.SessionId);
            if (sessionId != null) await _users.EndSessionAsync(sessionId);
            await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return RedirectToAction(nameof(Login));
        }

        [HttpGet]
        public IActionResult ChangePassword()
        {
            var mustChange = User.FindFirstValue(AppClaims.MustChangePassword) == "true";
            return View(new ChangePasswordViewModel { IsForced = mustChange });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [EnableRateLimiting("password")]
        public async Task<IActionResult> ChangePassword(ChangePasswordViewModel model)
        {
            if (!ModelState.IsValid)
            {
                return View(model);
            }

            var user = await _users.GetAsync(_currentUser.Id);
            if (user == null)
            {
                await HttpContext.SignOutAsync();
                return RedirectToAction(nameof(Login));
            }

            var verify = _hasher.VerifyHashedPassword(user, user.PasswordHash, model.CurrentPassword);
            if (verify == PasswordVerificationResult.Failed)
            {
                ModelState.AddModelError(nameof(model.CurrentPassword), "Current password is incorrect.");
                return View(model);
            }

            if (model.NewPassword == model.CurrentPassword)
            {
                ModelState.AddModelError(nameof(model.NewPassword), "Choose a password that is different from the current one.");
                return View(model);
            }

            var newHash = _hasher.HashPassword(user, model.NewPassword);
            await _users.SetPasswordAsync(user.Id, newHash, mustChange: false);

            // Re-sign in with updated claims (mustChange = false and new security stamp)
            var updatedUser = await _users.GetAsync(user.Id);
            if (updatedUser != null)
            {
                await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, BuildPrincipal(updatedUser));
            }

            TempData["SuccessMessage"] = "Your password has been successfully updated.";
            return RedirectToAction("Index", "Home");
        }

        [HttpGet]
        [AllowAnonymous]
        public IActionResult AccessDenied()
        {
            return View();
        }

        private IActionResult RedirectToLocal(string? returnUrl, bool isClient)
        {
            // Clients can open only the portal, so a return link to a staff page would end in Access Denied.
            if (isClient && returnUrl?.StartsWith("/Portal", StringComparison.OrdinalIgnoreCase) != true)
            {
                return RedirectToAction("Index", "Portal");
            }
            if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl))
            {
                return Redirect(returnUrl);
            }
            // Signed-in users land on the Home page, which links to the Dashboard and Tickets.
            return RedirectToAction("Index", "Home");
        }
    }
}
