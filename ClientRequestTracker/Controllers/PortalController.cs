using ClientRequestTracker.Models;
using ClientRequestTracker.Models.ViewModels;
using ClientRequestTracker.Repositories;
using ClientRequestTracker.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace ClientRequestTracker.Controllers
{
    /// <summary>
    /// Everything a client can do. Kept apart from the staff pages so that staff-only data
    /// (internal notes, remarks, history, staff lists) is never loaded here. Tickets are always read through
    /// <see cref="ITicketRepository.GetScopedAsync"/>; a ticket of another company looks like one that does not exist.
    /// </summary>
    [Authorize(Policy = Policies.ClientPortal)]
    public class PortalController : Controller
    {
        private const int MaxReplyLength = 8000;

        private readonly ITicketRepository _tickets;
        private readonly ICompanyRepository _companies;
        private readonly ISlaService _sla;
        private readonly IFileStorage _storage;
        private readonly ICurrentUser _currentUser;

        public PortalController(ITicketRepository tickets, ICompanyRepository companies, ISlaService sla,
            IFileStorage storage, ICurrentUser currentUser)
        {
            _tickets = tickets;
            _companies = companies;
            _sla = sla;
            _storage = storage;
            _currentUser = currentUser;
        }

        [HttpGet]
        public async Task<IActionResult> Index(string? view = null, string? search = null, int page = 1)
        {
            // Built by hand: the other filters on TicketQuery are for staff.
            var query = new TicketQuery
            {
                View = view?.ToLowerInvariant() is "waiting" or "closed" or "all" ? view.ToLowerInvariant() : "active",
                Search = search,
                Page = page
            };
            var company = await GetCompanyAsync();
            return View(new PortalListViewModel
            {
                CompanyName = company?.Name ?? string.Empty,
                Result = await _tickets.SearchAsync(query, _currentUser),
                Query = query,
                ViewCounts = await _tickets.GetViewCountsAsync(_currentUser)
            });
        }

        [HttpGet]
        public IActionResult Help() => View();

        [HttpGet]
        public IActionResult Create() => View(new PortalTicketFormViewModel());

        [HttpPost]
        [EnableRateLimiting("portal")]
        [RequestSizeLimit(AttachmentOptions.MaxUploadRequestBytes)]
        public async Task<IActionResult> Create(PortalTicketFormViewModel model)
        {
            if (!string.IsNullOrEmpty(model.RequestType) && !TicketTypes.All.Contains(model.RequestType))
                ModelState.AddModelError(nameof(model.RequestType), "Choose a type from the list.");
            if (!TicketPriority.All.Contains(model.Priority))
                ModelState.AddModelError(nameof(model.Priority), "Choose a priority from the list.");

            // Check every file before saving, so the client never gets a ticket with files silently missing.
            var files = model.Files ?? new List<IFormFile>();
            if (files.Count > PortalTicketFormViewModel.MaxFiles)
                ModelState.AddModelError(nameof(model.Files), $"Attach at most {PortalTicketFormViewModel.MaxFiles} files.");
            foreach (var error in files.Select(_storage.Validate).OfType<string>())
                ModelState.AddModelError(nameof(model.Files), error);

            if (!ModelState.IsValid) return View(model);

            var company = await GetCompanyAsync();
            if (company == null) return Forbid();

            var now = DateTime.Now;
            var id = await _tickets.CreateAsync(new ClientRequest
            {
                ClientName = company.Name,
                CompanyId = company.Id,
                Title = model.Title.Trim(),
                RequestType = model.RequestType,
                Priority = model.Priority,
                Status = TicketStatus.Open,
                Description = model.Description.Trim(),
                SlaDueDate = _sla.CalculateDue(now, model.Priority),
                CreatedBy = Text.Truncate(_currentUser.FullName, 99),
                RequestDate = now
            }, _currentUser.Id);

            foreach (var file in files) await SaveFileAsync(id, file);

            // The database generates the code, so read it back instead of guessing its format.
            var code = (await _tickets.GetScopedAsync(id, _currentUser))?.RequestCode ?? $"#{id}";
            TempData["SuccessMessage"] = $"Ticket {code} was sent to our support team.";
            return RedirectToAction(nameof(Details), new { id });
        }

        [HttpGet]
        public async Task<IActionResult> Details(int id)
        {
            var ticket = await _tickets.GetScopedAsync(id, _currentUser);
            if (ticket == null) return NotFound();

            return View(new PortalDetailsViewModel
            {
                Ticket = ticket,
                Comments = await _tickets.GetCommentsAsync(id, includeInternal: false),
                Attachments = await _tickets.GetAttachmentsAsync(id)
            });
        }

        /// <summary>All tickets of the client's company, with only the fields that the portal pages show.</summary>
        [HttpGet]
        [EnableRateLimiting("portal")]
        public async Task<IActionResult> Export()
        {
            var rows = await _tickets.GetForExportAsync(new TicketQuery { View = "all" }, _currentUser, maxRows: 10000);
            var columns = new List<(string, Func<ClientRequest, string?>)>
            {
                ("Ticket", t => t.RequestCode ?? $"#{t.Id}"),
                ("Title", t => t.Title),
                ("Type", t => t.RequestType),
                ("Priority", t => t.Priority),
                ("Status", t => t.Status),
                ("Raised By", t => t.RaisedByClient ? t.DisplayCreator : "FMS Tech Support"),
                ("Raised On", t => t.RequestDate.ToString("yyyy-MM-dd HH:mm")),
                ("Completed On", t => t.Status == TicketStatus.Completed ? t.CompletionDate?.ToString("yyyy-MM-dd") : null),
                ("Description", t => t.Description)
            };
            return File(TicketExcel.Build("My Tickets", columns, rows), TicketExcel.ContentType,
                $"My_Tickets_{DateTime.Now:yyyyMMdd_HHmmss}.xlsx");
        }

        [HttpPost]
        [EnableRateLimiting("portal")]
        public async Task<IActionResult> Reply(int id, string? body)
        {
            var ticket = await _tickets.GetScopedAsync(id, _currentUser);
            if (ticket == null) return NotFound();

            if (ticket.IsClosed)
                TempData["ErrorMessage"] = "This ticket is closed. Raise a new ticket if you need more help.";
            else if (string.IsNullOrWhiteSpace(body))
                TempData["ErrorMessage"] = "Write a reply first.";
            else if (body.Length > MaxReplyLength)
                TempData["ErrorMessage"] = $"Keep the reply under {MaxReplyLength} characters, or attach a file.";
            else
            {
                await _tickets.AddClientReplyAsync(id, _currentUser.Id, body.Trim());
                TempData["SuccessMessage"] = "Reply sent.";
            }
            return RedirectToAction(nameof(Details), new { id });
        }

        [HttpPost]
        [EnableRateLimiting("portal")]
        [RequestSizeLimit(AttachmentOptions.MaxUploadRequestBytes)]
        public async Task<IActionResult> Upload(int id, IFormFile? file)
        {
            var ticket = await _tickets.GetScopedAsync(id, _currentUser);
            if (ticket == null) return NotFound();

            var error = ticket.IsClosed ? "This ticket is closed. Raise a new ticket if you need more help."
                : file == null ? "Choose a file to upload."
                : _storage.Validate(file);
            if (error != null)
            {
                TempData["ErrorMessage"] = error;
            }
            else
            {
                await SaveFileAsync(id, file!);
                TempData["SuccessMessage"] = "File uploaded.";
            }
            return RedirectToAction(nameof(Details), new { id });
        }

        [HttpGet]
        public async Task<IActionResult> Download(int id, int attachmentId)
        {
            if (await _tickets.GetScopedAsync(id, _currentUser) == null) return NotFound();

            var attachment = await _tickets.GetAttachmentAsync(attachmentId);
            if (attachment == null || attachment.RequestId != id) return NotFound();

            var stream = _storage.OpenRead(id, attachment.StoredFileName);
            return stream == null ? NotFound() : File(stream, AttachmentFile.ContentType(attachment.FileName), attachment.FileName);
        }

        private async Task<Company?> GetCompanyAsync() =>
            _currentUser.CompanyId.HasValue ? await _companies.GetAsync(_currentUser.CompanyId.Value) : null;

        private async Task SaveFileAsync(int ticketId, IFormFile file)
        {
            var name = AttachmentFile.Name(file.FileName);
            var stored = await _storage.SaveAsync(ticketId, file);
            await _tickets.AddAttachmentAsync(new RequestAttachment
            {
                RequestId = ticketId,
                FileName = name,
                StoredFileName = stored,
                ContentType = AttachmentFile.ContentType(name),
                SizeBytes = file.Length,
                UploadedByUserId = _currentUser.Id
            });
        }
    }
}
