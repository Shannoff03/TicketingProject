# 📖 FMS Tech Ticket Tracker — User Guide & How-To Manual

Welcome to the **FMS Tech Client Request & Support Ticket Tracker**. This guide provides step-by-step instructions for each role and user type on how to access, operate, and manage support tickets, staff permissions, and operational dashboards.

> 💡 **Prefer a quick visual walkthrough?** When logged in, click your avatar in the top right, open [**My Profile**](http://localhost:5237/Account/Profile), then choose [**How to Use Guide**](http://localhost:5237/Account/HowToUse) to see a clean, 3-minute visual guide customized strictly to your assigned role!

---

## 🌐 Quick Access & Login URL

* **Application URL:** [http://localhost:5237](http://localhost:5237) *(or HTTPS: `https://localhost:7159`)*
* **Sign-In Page:** [http://localhost:5237/Account/Login](http://localhost:5237/Account/Login)

---

## 🔑 Login Directory (All User Roles)

Use these accounts to sign in, depending on the workflow you want to test. Passwords are not stored in this file. Ask the project owner for the demo passwords.

| Role | Username | Full Name | Primary Access Scope |
| :--- | :--- | :--- | :--- |
| **👑 System Administrator** | `admin` | System Administrator | Full system control: manages all staff (`/Users`), departments (`/Teams`), reassignments, audit trails, and system settings. |
| **👔 Operations Manager** | `manager` | Sarah Jenkins | Enterprise queue supervision: sees all tickets across all agents, reassigns tickets, exports Excel reports, and manages staff in **their assigned team**. |
| **👷 Support Employee (Agent)** | `employee` | David Miller | **Row-Level Security**: Only sees tickets assigned to him or created by him. Can work on tickets, update status, add notes, and upload files. |
| **👁️ Executive Viewer** | `viewer` | Alex Reed | **Read-Only**: Can observe the operational dashboard, search tickets, view comments, and inspect attachments without edit permissions. |

> **Password Note:** If prompted to update credentials upon logging in, choose any new secure password with at least 8 characters.

---

## 🏢 Client Portal (External Clients)

External clients sign in on the same page as staff and land on **My Tickets**. A client has a **company** instead of a manager or team.

**Set up a client (Admin only)**

1. Open **Users > Client Companies** and choose **Add Company**.
2. Choose **Add user** next to the company.
   * **The user already has an account:** choose it from the list. The username and password stay the same.
   * **The user has no account:** choose **Create Account**, then give the client their username and first password.
3. A staff account that you add becomes a client. It loses staff access, its open tickets become unassigned, and it cannot become staff again. Admins and managers must first be changed to Agent or Viewer.
4. To show older tickets to a company, use **Tickets not linked to a company** on the same page. Check the tickets first.

**What a client can do**

* Raise a ticket with a type, priority, description and files.
* See every ticket of their own company, with its status, public replies and files.
* Export their company's tickets to Excel from the profile button.
* Reply and add files until the ticket is closed. A reply to a **Waiting for Client** ticket moves it to **In Progress**.

**What a client cannot see**

* Other companies' tickets, internal notes, remarks, change history, staff pages and archived tickets.

**Staff must know**

* Files have no internal option. The client sees every file on a ticket linked to their company.
* The portal sends no email. Clients must sign in to see replies.
* If you deactivate a company, its users are signed out and cannot sign in.

---

## 📝 New Employee Account Access Request (Self-Service)

If a new user does not have login credentials:
1. Navigate to the **Sign In** page: [http://localhost:5237/Account/Login](http://localhost:5237/Account/Login)
2. In the **"Need a corporate account?"** card below the login form, click **`Request Access`** (or go to [`/Account/RegisterRequest`](http://localhost:5237/Account/RegisterRequest)).
3. Fill out the request form:
   * **Full Name** &amp; **Corporate Email Address**
   * **Desired Username** &amp; **Job Title**
   * **Target Department / Team** &amp; **Requested Role** (`Agent`, `Viewer`, `Manager`)
   * **Business Justification** explaining operational duties.
4. Click **`Submit Access Request`**.
5. **Automated Notification:** The request is immediately dispatched via email to both:
   * **System Administrators:** `admin@fms-tech.com`
   * **Department Operations Managers:** `manager@fms-tech.com`
   * **Applicant Receipt:** Confirmation is sent to the applicant's email address.
6. **Approval & Provisioning:** Once the Operations Manager and Administrator review the request under the **`Access Requests`** tab, the account is created and onboarding credentials are provided.

## 📘 User Guide by Role

---

### 1. 👑 System Administrator Guide (`admin`)

The System Administrator has unrestricted access across all departments, users, and ticket workflows.

#### A. Managing All Users & System Permissions (`/Users`)
1. Click the **`Users`** dropdown tab in the top navigation bar and select:
   * **`All Users Roster`** (`/Users`) — to view all registered users across the entire system.
   * **`Register / Add User`** (`/Users/Create` or `/Users/Register`) — to directly register a new user account.
2. Notice the **`[System Admin Mode]`** badge at the top:
   * **View All Users:** The table lists all users across all roles (`Admin`, `Manager`, `Agent`, `Viewer`), departments, and reporting managers.
   * **Filter by Any Column:** Use the comprehensive multi-column filter bar:
     - **Search User / Email:** Live search matching Full Name, Username, or Email.
     - **Role & Permission:** Filter specifically by `Admin`, `Manager`, `Agent`, or `Viewer`.
     - **Department / Team:** Filter by any department (e.g., *Fleet Support Operations*) or *No Team Assigned*.
     - **Reporting Manager:** Filter by supervisory manager (e.g., *Sarah Jenkins*) or *Independent / No Manager*.
     - **Account Status:** Filter by `Active` or `Inactive` (deactivated) accounts.
     - **Open Tickets:** Filter by staff with active ticket load (`Has Open`) or `0 Tickets`.
     - **Last Active:** Filter by recent activity (`< 30 Days`) or users who have `Never` logged in.
   * **Interactive Column Sorting:** Click any table column header (`User`, `Username`, `Role & Permissions`, `Team`, `Manager`, `Open Tickets`, `Status`, `Last Active`) to sort ascending or descending.
   * **Active Filter Badges:** Individual filter pills appear above the table with one-click `×` removal buttons, alongside a **Reset** button.
3. **Registering a New User:**
   * Click **`Register / Add User`** (from the nav bar or top right of the table).
   * Enter Full Name, Username, and Email.
   * Select any **Role** (`Admin`, `Manager`, `Agent`, or `Viewer`).
   * Select a **Team / Department** (or leave unassigned).
   * Optionally assign a **Reporting Manager** to oversee this user.
   * Enter a temporary password (min. 8 characters) and click **`Register User`**.
4. **Modifying Roles & Permissions:**
   * Click the **pencil icon (`Edit`)** next to any user.
   * You can promote or demote permissions by changing their **Access Role** (e.g., promote an Agent to Manager or Admin).
5. **Activating / Deactivating Accounts:**
   * Click the **status toggle button** (person with check/slash icon).
   * Confirming deactivation immediately invalidates their session and prevents them from logging in.
6. **Removing a User from a Team:**
   * Click the **`Remove from Team`** button (red minus icon). This unassigns the user from their team while keeping their account active.
7. **Resetting User Passwords:**
   * Click the **key icon (`Reset Password`)**, enter the new temporary password, and click **`Reset`**.

#### B. Managing Teams & Departments (`/Teams`)
1. Click **`Users`** &rarr; **`Teams & Departments`**.
2. **View Users Under Any Team:**
   * Next to the **`Edit`** button on each team row, click the primary **`View Users`** button. This opens the full User Roster pre-filtered to that department (`/Users?teamId=...`).
   * Click the **eye icon (`Quick preview members`)** to open an instant modal listing all assigned staff (Name, Username, Role, Open Tickets, Status) without leaving the page.
   * Click the **member count badge** or member avatar pile to quickly navigate to the team's staff roster.
3. **Create & Edit Departments:**
   * Click **`+ Add Team`** to create new operational queues.
   * Click the **pencil icon (`Edit`)** to update team names, descriptions, or active statuses.

#### C. Viewing Users by Reporting Manager (`/Users/Managers`)
1. Click **`Users`** &rarr; **`Managers & Reporting Lines`** (or use the **`By Reporting Manager`** tab atop any user page).
2. **Inspect Manager Hierarchies:**
   * Displays all active managers/supervisors, their assigned department, direct report counts, avatar clusters, and combined open ticket load.
   * **View Reports Button:** Click **`View Reports`** on any manager to open the User Roster filtered specifically to their direct reports (`/Users?managerId=...`).
   * **Quick Modal Preview:** Click the **eye icon (`Quick preview direct reports`)** on any manager to pop up an instant list of all direct reports (Name, Username, Role, Department, Open Tickets, Status) without page reload.
   * **Unassigned Staff Alert:** Highlights any staff members without an assigned supervisor so you can quickly delegate them.

#### D. System-Wide Ticket Operations
* **Archive / Restore:** Admins can archive resolved tickets or restore previously archived requests via the **`Archived`** nav link.
* **Export All Data:** Click your profile button (top right), then **`Export All`**, to download an Excel spreadsheet of all requests that are not archived.

---

### 2. 👔 Operations Manager Guide (`manager`)

The Operations Manager supervises queue throughput, enforces SLA compliance, and manages employees reporting directly under them or in their department.

#### A. Dedicated Users Tab & Staff Management (`/Users`)
1. Click the **`Users`** dropdown tab in the top navigation bar and select:
   * **`Team & Assigned Staff`** (`/Users`) — to view all users assigned to you or registered by you.
   * **`Register / Add Team User`** (`/Users/Create` or `/Users/Register`) — to register a new employee under your supervision.
2. Notice the **`[Team Manager Mode]`** badge showing `"Department: Fleet Support Operations"`:
   * **Strict Scoped Visibility:** You will **only** see employees who:
     - Are directly assigned under you (`Reporting Manager = You`)
     - Were registered/created by you (`CreatedBy = You`)
     - Belong to your department roster
     - *Admins, other Managers, and outside staff are strictly hidden from your view.*
   * **Multi-Column Filtering & Sorting:** Within your department scope, filter staff by Search text, Role (`Agent` / `Viewer`), Account Status (`Active` / `Inactive`), Ticket Load (`Has Open` / `0 Tickets`), and Last Activity, or click column headers to sort.
3. **Registering a New Team Employee:**
   * Click **`Register / Add Team User`**.
   * Fill out the employee's name, username, and temporary password.
   * **Automatic Assignment:** The employee is automatically assigned with **Reporting Manager: You**, and Department set to your team.
   * **Role Safeguards:** Managers can register staff as **Agent** (work & update tickets) or **Viewer** (read-only).
4. **Managing Team Permissions & Profiles:**
   * Click **`Edit`** to adjust profile details or toggle between `Agent` and `Viewer` permissions.
5. **Deactivating / Activating Team Employees:**
   * Click the **status toggle button** to temporarily suspend an employee's login access.
6. **Removing an Employee from Your Team:**
   * Click the **`Remove from Team`** button to unassign the employee from your team roster.
7. **Resetting an Employee's Password:**
   * Click the **key icon** to provide a temporary password for an employee who forgot their login.

#### B. Accessing Teams & Departments (`/Teams`)
1. Click **`Users`** &rarr; **`Teams & Departments`**.
2. **Review Departments & View Team Users:**
   * Your managed department is highlighted with a **`[My Department]`** badge.
   * Click **`View Users`** on your department to jump straight to your team's staff roster (`/Users?teamId=...`).
   * Click the **eye icon (`Quick preview members`)** to open an instant modal popup listing your assigned team members without leaving the page.
   * System-level team creation/editing remains protected for Administrators.

#### C. Viewing Direct Reports Under You (`/Users/Managers`)
1. Click **`Users`** &rarr; **`Managers & Reporting Lines`** (or toggle the **`By Reporting Manager`** tab atop the staff roster).
2. **Dedicated Reporting Line Dashboard:**
   * Your supervisor card is highlighted with a **`[Your Reporting Line]`** badge.
   * Review total direct report count, open team ticket workload, and member avatars.
   * Click **`View Reports`** to open the filtered roster of everyone reporting to you (`/Users?managerId=...`).
   * Click the **eye icon (`Quick preview direct reports`)** to view all subordinate engineers, their current roles, and ticket loads in a quick modal popup.

#### D. Enterprise Queue Oversight & Triage (`/ClientRequests`)
1. Click **`Tickets`** in the top navigation bar.
2. Managers have **global visibility** and can view every ticket across the enterprise.
3. **Reassigning a Ticket:**
   * Open any ticket and click **`Edit Ticket`** (or use Quick Assign on the ticket details page).
   * Assign the ticket to any available support engineer in the team.
4. **Internal Staff Notes vs. Public Comments:**
   * Open a ticket and scroll to the discussion section.
   * Type your comment and check **`Internal note (Staff only)`** to post private notes visible only to agents and managers, hiding them from client reports.
5. **Exporting Reports:**
   * Click your profile button (top right), then **`Export All`**, to download the tickets into Excel.

#### D. Operational Dashboard (`/Dashboard`)
* Review live ticket counts by status, priority breakdown charts, and average resolution times.
* Check **SLA Breaches** (`/ClientRequests?view=overdue`) to identify tickets needing escalation.

---

### 3. 👷 Support Employee / Agent Guide (`employee`)

Support Employees are focused on actively resolving client requests assigned to them.

#### A. Understanding Row-Level Security
* **Data Privacy:** Support Agents only see tickets **assigned to them** or **created by them**.
* You will not see tickets handled by other agents unless reassigned to you by a manager or admin.

#### B. Daily Workflow from Home & My Queue
1. Log in with your employee account (`employee`).
2. On the **Home page**, view your personalized counters:
   * **My Queue:** Number of tickets assigned directly to you.
   * **Active Tickets:** All open tickets you have access to.
   * **SLA Overdue:** Tickets approaching or exceeding their target deadline.
   * **Recent Tickets Table:** Quick-access list of your latest requests.
3. Click **`My Queue`** in the top bar to open your filtered work queue.

#### C. Creating a New Ticket (`/ClientRequests/Create`)
1. Click the **`+ New Ticket`** button in the top navigation.
2. Fill in the required ticket details:
   * **Client Name:** Name of the client or company requesting support.
   * **Request Type:** Category (e.g., *Hardware Issue*, *Software Bug*, *Configuration*, *Inquiry*).
   * **Priority:** `Low`, `Medium`, `High`, or `Critical`.
   * **Title & Description:** Detailed description of the problem or request.
   * **Target Date:** Expected completion date.
3. Click **`Save Ticket`**. The ticket is created and assigned a unique tracking number (e.g., `#4`).

#### D. Updating Ticket Status & Adding Progress Notes
1. Open the ticket from your queue.
2. Under **Status & Assignment**:
   * Change status to **`In Progress`** when you begin work.
   * Change status to **`Waiting for Client`** if waiting for additional information.
   * Change status to **`Completed`** once resolved.
3. **Adding Comments:**
   * Enter a progress update in the comment box and click **`Post Comment`**.
4. **Uploading Attachments & Diagnostics:**
   * In the **Attachments** box, click **Choose File** (supports PNG, JPG, PDF, TXT, LOG, ZIP).
   * Click **`Upload Attachment`** to save logs or error screenshots to the ticket.

---

### 4. 👁️ Executive Viewer Guide (`viewer`)

Executive Viewers have read-only auditing and observation access.

#### A. What Viewers Can Do
* **Observe Operational Health:** Open the **`Dashboard`** (`/Dashboard`) to review live resolution metrics, active ticket volumes, and SLA performance.
* **Inspect Tickets:** Browse the ticket list, view full request details, read public and internal comments, and download diagnostic attachments.
* **Audit History:** Review the immutable audit log for any ticket to see who created, updated, or reassigned it.

#### B. What Viewers Cannot Do
* Viewers **cannot** create new tickets.
* Viewers **cannot** change ticket statuses, reassign tickets, or edit descriptions.
* Viewers **cannot** add comments or delete attachments.

---

## 🛠️ Step-by-Step Task Cheatsheet

### How to Create a Support Ticket
1. Sign in as **Admin**, **Manager**, or **Employee**.
2. Click **`+ New Ticket`** in the top bar.
3. Enter Client Name, Request Type, Priority, Title, and Description.
4. Set the Target Date and click **`Save Ticket`**.

### How to Reassign a Ticket to a Teammate
1. Sign in as **Admin** or **Manager**.
2. Open the ticket details page.
3. Click **`Edit Ticket`**.
4. Change the **`Assigned To`** dropdown to the desired agent.
5. Click **`Save Changes`**. An automatic entry is logged in the ticket's audit history.

### How to Reset an Employee's Password
1. Sign in as **Admin** (for any user) or **Manager** (for your team members).
2. Go to **`User Management`** (Admin) or **`My Team Staff`** (Manager).
3. Find the user in the list and click the **key icon** on the right.
4. Enter the new temporary password (min. 8 characters) and click **`Reset`**.

### How to Deactivate an Account
1. Sign in as **Admin** or **Manager**.
2. Locate the employee in the user list.
3. Click the **status toggle button** (person with slash).
4. Click **`Deactivate`** to immediately revoke login access.

---

## 🚨 SLA & Urgency Status Guide

Every ticket automatically calculates its SLA status based on its priority and due date:

| SLA Badge | Meaning | Recommended Action |
| :--- | :--- | :--- |
| <span style="color:#059669; font-weight:bold;">🟢 On Track</span> | Ticket is well within target resolution timeframe. | Work according to regular priority queue. |
| <span style="color:#d97706; font-weight:bold;">🟡 At Risk</span> | Deadline is approaching within the escalation threshold. | Prioritize next to avoid SLA breach. |
| <span style="color:#dc2626; font-weight:bold;">🔴 Breached / Overdue</span> | Target date or SLA duration has expired. | Immediate escalation required by Manager or Agent. |

---

## ❓ Frequently Asked Questions (FAQ)

**Q: Why can't the Support Employee see all company tickets?**  
*A: The system implements strict **Row-Level Security**. Support Agents only see tickets assigned to them or created by them to keep queues organized and confidential.*

**Q: Why can't the Manager edit the Admin user or assign Admin roles?**  
*A: Security boundaries prevent privilege escalation. Managers can only manage employees (`Agent` and `Viewer`) belonging strictly to their assigned team.*

**Q: Where are files and logs uploaded?**  
*A: Attachments are saved securely on the server under the application's `App_Data/Uploads` directory with MIME-type validation and audit tracking.*

**Q: How do I export ticket data?**  
*A: Click your profile button (top right), then **`Export All`**. Every role can do this. The file holds only the tickets that you can see: agents get their own tickets, and clients get their company's tickets.*

---

## 🗄️ Database Architecture & Relational Integrity

The application is connected directly to SQL Server database engine on **`localhost`** with **Windows Authentication** (`Trusted_Connection=True`):

* **Database Name:** `FMS-VTS_Tracker`
* **Server Instance:** `localhost`
* **Authentication Mode:** Windows Authentication

### Core Table Relationships & Foreign Keys

```
┌─────────────────────────────────┐
│           dbo.Teams             │
├─────────────────────────────────┤
│ PK: Id                          │
│ Name, Description, IsActive     │
└──────────────┬──────────────────┘
               │ 1:N
               ▼
┌─────────────────────────────────┐              ┌─────────────────────────────────┐
│           dbo.Users             │◄─────────────┤       dbo.ClientRequests        │
├─────────────────────────────────┤  AssignedTo  ├─────────────────────────────────┤
│ PK: Id                          │  CreatedBy   │ PK: Id                          │
│ Username (UNIQUE)               │  Manager     │ RequestCode (REQ-0000x)         │
│ FullName, Email, Role           │              │ ClientName, Title, Description  │
│ FK: TeamId -> Teams(Id)         │              │ FK: AssignedToUserId -> Users   │
│ FK: ManagerUserId -> Users(Id)  │              │ FK: ManagerUserId -> Users      │
│ FK: CreatedByUserId -> Users(Id)│              │ FK: TeamId -> Teams(Id)         │
│ IsActive, MustChangePassword    │              │ FK: CreatedByUserId -> Users    │
└─────────────────────────────────┘              │ Status (Open, In Progress, ...) │
                                                 │ CompletionDate (NULL if active) │
                                                 │ TargetDate, SlaDueDate          │
                                                 └──────────────┬──────────────────┘
                                                                │ 1:N
                                                                ▼
                                                 ┌─────────────────────────────────┐
                                                 │   Attachments, History, Notes   │
                                                 ├─────────────────────────────────┤
                                                 │ dbo.RequestComments             │
                                                 │ dbo.RequestAttachments          │
                                                 │ dbo.RequestHistory              │
                                                 └─────────────────────────────────┘
```

### Business Rules & Data Uniformity Enforced in Database

1. **All Users in One Table (`dbo.Users`):**
   * Stores all system roles (`Admin`, `Manager`, `Agent`, `Viewer`).
   * Self-referencing foreign key `FK_Users_ManagerUser` connects employees to their supervisory manager.
2. **All Tickets in One Table (`dbo.ClientRequests`):**
   * `AssignedToUserId` tracks who the ticket belongs to (`FK_ClientRequests_AssignedUser`).
   * `ManagerUserId` tracks the reporting manager that person belongs to (`FK_ClientRequests_ManagerUser`).
3. **Active vs. Completed End Date Guarantee:**
   * **Active Tickets (`Open`, `In Progress`, `Waiting for Client`):** `CompletionDate` is strictly `NULL` (no end date).
   * **Completed Tickets (`Completed`, `Closed`, `Resolved`):** `CompletionDate` is automatically populated with the resolution timestamp.
   * If a completed ticket is reopened back to `In Progress`, `CompletionDate` automatically resets back to `NULL`.
4. **Automatic Consistency Triggers:**
   * **`TR_ClientRequests_EnforceIntegrity`**: Automatically syncs `CompletionDate`, `ManagerUserId`, and assignee name whenever tickets are inserted or updated, even when changes are made directly in SSMS.
   * **`TR_Users_SyncManagerToTickets`**: When an employee's supervisor or name changes in `dbo.Users`, all their assigned tickets immediately update `ManagerUserId` to maintain 100% uniformity across foreign keys.
