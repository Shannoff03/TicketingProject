# FMS Tech Client Request & Support Ticket Tracker

A web app where FMS Tech staff and clients raise, assign and follow support tickets. It is built with ASP.NET Core 10 MVC, Dapper and Microsoft SQL Server.

- [Run the project step by step](#run-the-project-step-by-step)
- [If something goes wrong](#if-something-goes-wrong)
- [About the project](#about-the-project)
- [Roles](#roles)
- [Settings](#settings)
- [Project structure](#project-structure)

Other guides: [HOW_TO_USE.md](HOW_TO_USE.md) (using the app, role by role), [DEPLOY_RUNBOOK.md](DEPLOY_RUNBOOK.md) (IIS server), [tests/README.md](tests/README.md) (tests).

---

## Run the project step by step

### 1. Install what you need

| Tool | Notes |
|---|---|
| [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) | Check with `dotnet --list-sdks`. A newer SDK also works if the ASP.NET Core 10 runtime is installed. |
| SQL Server (Developer or Express) | Your Windows account must be allowed to create a database. |
| SQL Server Management Studio, or `sqlcmd` | To create the database. |
| Visual Studio 2022 or later | Optional. You can also use the terminal. |

Then get the code:

```powershell
git clone https://github.com/Shannoff03/TicketingProject.git
cd TicketingProject
```

### 2. Create the database

Create an **empty** database. In Management Studio, connect to your local SQL Server, open **New Query** and run:

```sql
CREATE DATABASE [FMS-VTS_Tracker];
```

Do not create any tables. On its first start, the app runs [`Database/Schema.sql`](ClientRequestTracker/Database/Schema.sql) and creates them all. The script runs again only when a new version of the app changes it. It only adds what is missing and never deletes data.

### 3. Set the connection string

Open [`ClientRequestTracker/appsettings.json`](ClientRequestTracker/appsettings.json) and check `DefaultConnection`:

```json
"ConnectionStrings": {
  "DefaultConnection": "Server=localhost;Database=FMS-VTS_Tracker;Trusted_Connection=True;TrustServerCertificate=True;"
}
```

| Your setup | Change |
|---|---|
| Default SQL Server on this PC | Nothing |
| SQL Server Express | `Server=localhost\\SQLEXPRESS` (two backslashes, because it is JSON) |
| SQL Server on another PC | `Server=<PC name>` |
| Another database name | `Database=<your name>` |

`Trusted_Connection=True` signs in with your Windows account, so no password is stored. Never put a password in this file, because it is in Git.

No other file needs a change. The other values are explained in [Settings](#settings).

### 4. Set the first passwords

A new database has no users, and no password is stored in the code. Choose the passwords before the first start. They are saved in your Windows profile, outside the project:

```powershell
cd ClientRequestTracker
dotnet user-secrets set "Seed:AdminPassword" "<choose a password>"
```

Optional: also create one demo account for each of the other staff roles.

```powershell
dotnet user-secrets set "Seed:DemoPasswords:manager" "<choose a password>"
dotnet user-secrets set "Seed:DemoPasswords:employee" "<choose a password>"
dotnet user-secrets set "Seed:DemoPasswords:viewer" "<choose a password>"
```

An account is created only if it does not exist yet. Changing these values later does not change an existing password. Demo accounts are created only in Development, never on a server.

### 5. Run the app

**Terminal**, from the `ClientRequestTracker` folder that holds `Program.cs`:

```powershell
dotnet run --launch-profile http
```

**Visual Studio**: open `ClientRequestTracker.slnx`, choose the `http` or `https` profile and press **F5**.

| Profile | Address |
|---|---|
| `http` | http://localhost:5237 |
| `https` | https://localhost:7159 (run `dotnet dev-certs https --trust` once) |

Press **Ctrl + C** in the terminal to stop the app.

### 6. Sign in

1. Open http://localhost:5237.
2. Sign in as `admin` with the password from step 4.
3. Choose a new password when the app asks for one.

### 7. Add your data

1. **Teams**: two teams exist already. Add or rename them in **Teams**.
2. **Staff**: open **Users** and add a user with a role and a team.
3. **Clients**: open **Users > Client Companies**, add a company, then add its users.
4. **Tickets**: create one and assign it to an agent.

---

## If something goes wrong

| What you see | What to do |
|---|---|
| `Database initialization failed` | SQL Server is not running, or the server name in step 3 is wrong. |
| `Cannot open database "FMS-VTS_Tracker"` | The database does not exist (step 2), or your Windows account has no access to it. |
| `No admin account exists` in the log | Set `Seed:AdminPassword` (step 4) and start the app again. |
| `address already in use` | The app is already running. Stop the other copy. |
| Build error: file is locked | Stop the running app, then build again. |
| Sign-in says to wait | After 10 wrong passwords, a username is blocked for 15 minutes. |

To check the app and its database, open http://localhost:5237/health. It must say `Healthy`.

---

## About the project

- **Tickets**: type, priority, status, assignee, comments, files and full history.
- **SLA dates**: the due date is set from the priority, and late tickets are marked.
- **Dashboard**: open work, SLA results, trends and workload.
- **Client portal** (`/Portal`): clients raise and follow their own company's tickets.
- **Access requests**: new staff ask for an account on the sign-in page, and an admin or manager approves it.
- **Excel export**: from the profile button. Each user exports only the tickets they may see.
- **SLA Generator** (`/SlaGenerator`): fills in a client's SLA as a Word document.

Ticket statuses: `Open`, `In Progress`, `Waiting for Client`, `Completed`, `Rejected`.

The app sends no email. People must sign in to see replies.

---

## Roles

| Role | Sees | Can do |
|---|---|---|
| **Admin** | Everything | Manage all users, teams and client companies. Everything a manager can do. Use the SLA Generator. |
| **Manager** | All tickets | Assign, edit, archive and restore tickets. Add and manage Agent and Viewer accounts in their own team only. |
| **Agent** | Tickets assigned to them or created by them | Create and update those tickets, comment and add files. |
| **Viewer** | All tickets and the dashboard | Read only. |
| **Client** | Their own company's tickets, in the portal only | Raise tickets, reply and add files until the ticket is closed. Cannot see internal notes, remarks or history. |

The optional accounts from step 4 are `manager` (Manager), `employee` (Agent) and `viewer` (Viewer).

A staff account that is moved to a client company becomes a client and cannot become staff again.

Staff other than admins need a permission for the SLA Generator. It is granted with SQL: see the comment above `dbo.UserPermissions` in `Schema.sql`.

---

## Settings

All of these are in [`appsettings.json`](ClientRequestTracker/appsettings.json). Restart the app after a change.

| Setting | Default | Meaning |
|---|---|---|
| `ConnectionStrings:DefaultConnection` | local SQL Server | The database |
| `Sla:Critical`, `High`, `Medium`, `Low` | 4, 24, 72, 120 | Hours to resolve a ticket, by priority |
| `Attachments:StoragePath` | `App_Data/attachments` | Where uploaded files are kept |
| `Attachments:MaxFileSizeBytes` | 20971520 | Largest file, 20 MB |
| `AllowedHosts` | `*` | Site names the app answers to. Set the real name on a server. |

Main tables: `ClientRequests` (tickets), `Users`, `Teams`, `Companies`, `RequestComments`, `RequestHistory`, `RequestAttachments`, `AccountRequests`.

Back up both the database and the attachments folder. The files are not stored in the database.

---

## Project structure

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
    │   ├── CompaniesController.cs         # Client companies and their users (Admin)
    │   ├── PortalController.cs            # Client portal, the only controller for clients
    │   ├── SlaGeneratorController.cs      # SLA document generator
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
