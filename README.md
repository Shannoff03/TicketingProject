# FMS Tech - Client Request & Support Ticket Tracker

Enterprise Support Ticket Tracker for FMS Tech Smart Mobility. Built with ASP.NET Core 9.0 MVC, Dapper, and Microsoft SQL Server.

> 📖 **Need a complete walkthrough?** Check out the dedicated role-by-role guide: [**HOW_TO_USE.md**](HOW_TO_USE.md)

---

## 🚀 Quick Start (How to Launch on This PC)

### Option 1: Launch via Visual Studio (Recommended)

1. Open Visual Studio.
2. Open the solution file:
   ```text
   <repo folder>\ClientRequestTracker.slnx
   ```
3. In the top toolbar, ensure the launch profile is set to **`https`** (or **`http`**).
4. Press **`F5`** (Start with Debugging) or **`Ctrl + F5`** (Start without Debugging).
5. Visual Studio will build the project and automatically open your default browser at:
   * **HTTPS:** `https://localhost:7159`
   * **HTTP:** `http://localhost:5237`

---

### Option 2: Launch via PowerShell / Terminal

1. Open PowerShell or Windows Terminal.
2. Navigate to the project directory:
   ```powershell
   cd <repo folder>\ClientRequestTracker
   ```
3. Run the application:
   ```powershell
   dotnet run --launch-profile https
   ```
   *(Or for HTTP only: `dotnet run --launch-profile http`)*
4. Open your browser and navigate to:
   * `https://localhost:7159` (or `http://localhost:5237`)

---

## 🔑 Sign-In Credentials Directory (All Roles)

> **Development only.** These demo accounts are created only when `ASPNETCORE_ENVIRONMENT` is `Development`. Outside Development, startup creates only the first `admin`, and only when `Seed__AdminPassword` is set (see `DEPLOY_RUNBOOK.md`). If a server database already has these accounts, deactivate them or change their passwords.

For security and clean operations, credentials must be entered manually into the sign-in form at `/Account/Login`. In Development, all accounts are pre-seeded in the database and active:

| Role | Username | Full Name | Primary Responsibilities & Scope |
| :--- | :--- | :--- | :--- |
| **👑 System Administrator** | `admin` | System Administrator | Full governance over all staff accounts (`/Users`), departments (`/Teams`), reassignments, system settings, and full audit logs. |
| **👔 Operations Manager** | `manager` | Sarah Jenkins | Enterprise queue supervision: sees all tickets across all agents, reassigns tickets, changes priorities, reviews team workloads, and exports reports to Excel. |
| **👷 Support Employee** | `employee` | David Miller | **Row-level security**: Scoped exclusively to tickets assigned to or created by David. Can update progress, post comments, and upload file attachments. |
| **👁️ Executive Viewer** | `viewer` | Alex Reed | Read-only observation of operational dashboards, resolution KPIs, and SLA health without edit or status-change rights. |

> **Passwords:** Passwords are not stored in this file. Ask the project owner for the demo passwords. If you sign in with the initial admin seed password, the app asks you to set a permanent password before you continue.

---

## 👥 User Roles & Permissions

The tracker enforces role-based access control (RBAC) across controllers, views, and database queries:

| Role | Access Level | Description & Management Permissions |
| :--- | :--- | :--- |
| **Admin** | System Wide | **Full administrative control.** Manages all staff accounts (`/Users`), controls and assigns permissions for all users, creates/edits accounts across all teams, activates/deactivates accounts, resets passwords, removes users from teams, manages departments (`/Teams`), reassigns tickets, archives/restores, exports to Excel, and views all reports. |
| **Manager** | Enterprise & Team Staff | **Enterprise queue visibility + Team Staff Management.** Can view all tickets, reassign tickets to agents, change statuses, archive/restore, export to Excel, and post internal staff notes. **Team Staff Control:** Accesses "My Team Staff" (`/Users`) to manage and control employees *exclusively within their assigned team*. Can create team members (Agent / Viewer only), update profile & role permissions within the team, toggle active status (grant/revoke access), reset employee passwords, and remove employees from the team. Cannot modify Admins, other Managers, or employees from other teams. |
| **Agent / Employee** | Scoped Queue | **Row-level security.** Agents only see tickets assigned to them or created by them. Cannot access other employees' queues. Can update ticket statuses, post comments, and upload attachments. |
| **Viewer** | Read-Only | Read-only access to tickets and dashboards without edit or status-change rights. |

---

## 🗄️ Database Information

* **Server:** `localhost`
* **Database Name:** `FMS-VTS_Tracker`
* **Authentication:** Windows Authentication (`Trusted_Connection=True;TrustServerCertificate=True;`)
* **Connection String:** Configured in [`appsettings.json`](ClientRequestTracker/appsettings.json).

### Automatic Database Upgrades
The application embeds [`Database/Schema.sql`](ClientRequestTracker/Database/Schema.sql) and executes it automatically on startup via `DbInitializer`. It is **100% idempotent and non-destructive** (only creates missing tables, columns, indexes, and initial admin seed without altering or dropping existing ticket records).

