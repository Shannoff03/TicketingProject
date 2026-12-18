# CLAUDE.md

FMS Tech Client Request & Support Ticket Tracker. ASP.NET Core 10.0 MVC, Dapper, Microsoft SQL Server. No Entity Framework.

## Commands

Run from `ClientRequestTracker/`:

```powershell
dotnet build
dotnet run --launch-profile https   # https://localhost:7159
dotnet run --launch-profile http    # http://localhost:5237
dotnet publish -c Release
```

There is no .NET test project. Black-box HTTP suites are in `tests/` (see `tests/README.md`).

## Layout

- `ClientRequestTracker.slnx`: solution, one project (`ClientRequestTracker/ClientRequestTracker.csproj`).
- `Program.cs`: DI registration, cookie auth, authorization policies, rate limiter, security headers, pipeline.
- `Controllers/`: Account, ClientRequests (tickets), Dashboard, Users, Teams, Companies, Portal (clients), Error, Home.
- `Repositories/`: Dapper data access (Ticket, Dashboard, User/Team, AccountRequest).
- `Services/`: `CurrentUser` (user context and row-level rules), `SlaService`, `FileStorageService` (`LocalFileStorage`), `AccountRequestNotificationService`.
- `Data/Db.cs`: `SqlConnectionFactory` and `DbInitializer`.
- `Database/Schema.sql`: embedded resource, run at startup by `DbInitializer` when its hash is not yet in `dbo.AppMigrations`.
- `Infrastructure/Filters.cs`: `ForcePasswordChangeFilter` (global).
- `Models/Constants.cs`: roles, statuses, priorities, SLA states, policy names.
- `_from-old-copy/`: older copy of Views and wwwroot. Reference only, not built.

## Conventions and invariants

- `Schema.sql` must stay idempotent and non-destructive. Guard every change with existence checks. Never drop or alter existing data.
- Row-level security: Agents see only tickets assigned to or created by them. Clients see only their company's tickets. The rule lives in `TicketAccess` (`CanView` and its SQL twin `SqlScope`); change both together.
- Authorization: the fallback policy requires a **staff** role, so a new page is closed to clients by default. Use `Policies.AdminOnly`, `Policies.ManageTickets` and `Policies.WorkTickets`. Viewer is read-only.
- Managers may manage only Agent/Viewer accounts in their own team.
- Antiforgery validation is global (`AutoValidateAntiforgeryTokenAttribute`). Forms must include the token.
- Use parameterized Dapper queries only. No string-built SQL from user input.
- Attachments are stored under `App_Data/attachments` (outside `wwwroot`) and streamed through authenticated controllers.
- SLA hours and attachment limits live in `appsettings.json` (`Sla`, `Attachments`).
- Passwords use `PasswordHasher<AppUser>` (PBKDF2).

## Client portal (`/Portal`)

- `Roles.Client` is an external user. `Users.CompanyId` (table `dbo.Companies`) identifies them; they have no team or manager. Only Admins manage client accounts and companies.
- `PortalController` is the only controller for clients (`Policies.ClientPortal`). Load tickets there with `GetScopedAsync`, never `GetAsync`. Do not load history, remarks, internal comments or staff lists in it.
- `ClientRequests.CompanyId` decides which client sees a ticket. NULL means staff only. `ClientName` keeps the original text; queries show `COALESCE(company name, ClientName)`.
- Admins link older tickets by client name on `/Companies`. On edit, only Admin and Manager can change a ticket's company.
- Attachments have no internal flag: a client sees every file on a linked ticket. Internal comments are hidden.
- Export is open to every role: staff through `ClientRequests/ExportToExcel`, clients through `Portal/Export`. Row scope applies. Remarks are left out for Viewers and clients, and only Admin and Manager can export archived tickets.
- A client reply does not set `FirstResponseDate`. It moves `Waiting for Client` to `In Progress`.
- Archived tickets are not shown in the portal. Closed tickets accept no client replies or files.
- `/Companies/AddUser` moves an existing Agent, Viewer or Client account to a company (`AddExistingUserAsync`). That is the only way from staff to client. A client can never become staff.
- `Users.ClientSince` is set on that move. Tickets and comments from before it still count as staff work (`CreatedByRole`, `UserRole`).
- Text from clients (file names included) must never go inside an inline script or event handler. HTML encoding does not protect it there.
- No email is sent. Clients must sign in to see replies.
- A build older than this feature must not share a database that has Client accounts: it treats an unknown role as allowed to see all tickets.

## Feature permissions

