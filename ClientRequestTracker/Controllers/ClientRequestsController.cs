using System.Data;
using ClientRequestTracker.Models;
using ClientRequestTracker.Models.ViewModels;
using ClientRequestTracker.Repositories;
using ClientRequestTracker.Services;
using ClosedXML.Excel;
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
        private readonly ISlaService _sla;
        private readonly IFileStorage _storage;
        private readonly ICurrentUser _currentUser;
        private readonly ILogger<ClientRequestsController> _logger;

        public ClientRequestsController(
            ITicketRepository tickets,
            IUserRepository users,
            ITeamRepository teams,
            ISlaService sla,
            IFileStorage storage,
            ICurrentUser currentUser,
            ILogger<ClientRequestsController> logger)
        {
            _tickets = tickets;
            _users = users;
            _teams = teams;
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
                TeamOptions = await BuildTeamOptionsAsync()
            };

            return View(vm);
        }

        [Authorize(Policy = Policies.WorkTickets)]
        [HttpPost]
        [ValidateAntiForgeryToken]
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

            if (!ModelState.IsValid)
            {
                model.AssigneeOptions = await BuildAssigneeOptionsAsync(model.AssignedToUserId);
                model.TeamOptions = await BuildTeamOptionsAsync(model.TeamId);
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
                ClientName = model.ClientName.Trim(),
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
                CreatedBy = _currentUser.FullName,
                CreatedByUserId = _currentUser.Id,
                RequestDate = now
            };

            var newId = await _tickets.CreateAsync(ticket, _currentUser.Id);

            // Process uploaded files if any
            if (model.Files != null && model.Files.Count > 0)
            {
                foreach (var file in model.Files)
                {
                    var error = _storage.Validate(file);
                    if (error != null) continue;

                    var storedName = await _storage.SaveAsync(newId, file);
                    await _tickets.AddAttachmentAsync(new RequestAttachment
                    {
                        RequestId = newId,
                        FileName = Path.GetFileName(file.FileName),
                        StoredFileName = storedName,
                        ContentType = file.ContentType ?? "application/octet-stream",
                        SizeBytes = file.Length,
                        UploadedByUserId = _currentUser.Id
                    });
                }
            }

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

            if (!ModelState.IsValid)
            {
                model.RequestCode = existing.RequestCode;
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
                ClientName = model.ClientName.Trim(),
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

            string? name = null;
            if (assigneeId.HasValue)
            {
                // Only active users who can work tickets may be assignees (not Viewers, not unknown ids).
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

            var storedName = await _storage.SaveAsync(id, file);
            await _tickets.AddAttachmentAsync(new RequestAttachment
            {
                RequestId = id,
                FileName = Path.GetFileName(file.FileName),
                StoredFileName = storedName,
                ContentType = file.ContentType ?? "application/octet-stream",
                SizeBytes = file.Length,
                UploadedByUserId = _currentUser.Id
            });

            TempData["SuccessMessage"] = $"File '{file.FileName}' uploaded successfully.";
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

            return File(stream, attachment.ContentType, attachment.FileName);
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
        [Authorize(Policy = Policies.ManageTickets)]
        public async Task<IActionResult> ExportToExcel([FromQuery] TicketQuery query)
        {
            // Fetch filtered tickets (up to 10,000 rows safely)
            var rows = await _tickets.GetForExportAsync(query, _currentUser, maxRows: 10000);

            using var workbook = new XLWorkbook();
            var ws = workbook.Worksheets.Add("Support Tickets");

            // Brand header styling
            string[] headers =
            {
                "Request Code", "Client Name", "Subject", "Type", "Priority", "Status",
                "Assignee", "Team", "Request Date", "Target Date", "SLA Due Date", "Completion Date",
                "Description", "Remarks", "Created By"
            };

            for (int col = 0; col < headers.Length; col++)
            {
                var cell = ws.Cell(1, col + 1);
                cell.Value = headers[col];
                cell.Style.Font.Bold = true;
                cell.Style.Fill.BackgroundColor = XLColor.FromArgb(0x40, 0x90, 0x9B); // FMS Tech Teal
                cell.Style.Font.FontColor = XLColor.White;
            }

            int r = 2;
            foreach (var item in rows)
            {
                ws.Cell(r, 1).Value = item.RequestCode ?? $"REQ-{item.Id:D5}";
                ws.Cell(r, 2).Value = item.ClientName;
                ws.Cell(r, 3).Value = item.Title;
                ws.Cell(r, 4).Value = item.RequestType;
                ws.Cell(r, 5).Value = item.Priority;
                ws.Cell(r, 6).Value = item.Status;
                ws.Cell(r, 7).Value = item.DisplayAssignee;
                ws.Cell(r, 8).Value = item.TeamName ?? string.Empty;
                ws.Cell(r, 9).Value = item.RequestDate.ToString("yyyy-MM-dd HH:mm");
                ws.Cell(r, 10).Value = item.TargetDate?.ToString("yyyy-MM-dd") ?? string.Empty;
                ws.Cell(r, 11).Value = item.SlaDueDate?.ToString("yyyy-MM-dd HH:mm") ?? string.Empty;
                ws.Cell(r, 12).Value = item.CompletionDate?.ToString("yyyy-MM-dd HH:mm") ?? string.Empty;
                ws.Cell(r, 13).Value = item.Description;
                ws.Cell(r, 14).Value = item.Remarks ?? string.Empty;
                ws.Cell(r, 15).Value = item.DisplayCreator;
                r++;
            }

            ws.Columns().AdjustToContents(1, 40);

            using var ms = new MemoryStream();
            workbook.SaveAs(ms);
            var fileName = $"FMS_Support_Tickets_{DateTime.Now:yyyyMMdd_HHmmss}.xlsx";
            return File(ms.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", fileName);
        }

        // ---------------------------------------------------------------------
        // Select List Helpers
        // ---------------------------------------------------------------------
        /// <summary>An assignee must exist, be active and be able to work tickets (not a Viewer).</summary>
        private async Task<AppUser?> GetValidAssigneeAsync(int userId)
        {
            var user = await _users.GetAsync(userId);
            return user != null && user.IsActive && user.Role != Roles.Viewer ? user : null;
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