#### Key Tables:
* `ClientRequests`: Primary tickets table (indexed by status, SLA due date, priority, assignee, and dates).
* `Users`: App-managed staff accounts with salted PBKDF2 password hashes.
* `Teams`: Departments and operational groups.
* `RequestComments`: Public updates and private internal staff notes.
* `RequestHistory`: Audit trail of all updates (status changes, reassignments, edits).
* `RequestAttachments`: Metadata for uploaded screenshots, documents, and logs.

---

## 📁 Key Project Structure

```text
ClientRequestTracker--VS/
│
├── ClientRequestTracker.slnx              # Visual Studio solution file
├── .gitignore                             # Git ignore for .NET build artifacts
├── README.md                              # This file
│
└── ClientRequestTracker/
    ├── Program.cs                         # Application startup, auth policies, caching & pipeline
    ├── appsettings.json                   # DB connection string, SLA targets & upload limits
    │
    ├── Controllers/
    │   ├── AccountController.cs           # Login, forced password change, logout
    │   ├── DashboardController.cs         # Cached KPI metrics & Chart.js aggregates
    │   ├── ClientRequestsController.cs    # Paged ticket list, details, CRUD, export, comments
    │   ├── UsersController.cs             # Admin staff account management
    │   ├── TeamsController.cs             # Admin department & team management
    │   └── ErrorController.cs             # Custom 404, 403, and 500 error handlers
    │
    ├── Database/
    │   └── Schema.sql                     # Embedded SQL migration & index scripts
    │
    ├── Data/
    │   └── Db.cs                          # SqlConnectionFactory & DbInitializer
    │
    ├── Models/
    │   ├── Constants.cs                   # Roles, statuses, priorities, and SLA states
    │   ├── ClientRequest.cs               # Core ticket model with computed SLA status
    │   ├── AppUser.cs                     # User profile, role, security stamp, and team linkage
    │   ├── Team.cs                        # Departmental teams & stats
    │   ├── AccountRequest.cs              # Access requests & approval metadata
    │   ├── TicketActivity.cs              # Comments, audit trail history, attachments & actions
    │   └── ViewModels/                    # Domain-partitioned view models
    │       ├── TicketViewModels.cs        # Filter query, queue list, form & details
    │       ├── DashboardViewModels.cs     # Operations metrics, chart trends & workload models
    │       ├── AccountViewModels.cs       # Login, password reset & account registration
    │       ├── UserViewModels.cs          # User forms & hierarchical manager overviews
    │       ├── TeamViewModels.cs          # Department team creation & edit
    │       └── PagedResult.cs             # Generic pagination container
    │
    ├── Repositories/
    │   ├── TicketRepository.cs            # High-throughput Dapper queries with row-level security
    │   ├── DashboardRepository.cs         # Single round-trip dashboard analytics with memory cache
    │   ├── UserRepository.cs              # User & Team data access
    │   └── AccountRequestRepository.cs    # Account request management & audit logging
    │
    ├── Services/
    │   ├── CurrentUser.cs                 # Strongly-typed user context & row-level permission rules
    │   ├── SlaService.cs                  # SLA target calculator & priority duration rules
    │   ├── FileStorageService.cs          # Local file storage with extension and size validation
    │   └── AccountRequestNotificationService.cs # Email dispatch logging & alerts for registrations
    │
    ├── Views/
    │   ├── Dashboard/Index.cshtml         # Operations dashboard with KPIs, trend & status charts
    │   ├── ClientRequests/
    │   │   ├── Index.cshtml               # Paged ticket queue with quick tabs & filters
    │   │   ├── Details.cshtml             # Ticket workspace: attachments, comments & audit trail
    │   │   ├── Create.cshtml              # New ticket form with SLA estimation preview
    │   │   ├── Edit.cshtml                # Edit ticket form
    │   │   └── Archived.cshtml            # Historical archive with restore action
    │   ├── Users/                         # Admin user list, create, edit & reset password
    │   ├── Teams/                         # Admin team list, create & edit
    │   └── Shared/_Layout.cshtml          # FMS Tech branded layout, header & multi-region footer
    │
    └── wwwroot/
        ├── css/site.css                   # FMS Tech teal design system and styling
        ├── images/logo1.png               # FMS Tech corporate logo
        └── lib/bootstrap/                 # Minified Bootstrap 5.3.3 bundle
```

---

## 🛠️ Management & Administration

### Adding a New Employee / Agent
1. Sign in as an **Admin** (`admin`).
2. Click **Admin** in the top navigation bar and select **User Management**.
3. Click **Add New User**.
4. Enter their Name, Username, Email, and select their Role:
   * Select **Agent** so they only see their assigned tickets.
   * Select **Manager** if they need global queue visibility and export permissions.
5. Set a temporary password and leave *"Require user to change password at first sign in"* checked.

### SLA Configuration
SLA resolution targets (in hours) are configured in [`appsettings.json`](ClientRequestTracker/appsettings.json):
```json
"Sla": {
  "Critical": 4,
  "High": 24,
  "Medium": 72,
  "Low": 120
}
```

### File Upload Limits
Allowed file types and size limits are configured in `appsettings.json`:
```json
"Attachments": {
  "StoragePath": "App_Data/attachments",
  "MaxFileSizeBytes": 20971520
}
```
*(Files are stored outside `wwwroot` for security and streamed through authenticated controllers).*
