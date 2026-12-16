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
    /// <summary>Client companies, and linking of older tickets to them.</summary>
    [Authorize(Policy = Policies.AdminOnly)]
    public class CompaniesController : Controller
    {
        private readonly ICompanyRepository _companies;
        private readonly IUserRepository _users;
        private readonly ICurrentUser _currentUser;
        private readonly ILogger<CompaniesController> _logger;

        public CompaniesController(ICompanyRepository companies, IUserRepository users, ICurrentUser currentUser, ILogger<CompaniesController> logger)
        {
            _companies = companies;
            _users = users;
            _currentUser = currentUser;
            _logger = logger;
        }

        [HttpGet]
        public async Task<IActionResult> Index() => View(new CompaniesViewModel
        {
            Companies = await _companies.GetAllAsync(),
            Unlinked = await _companies.GetUnlinkedNamesAsync()
        });

        [HttpGet]
        public IActionResult Create() => View("Form", new CompanyFormViewModel());

        [HttpGet]
        public async Task<IActionResult> Edit(int id)
        {
            var company = await _companies.GetAsync(id);
            if (company == null) return NotFound();
            return View("Form", new CompanyFormViewModel { Id = company.Id, Name = company.Name, IsActive = company.IsActive });
        }

        [HttpPost]
        public Task<IActionResult> Create(CompanyFormViewModel model)
        {
            model.Id = 0;
            return SaveAsync(model);
        }

        [HttpPost]
        public async Task<IActionResult> Edit(CompanyFormViewModel model)
        {
            if (await _companies.GetAsync(model.Id) == null) return NotFound();
            return await SaveAsync(model);
        }

        private async Task<IActionResult> SaveAsync(CompanyFormViewModel model)
        {
            if (ModelState.IsValid && await _companies.NameExistsAsync(model.Name, model.Id))
                ModelState.AddModelError(nameof(model.Name), "A company with this name already exists.");
            if (!ModelState.IsValid) return View("Form", model);

            var company = new Company { Id = model.Id, Name = model.Name.Trim(), IsActive = model.IsActive };
            try
            {
                if (model.Id == 0) company.Id = await _companies.CreateAsync(company);
                else await _companies.UpdateAsync(company);
            }
            catch (SqlException e) when (e.IsDuplicateKey())
            {
                ModelState.AddModelError(nameof(model.Name), "A company with this name already exists.");
                return View("Form", model);
            }

            _logger.LogInformation("{Actor} saved company {Company} (Id: {Id}, Active: {Active})",
                _currentUser.Username, company.Name, company.Id, company.IsActive);
            TempData["SuccessMessage"] = $"Company '{company.Name}' saved.";
            return RedirectToAction(nameof(Index));
        }

        [HttpGet]
        public async Task<IActionResult> AddUser(int id)
        {
            var company = await _companies.GetAsync(id);
            if (company == null) return NotFound();
            if (!company.IsActive)
            {
                TempData["ErrorMessage"] = "Activate the company before you add users.";
                return RedirectToAction(nameof(Index));
            }
            var accounts = (await _users.GetAllAsync(sortBy: "name_asc"))
                .Where(u => u.Role is Roles.Agent or Roles.Viewer || (u.Role == Roles.Client && u.CompanyId != id))
                .ToList();
            return View(new CompanyAddUserViewModel { Company = company, Accounts = accounts });
        }

        [HttpPost]
        public async Task<IActionResult> AddUser(int id, int userId)
        {
            var company = await _companies.GetAsync(id);
            if (company == null) return NotFound();
            var user = await _users.GetAsync(userId);
            // Admins and managers must be given a lower role first, so that access is never lost by a wrong pick here.
            if (!company.IsActive || user == null || user.Role is Roles.Admin or Roles.Manager)
            {
                TempData["ErrorMessage"] = "Choose an account from the list and an active company.";
                return RedirectToAction(nameof(AddUser), new { id });
            }

            var freed = await _companies.AddExistingUserAsync(userId, company, _currentUser.Id);
            if (freed == null)
            {
                TempData["ErrorMessage"] = "This account can no longer be added. Check its role.";
                return RedirectToAction(nameof(AddUser), new { id });
            }

            _logger.LogInformation("{Actor} moved user {Username} (was {Role}) to company {Company}; {Count} tickets unassigned",
                _currentUser.Username, user.Username, user.Role, company.Name, freed);
            TempData["SuccessMessage"] = $"'{user.FullName}' was added to {company.Name}."
                + (freed > 0 ? $" {freed} open ticket(s) are now unassigned." : "");
            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        public async Task<IActionResult> Link(string clientName, int companyId)
        {
            var company = await _companies.GetAsync(companyId);
            if (company == null || !company.IsActive || string.IsNullOrWhiteSpace(clientName))
            {
                TempData["ErrorMessage"] = "Choose an active company to link to.";
                return RedirectToAction(nameof(Index));
            }

            var count = await _companies.LinkClientNameAsync(clientName, company, _currentUser.Id);
            _logger.LogInformation("{Actor} linked {Count} tickets named {ClientName} to company {Company}",
                _currentUser.Username, count, clientName, company.Name);
            TempData["SuccessMessage"] = $"{count} ticket(s) named '{clientName}' linked to {company.Name}.";
            return RedirectToAction(nameof(Index));
        }
    }
}