- `dbo.UserPermissions (UserId, Permission)` grants a feature on top of the role. Admins hold every permission implicitly.
- Names live in `Models/Constants.cs` (`Permissions`). Each one gets a policy in `Program.cs` built on `PermissionRequirement`; `PermissionHandler` checks Admin role, then `IPermissionRepository`.
- `PermissionRepository` caches a user's grants for 60 seconds. `GrantAsync`/`RevokeAsync` clear the cache; direct SQL edits apply within 60 seconds.
- No admin UI yet. Grant with SQL, see the comment above `dbo.UserPermissions` in `Schema.sql`.

## SLA Generator (`/SlaGenerator`)

- Ported from the FMS SLA Generator v2 project. Policy `Policies.SlaGenerator` (Admin, or permission `SlaGenerator`).
- All form logic and .docx filling run in the browser: `wwwroot/js/sla-generator.js` (form), `wwwroot/js/sla-fill.js` (fill engine, from `fill.js`, plus `clean()`, which drops characters Word refuses), `wwwroot/lib/jszip/jszip.min.js` (JSZip 3.10.2).
- The Word template is the embedded resource `Resources/SlaGenerator/SlaTemplate.docx` (copy of `tagged.docx`), served only by `SlaGeneratorController.Template`. Keep it out of `wwwroot` so unauthorized users cannot download it.
- To update the template, regenerate `tagged.docx` in the SLA Generator project and copy it over `SlaTemplate.docx`.
- The form is five steps (Client, Contacts, What's covered, Service terms, Review) with a live preview. FMS Tech team details live in a side drawer. Every template key is registered once in the `F` registry at the top of `sla-generator.js`; keep data keys unchanged so saved client .json files and browser drafts (`fmsSla.draft.v1`, `fmsSla.team.v1`) still load.
- The preview is the real document: `buildDocx()` fills the template exactly as the download does, and `wwwroot/lib/docx-preview/docx-preview.min.js` (docx-preview 0.4.1, Apache-2.0) draws it. Text matches the download; line and page breaks can differ from Word. The `@font-face` aliases in `sla-generator.css` map Myriad Pro to Segoe UI, as Word does when Myriad Pro is not installed.
- Field linking: for the preview only, `buildDocx(true)` wraps each `{{tag}}` in private-use characters (U+E000 to U+E002) before filling; `tagFields()` turns them into `span.sla-f[data-tag]` and strips every marker before display. `tagsFor()` maps a form key to the tags it fills (for example `cmain_name` also fills `client_contact_name`). Add new derived tags there, or focusing that field will not find it in the preview.
- Index (page 2): the old "Contents" title and table are gone. After the cover there is a Word TOC field (`TOC \o "1-3" \h \z \u`) titled "Index", and Document Control has `pageBreakBefore`. Cached entries link to `_TocSLA##` bookmarks on each Heading1/Heading3, with page numbers measured in Word for the dummy client. `settings.xml` has `updateFields`, so Word asks to refresh the numbers when the file opens. The TOC1/TOC3 styles use Myriad Pro with a dotted right tab; the preview draws the dots with CSS. The cover's text-box anchor paragraph is Body Text, not Heading1, so it stays out of the index. Built with `add_index.py` (copy in `Downloads\SLA Generator page backup 2026-12-10`). If headings change, rebuild the index and re-measure page numbers.
- Fonts and alignment (2026-12-18): theme fonts are Calibri (body) and Calibri Light (headings). Every run in the document, header and footer points at a theme font: headings font in Heading1-9/Title paragraphs, body font elsewhere (the complex-script slot names the font, because some cover runs are `w:rtl`). Body paragraphs and bullets outside tables are justified; table cells, headings, TOC entries, the cover text boxes, header and footer keep their alignment. Bullet glyph fonts in `numbering.xml` are unchanged. Bold in body paragraphs outside tables is kept only as a lead-in label at the start of a paragraph (for example `Start:` in SLA Clock Rules); the script removes bold from any later run. Tables keep bold in header rows, the first label column and priority cells. Applied with `restyle_sla.py` (copy and the pre-change template in `Downloads\SLA template restyle backup 2026-12-18`); rerun it if `SlaTemplate.docx` is regenerated from `tagged.docx`. The script leaves `{{#...}}`/`{{/...}}` marker paragraphs untouched, and `sla-fill.js` (`markPara`) finds the credits markers by text, not by exact XML, so a formatting pass cannot bring the Service Credits section back. Index page numbers were re-checked after the change and still match.
- Coverage (sections 2.2 and 4): a switched-off software component or support service is left out of the document; `sla-fill.js` (`coverageTable`) removes its row and then the Yes/No column ("Covered", "Included"), giving that width to Details / Description so the table keeps 9753 dxa. Services renumber 1..n in template order. The old opt-in `remove_unused_rows` is gone (saved files that still carry it are harmless). The form keeps at least one item on per group. The fill also drops the "Mark each line as included..." sentence and titles the Document Control list "Distribution List – Client and FMS Tech" (the regex allows the preview's U+E003 paragraph marker). These run after wording edits, so paragraph indexes are unaffected. Template tags `svc*` and `sw_cov*` stay in the template as row anchors.
- Standard P1 update interval is "Every hour" (was "Every 4 hours" until 2026-12-18). `setData` moves data that used the old standard terms in full to the new value; customised terms are kept.
- Preview: in the larger view, − / % / + set the zoom (30% to 300%, `setPaperZoom`); clicking the % fits to width again, and each larger view opens fitted. The "N still TBC" badge is a button: each click scrolls to the next TBC (`nextTbc`) and names its field. Page-header repeats of a TBC are highlighted but not counted.
- 7.3 Performance Targets (KPIs) is removed from the template (heading, table, spacer); no form fields used it.
- Escalation (old section 10, with 10.1 client contacts) is removed from the template, along with the Purpose bullet about an escalation path. Sections 11-16 are now 10-15. Sections after the (always removed) Service Credits block use literal numbers 16-19 instead of the `{{s18}}`-`{{s21}}` tags, and the Contents right column is literal text instead of `{{toc_r*}}`. `sla-fill.js` still derives `s*`, `toc_r*` and `esc_*`, but the template no longer uses them. The form no longer has `ce1-3_*` (client escalation contacts) or `head_*` (head of software). The template URL carries `?v=<hash>` (`SlaGeneratorController.TemplateVersion`) so browsers never reuse an old template.
- Release window (12.3): no fixed day or time. The template says releases happen in a window agreed per release, after the client approves and then FMS Tech confirms. The `rel_day`/`rel_start`/`rel_end` fields and tags are gone. The paragraph count did not change, so saved wording edits keep their paragraph indexes. The template is served `no-cache`, so browsers pick up template updates at once.
- Service credits are removed from the form. `toDocData()` always sends `include_credits = false`, so `sla-fill.js` drops the template's `{{#credits}}` section and renumbers sections 18 to 21 as 17 to 20. The template and `sla-fill.js` still contain the credits code, unchanged.
- Edit wording: per-client text changes live in `D.wording` as `{ paragraphIndex: { from, to } }`, saved in drafts and client .json files. The index counts every `w:p` in the template's `document.xml`. `prepareDocument()` rewrites a paragraph only if its template text still equals `from`; otherwise the change is listed as "not applied" on the Review step. `to` keeps `{{tag}}` for form values, so they stay linked. Text boxes, pictures, fields and the `{{#credits}}` markers cannot be edited. Without wording changes the download skips this step and uses the template text untouched. If `SlaTemplate.docx` is replaced, saved edits whose paragraph text changed will show as not applied.
- docx-preview corrections, checked against a Word PDF export of the cover: floating pictures aligned to the top of their line, first-page header and footer removed (`w:titlePg`), VML text box fill and opacity restored (`applyShapeFills`), empty theme complex-script font mapped to Arial, and text box line spacing taken from the box's own text. Known gap: header and footer shapes on pages 2 and later (teal bars, address band, page numbers) are not drawn like Word's yet.
- Stored data (database, shared by everyone with SLA access): `dbo.SlaTeamMembers` (FMS Tech people, keyed by Name), `dbo.SlaSettings` (`TeamDetails` = the shared team form keys as JSON, without `rev_author`, which stays per browser), `dbo.SlaClients` (each client's full form answers as JSON, keyed by ClientName; same shape as the old .json files). Access goes through `SlaRepository` and the JSON actions on `SlaGeneratorController` (`Data`, `SaveTeam`, `DeleteMember`, `Client`, `SaveClient`, `DeleteClient`); POSTs send the antiforgery token in the `RequestVerificationToken` header. The team drawer has a saved-person dropdown per role (`ROLES` in `sla-generator.js`); people are upserted when the drawer closes, and a blank field never overwrites a stored value. The current draft still lives in localStorage (`fmsSla.draft.v1`). .json open/download remain for old files.
- "FMS Tech standard" terms mode is not stored: it is derived on load by comparing the target and release keys with their defaults.
- Styles in `wwwroot/css/sla-generator.css` are scoped under `.sla-app`. Keep them scoped. Use `.sbtn` and `.sla-status`, not Bootstrap's `.btn` and `.toast`.

## Environment

- SQL Server with Windows Authentication; connection string in `appsettings.json` (`Server=localhost` by default).
- Machine-specific paths and names live in `CLAUDE.local.md`, which is not committed.
