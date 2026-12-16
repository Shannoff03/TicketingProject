using System.Data;
using ClientRequestTracker.Models;
using ClientRequestTracker.Models.ViewModels;
using ClientRequestTracker.Repositories;
using ClientRequestTracker.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace ClientRequestTracker.Controllers
{
    public class ClientRequestsController : Controller
    {
        private readonly ITicketRepository _tickets;
        private readonly IUserRepository _users;
        private readonly ITeamRepository _teams;
        private readonly ICompanyRepository _companies;
        private readonly ISlaService _sla;
        private readonly IFileStorage _storage;
        private readonly ICurrentUser _currentUser;
        private readonly ILogger<ClientRequestsController> _logger;

        public ClientRequestsController(
            ITicketRepository tickets,
            IUserRepository users,
            ITeamRepository teams,
            ICompanyRepository companies,
            ISlaService sla,
            IFileStorage storage,
            ICurrentUser currentUser,
            ILogger<ClientRequestsController> logger)
        {
            _tickets = tickets;
            _users = users;
            _teams = teams;
            _companies = companies;
            _sla = sla;
            _storage = storage;
            _currentUser = currentUser;
            _logger = logger;
        }

        // ---------------------------------------------------------------------
        // Legacy redirect for /ClientRequests/Dashboard
        // ---------------------------------------------------------------------
        public IActionResult Dashboard() => RedirectToAction("Index", "Dashboard");

        // ---------------------------------------------------------------------
        // List / Search
        // ---------------------------------------------------------------------
        public async Task<IActionResult> Index([FromQuery] TicketQuery query)
        {
            query.Archived = false;
            var result = await _tickets.SearchAsync(query, _currentUser);
            var counts = await _tickets.GetViewCountsAsync(_currentUser);
            var assignees = await _users.GetAssignableAsync();
            var teams = await _teams.GetAllAsync(activeOnly: true);

            var vm = new TicketListViewModel
            {
                Result = result,
                Query = query,
                Assignees = assignees,
                Teams = teams,
                Companies = await _companies.GetAllAsync(),
                ViewCounts = counts
            };

            return View(vm);
        }

        // ---------------------------------------------------------------------
        // Details
        // ---------------------------------------------------------------------
        public async Task<IActionResult> Details(int id)
        {
            var ticket = await _tickets.GetAsync(id);
            if (ticket == null)
            {
                return NotFound();
            }

            if (!TicketAccess.CanView(_currentUser, ticket))
            {
                return Forbid();
            }

            var canSeeInternal = TicketAccess.CanSeeInternal(_currentUser);
            // Internal remarks follow the same rule as internal comments: Viewers never receive them.
            if (!canSeeInternal) ticket.Remarks = null;
            var comments = await _tickets.GetCommentsAsync(id, includeInternal: canSeeInternal);
            var history = await _tickets.GetHistoryAsync(id);
            var attachments = await _tickets.GetAttachmentsAsync(id);
            var assignees = await _users.GetAssignableAsync();

            var vm = new TicketDetailsViewModel
            {
                Ticket = ticket,
                Comments = comments,
                History = history,
                Attachments = attachments,
                Assignees = assignees,
                CanEdit = TicketAccess.CanEdit(_currentUser, ticket),
                CanManage = _currentUser.CanManage,
                CanComment = TicketAccess.CanComment(_currentUser, ticket),
                CanSeeInternal = canSeeInternal
            };

            return View(vm);
        }

        // ---------------------------------------------------------------------
        // Create
        // ---------------------------------------------------------------------
        [Authorize(Policy = Policies.WorkTickets)]
        [HttpGet]
        public async Task<IActionResult> Create()
        {
            var vm = new TicketFormViewModel
            {
                Priority = TicketPriority.Medium,
                Status = TicketStatus.Open,
                CanAssign = _currentUser.CanManage,
                AssigneeOptions = await BuildAssigneeOptionsAsync(),
                TeamOptions = await BuildTeamOptionsAsync(),
                CompanyOptions = await BuildCompanyOptionsAsync()
            };

            return View(vm);
        }

        [Authorize(Policy = Policies.WorkTickets)]
        [HttpPost]
        [ValidateAntiForgeryToken]
        [RequestSizeLimit(AttachmentOptions.MaxUploadRequestBytes)]
        public async Task<IActionResult> Create(TicketFormViewModel model)
        {
            // The assignee field is shown only to managers; ignore it from anyone else.
            if (!_currentUser.CanManage) model.AssignedToUserId = null;
            AppUser? assignedUser = null;
            if (model.AssignedToUserId.HasValue)
            {
                assignedUser = await GetValidAssigneeAsync(model.AssignedToUserId.Value);
                if (assignedUser == null)
                    ModelState.AddModelError(nameof(model.AssignedToUserId), "Choose an active user who can work tickets.");
            }

            var company = await ResolveClientAsync(model);
            await CheckChoicesAsync(model);

            // Check every file before saving, so a ticket is never created with files silently missing.
            var files = model.Files ?? new List<IFormFile>();
            if (files.Count > TicketFormViewModel.MaxFiles)
                ModelState.AddModelError(string.Empty, $"Attach at most {TicketFormViewModel.MaxFiles} files.");
            foreach (var error in files.Select(_storage.Validate).OfType<string>())
                ModelState.AddModelError(string.Empty, error);

            if (!ModelState.IsValid)
            {
                model.AssigneeOptions = await BuildAssigneeOptionsAsync(model.AssignedToUserId);
                model.TeamOptions = await BuildTeamOptionsAsync(model.TeamId);
                model.CompanyOptions = await BuildCompanyOptionsAsync(model.CompanyId);
                model.CanAssign = _currentUser.CanManage;
                return View(model);
            }

            // Calculate SLA target
            var now = DateTime.Now;
            var slaDue = _sla.CalculateDue(now, model.Priority);

            // Assignee lookup
            string? assigneeName = assignedUser?.FullName;

            var ticket = new ClientRequest
            {
                ClientName = model.ClientName!.Trim(),
                CompanyId = company?.Id,
                Title = model.Title.Trim(),
                RequestType = model.RequestType,
                Priority = model.Priority,
                Status = model.Status,
                Description = model.Description.Trim(),
                Remarks = model.Remarks?.Trim(),
                TargetDate = model.TargetDate,
                SlaDueDate = slaDue,
                AssignedToUserId = model.AssignedToUserId,
                AssignedTo = assigneeName,
                TeamId = model.TeamId,
                CreatedBy = Text.Truncate(_currentUser.FullName, 99),
                CreatedByUserId = _currentUser.Id,
                RequestDate = now
            };

            var newId = await _tickets.CreateAsync(ticket, _currentUser.Id);

            // Process uploaded files if any
            foreach (var file in files) await SaveFileAsync(newId, file);

            TempData["SuccessMessage"] = $"Ticket created successfully! Ref: REQ-{newId:D5}";
            return RedirectToAction(nameof(Details), new { id = newId });
        }

        // ---------------------------------------------------------------------
        // Edit
        // ---------------------------------------------------------------------
        [Authorize(Policy = Policies.WorkTickets)]
        [HttpGet]
        public async Task<IActionResult> Edit(int id)
        {
            var ticket = await _tickets.GetAsync(id);
            if (ticket == null) return NotFound();

            if (!TicketAccess.CanEdit(_currentUser, ticket))
            {
                return Forbid();
            }

            var vm = new TicketFormViewModel
            {
                Id = ticket.Id,
                RequestCode = ticket.RequestCode,
                ClientName = ticket.ClientName,
                CompanyId = ticket.CompanyId,
                CanChangeCompany = _currentUser.CanManage,
                CompanyOptions = await BuildCompanyOptionsAsync(ticket.CompanyId),
                Title = ticket.Title,
                RequestType = ticket.RequestType,
                Priority = ticket.Priority,
                Status = ticket.Status,
                AssignedToUserId = ticket.AssignedToUserId,
                TeamId = ticket.TeamId,
                TargetDate = ticket.TargetDate,
                Description = ticket.Description,
                Remarks = ticket.Remarks,
                CanAssign = _currentUser.CanManage,
                AssigneeOptions = await BuildAssigneeOptionsAsync(ticket.AssignedToUserId),
                TeamOptions = await BuildTeamOptionsAsync(ticket.TeamId)
            };

            return View(vm);
        }

        [Authorize(Policy = Policies.WorkTickets)]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(TicketFormViewModel model)
        {
            var existing = await _tickets.GetAsync(model.Id);
            if (existing == null) return NotFound();

            if (!TicketAccess.CanEdit(_currentUser, existing))
            {
                return Forbid();
            }

            AppUser? editAssignee = null;
            if (_currentUser.CanManage && model.AssignedToUserId.HasValue)
            {
                editAssignee = await GetValidAssigneeAsync(model.AssignedToUserId.Value);
                // Keeping the current assignee is allowed even if they were deactivated later.
                if (editAssignee == null && model.AssignedToUserId != existing.AssignedToUserId)
                    ModelState.AddModelError(nameof(model.AssignedToUserId), "Choose an active user who can work tickets.");
            }

            var company = await ResolveClientAsync(model, existing);
            await CheckChoicesAsync(model, existing);

            if (!ModelState.IsValid)
            {
                model.RequestCode = existing.RequestCode;
                model.CanChangeCompany = _currentUser.CanManage;
                model.CompanyOptions = await BuildCompanyOptionsAsync(model.CompanyId);
                model.AssigneeOptions = await BuildAssigneeOptionsAsync(model.AssignedToUserId);
                model.TeamOptions = await BuildTeamOptionsAsync(model.TeamId);
                model.CanAssign = _currentUser.CanManage;
                return View(model);
            }

            // Assignee check
            string? assigneeName = existing.AssignedTo;
            int? assigneeId = existing.AssignedToUserId;
            if (_currentUser.CanManage)
            {
                assigneeId = model.AssignedToUserId;
                if (!assigneeId.HasValue)
                {
                    assigneeName = null;
                }
                else if (assigneeId != existing.AssignedToUserId)
                {
                    assigneeName = editAssignee?.FullName;
                }
            }

            // SLA recalculation if priority changed
            var slaDue = existing.SlaDueDate;
            if (existing.Priority != model.Priority)
            {
                slaDue = _sla.CalculateDue(existing.RequestDate, model.Priority);
            }

            var updated = new ClientRequest
            {
                Id = existing.Id,
                ClientName = model.ClientName!.Trim(),
                CompanyId = company?.Id,
                CompanyName = company?.Name,
                Title = model.Title.Trim(),
                RequestType = model.RequestType,
                Priority = model.Priority,
                Status = model.Status,
                Description = model.Description.Trim(),
                Remarks = model.Remarks?.Trim(),
                TargetDate = model.TargetDate,
                SlaDueDate = slaDue,
                AssignedToUserId = assigneeId,
                AssignedTo = assigneeName,
                TeamId = _currentUser.CanManage ? model.TeamId : existing.TeamId
            };

            await _tickets.UpdateAsync(updated, existing, _currentUser.Id);

            TempData["SuccessMessage"] = "Ticket updated successfully.";
            return RedirectToAction(nameof(Details), new { id = model.Id });
        }

        // ---------------------------------------------------------------------
        // Quick Actions (Status & Assignment)
        // ---------------------------------------------------------------------
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> UpdateStatus(int id, string status, string? returnUrl = null)
        {
            var ticket = await _tickets.GetAsync(id);
            if (ticket == null) return NotFound();

            if (!TicketAccess.CanEdit(_currentUser, ticket))
            {
                return Forbid();
            }

            if (!TicketStatus.All.Contains(status))
            {
                return BadRequest("Invalid status.");
            }

            await _tickets.ChangeStatusAsync(ticket, status, _currentUser.Id);
            TempData["SuccessMessage"] = $"Status updated to '{status}'.";

            if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl))
            {
                return Redirect(returnUrl);
            }
            return RedirectToAction(nameof(Details), new { id });
        }

        [Authorize(Policy = Policies.ManageTickets)]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Assign(int id, int? assigneeId, string? returnUrl = null)
        {
            var ticket = await _tickets.GetAsync(id);
            if (ticket == null) return NotFound();
            if (ticket.IsArchived)
            {
                TempData["ErrorMessage"] = "This ticket is archived. Restore it before you assign it.";
                return RedirectToAction(nameof(Details), new { id });
            }

            string? name = null;
            if (assigneeId.HasValue)
            {
                // Only active users who can work tickets may be assignees (not Viewers, clients or unknown ids).
                var user = await GetValidAssigneeAsync(assigneeId.Value);
                if (user == null)
                {
                    return BadRequest("Invalid assignee.");
                }
                name = user.FullName;
            }

            await _tickets.AssignAsync(ticket, assigneeId, name, _currentUser.Id);
            TempData["SuccessMessage"] = assigneeId.HasValue
                ? $"Ticket assigned to {name}."
                : "Ticket is now unassigned.";

            if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl))
            {
                return Redirect(returnUrl);
            }
            return RedirectToAction(nameof(Details), new { id });
        }

        // ---------------------------------------------------------------------
        // Comments
        // ---------------------------------------------------------------------
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AddComment(int id, string body, bool isInternal = false)
        {
            var ticket = await _tickets.GetAsync(id);
            if (ticket == null) return NotFound();

            if (!TicketAccess.CanComment(_currentUser, ticket))
            {
                return Forbid();
            }

            if (string.IsNullOrWhiteSpace(body))
            {
                TempData["ErrorMessage"] = "Comment body cannot be empty.";
                return RedirectToAction(nameof(Details), new { id });
            }

            if (body.Length > TicketFormViewModel.MaxTextLength)
            {
                TempData["ErrorMessage"] = $"Keep the comment under {TicketFormViewModel.MaxTextLength:N0} characters, or attach a file.";
                return RedirectToAction(nameof(Details), new { id });
            }

            // Only employees/managers can mark notes as internal
            var internalFlag = isInternal && TicketAccess.CanSeeInternal(_currentUser);

            await _tickets.AddCommentAsync(id, _currentUser.Id, body.Trim(), internalFlag);
            TempData["SuccessMessage"] = "Comment added successfully.";

            return RedirectToAction(nameof(Details), new { id });
        }

        // ---------------------------------------------------------------------
        // Attachments
        // ---------------------------------------------------------------------
        [HttpPost]
        [ValidateAntiForgeryToken]
        [RequestSizeLimit(AttachmentOptions.MaxUploadRequestBytes)]
        public async Task<IActionResult> UploadAttachment(int id, IFormFile file)
        {
            var ticket = await _tickets.GetAsync(id);
            if (ticket == null) return NotFound();

            if (!TicketAccess.CanEdit(_currentUser, ticket))
            {
                return Forbid();
            }

            if (file == null || file.Length == 0)
            {
                TempData["ErrorMessage"] = "Please select a file to upload.";
                return RedirectToAction(nameof(Details), new { id });
            }

            var validation = _storage.Validate(file);
            if (validation != null)
            {
                TempData["ErrorMessage"] = validation;
                return RedirectToAction(nameof(Details), new { id });
            }

            var name = await SaveFileAsync(id, file);
            TempData["SuccessMessage"] = $"File '{name}' uploaded successfully.";
            return RedirectToAction(nameof(Details), new { id });
        }

        [HttpGet]
        public async Task<IActionResult> DownloadAttachment(int id, int attachmentId)
        {
            var ticket = await _tickets.GetAsync(id);
            if (ticket == null) return NotFound();

            if (!TicketAccess.CanView(_currentUser, ticket))
            {
                return Forbid();
            }

            var attachment = await _tickets.GetAttachmentAsync(attachmentId);
            if (attachment == null || attachment.RequestId != id)
            {
                return NotFound();
            }

            var stream = _storage.OpenRead(id, attachment.StoredFileName);
            if (stream == null)
            {
                return NotFound("File not found on storage.");
            }

            return File(stream, AttachmentFile.ContentType(attachment.FileName), attachment.FileName);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteAttachment(int id, int attachmentId)
        {
            var ticket = await _tickets.GetAsync(id);
            if (ticket == null) return NotFound();

            var attachment = await _tickets.GetAttachmentAsync(attachmentId);
            if (attachment == null || attachment.RequestId != id)
            {
                return NotFound();
            }

            // Managers/admins can delete; an uploader can delete only while they may still edit the ticket.
            if (!_currentUser.CanManage &&
                (attachment.UploadedByUserId != _currentUser.Id || !TicketAccess.CanEdit(_currentUser, ticket)))
            {
                return Forbid();
            }

            _storage.Delete(id, attachment.StoredFileName);
            await _tickets.DeleteAttachmentAsync(attachment, _currentUser.Id);

            TempData["SuccessMessage"] = $"Attachment '{attachment.FileName}' was deleted.";
            return RedirectToAction(nameof(Details), new { id });
        }

        // ---------------------------------------------------------------------
        // Archive / Restore
        // ---------------------------------------------------------------------
        [Authorize(Policy = Policies.ManageTickets)]
        public async Task<IActionResult> Archived([FromQuery] TicketQuery query)
        {
            query.Archived = true;
            var result = await _tickets.SearchAsync(query, _currentUser);
            var assignees = await _users.GetAssignableAsync();
            var teams = await _teams.GetAllAsync(activeOnly: true);

            var vm = new TicketListViewModel
            {
                Result = result,
                Query = query,
                Assignees = assignees,
                Teams = teams
            };

            return View(vm);
        }

        [Authorize(Policy = Policies.ManageTickets)]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Archive(int id, string? returnUrl = null)
        {
            var ticket = await _tickets.GetAsync(id);
            if (ticket == null) return NotFound();

            await _tickets.SetArchivedAsync(id, true, _currentUser.Id);
            TempData["SuccessMessage"] = $"Ticket {ticket.RequestCode ?? $"#{id}"} has been archived.";

            if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl))
            {
                return Redirect(returnUrl);
            }
            return RedirectToAction(nameof(Index));
        }

        [Authorize(Policy = Policies.ManageTickets)]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Restore(int id, string? returnUrl = null)
        {
            var ticket = await _tickets.GetAsync(id);
            if (ticket == null) return NotFound();

            await _tickets.SetArchivedAsync(id, false, _currentUser.Id);
            TempData["SuccessMessage"] = $"Ticket {ticket.RequestCode ?? $"#{id}"} restored to active.";

            if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl))
            {
                return Redirect(returnUrl);
            }
            return RedirectToAction(nameof(Archived));
        }

        // ---------------------------------------------------------------------
        // Excel Export
        // ---------------------------------------------------------------------
        /// <summary>Open to all staff. Row scope still applies, so agents export only tickets they can open.</summary>
        [HttpGet]
        public async Task<IActionResult> ExportToExcel([FromQuery] TicketQuery query)
        {
            // Archived tickets and internal remarks follow the same rules as on the pages.
            if (!_currentUser.CanManage) query.Archived = false;
            var rows = await _tickets.GetForExportAsync(query, _currentUser, maxRows: 10000);

            var columns = new List<(string, Func<ClientRequest, string?>)>
            {
                ("Request Code", t => t.RequestCode ?? $"#{t.Id}"),
                ("Client Name", t => t.ClientName),
                ("Subject", t => t.Title),
                ("Type", t => t.RequestType),
                ("Priority", t => t.Priority),
                ("Status", t => t.Status),
                ("Assignee", t => t.DisplayAssignee),
                ("Team", t => t.TeamName),
                ("Request Date", t => t.RequestDate.ToString("yyyy-MM-dd HH:mm")),
                ("Target Date", t => t.TargetDate?.ToString("yyyy-MM-dd")),
                ("SLA Due Date", t => t.SlaDueDate?.ToString("yyyy-MM-dd HH:mm")),
                ("Completion Date", t => t.CompletionDate?.ToString("yyyy-MM-dd HH:mm")),
                ("Description", t => t.Description)
            };
            if (TicketAccess.CanSeeInternal(_currentUser)) columns.Add(("Remarks", t => t.Remarks));
            columns.Add(("Created By", t => t.DisplayCreator));

            return File(TicketExcel.Build("Support Tickets", columns, rows), TicketExcel.ContentType,
                $"FMS_Support_Tickets_{DateTime.Now:yyyyMMdd_HHmmss}.xlsx");
        }

        // ---------------------------------------------------------------------
        // Select List Helpers
        // ---------------------------------------------------------------------
        /// <summary>An assignee must exist, be active and be able to work tickets (not a Viewer or a client).</summary>
        private async Task<AppUser?> GetValidAssigneeAsync(int userId)
        {
            var user = await _users.GetAsync(userId);
            return user != null && user.IsActive && Roles.CanBeAssigned(user.Role) ? user : null;
        }

        private async Task<string> SaveFileAsync(int ticketId, IFormFile file)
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
            return name;
        }

        /// <summary>
        /// The browser can post any value, so check every list choice and the date.
        /// An older ticket may keep a value that is no longer on the list.
        /// </summary>
        private async Task CheckChoicesAsync(TicketFormViewModel model, ClientRequest? existing = null)
        {
            if (!string.IsNullOrEmpty(model.RequestType) && !TicketTypes.All.Contains(model.RequestType) && model.RequestType != existing?.RequestType)
                ModelState.AddModelError(nameof(model.RequestType), "Choose a type from the list.");
            if (!string.IsNullOrEmpty(model.Priority) && !TicketPriority.All.Contains(model.Priority) && model.Priority != existing?.Priority)
                ModelState.AddModelError(nameof(model.Priority), "Choose a priority from the list.");
            if (!TicketStatus.All.Contains(model.Status) && (existing == null || model.Status != existing.Status))
                ModelState.AddModelError(string.Empty, "Choose a status from the list.");
            if (model.TargetDate is { Year: < 2000 or > 2100 } && model.TargetDate != existing?.TargetDate)
                ModelState.AddModelError(nameof(model.TargetDate), "Enter a target date between 2000 and 2100.");
            if (model.TeamId.HasValue && model.TeamId != existing?.TeamId && await _teams.GetAsync(model.TeamId.Value) == null)
                ModelState.AddModelError(string.Empty, "Choose a team from the list.");
        }

        /// <summary>
        /// Works out which client a ticket belongs to and adds model errors when the choice is not valid.
        /// A chosen company supplies the client name; without one, the typed name is used and no client sees the ticket.
        /// </summary>
        private async Task<Company?> ResolveClientAsync(TicketFormViewModel model, ClientRequest? existing = null)
        {
            if (existing != null && !_currentUser.CanManage)
            {
                model.CompanyId = existing.CompanyId;
            }

            if (model.CompanyId.HasValue)
            {
                var company = await _companies.GetAsync(model.CompanyId.Value);
                // Keeping the current company is allowed even if it was deactivated later.
                if (company == null || (!company.IsActive && company.Id != existing?.CompanyId))
                {
                    ModelState.AddModelError(nameof(model.CompanyId), "Choose an active company from the list.");
                    return null;
                }
                ModelState.Remove(nameof(model.ClientName));
                model.ClientName = company.Name;
                return company;
            }

            if (existing?.RaisedByClient == true)
                ModelState.AddModelError(nameof(model.CompanyId), "A client raised this ticket, so it must stay linked to a company.");
            if (string.IsNullOrWhiteSpace(model.ClientName))
                ModelState.AddModelError(nameof(model.ClientName), "Choose a company, or type the client name.");
            return null;
        }

        private async Task<IEnumerable<SelectListItem>> BuildCompanyOptionsAsync(int? selectedId = null)
        {
            var list = new List<SelectListItem> { new() { Value = "", Text = "-- Not registered (type the name) --" } };
            list.AddRange((await _companies.GetAllAsync())
                .Where(c => c.IsActive || c.Id == selectedId)
                .Select(c => new SelectListItem(c.Name + (c.IsActive ? "" : " (inactive)"), c.Id.ToString(), c.Id == selectedId)));
            return list;
        }

        private async Task<IEnumerable<SelectListItem>> BuildAssigneeOptionsAsync(int? selectedId = null)
        {
            var assignees = await _users.GetAssignableAsync();
            var list = new List<SelectListItem>
            {
                new() { Value = "", Text = "-- Unassigned --" }
            };
            list.AddRange(assignees.Select(u => new SelectListItem
            {
                Value = u.Id.ToString(),
                Text = $"{u.FullName} ({u.Role})" + (string.IsNullOrEmpty(u.TeamName) ? "" : $" - {u.TeamName}"),
                Selected = selectedId.HasValue && selectedId.Value == u.Id
            }));
            return list;
        }

        private async Task<IEnumerable<SelectListItem>> BuildTeamOptionsAsync(int? selectedId = null)
        {
            var teams = await _teams.GetAllAsync(activeOnly: true);
            var list = new List<SelectListItem>
            {
                new() { Value = "", Text = "-- No Team / General --" }
            };
            list.AddRange(teams.Select(t => new SelectListItem
            {
                Value = t.Id.ToString(),
                Text = t.Name,
                Selected = selectedId.HasValue && selectedId.Value == t.Id
            }));
            return list;
        }
    }
}