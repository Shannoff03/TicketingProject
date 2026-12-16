"""Client portal checks: company isolation, staff pages closed to clients, and the ticket round trip.

Run it only against an app that uses a COPY of the database. It creates ZZ records and leaves them there.
    CRT_SQL_DB       name of the copy (required; the live name is refused)
    CRT_SQL_SERVER   default localhost
See tests/README.md. Accounts and passwords are generated for each run.
"""
import base64, hashlib, html as H, io, os, re, secrets, subprocess, sys, urllib.request, uuid, zipfile

DB = os.environ.get("CRT_SQL_DB", "")
if not DB or DB.lower() == "fms-vts_tracker":
    sys.exit("Set CRT_SQL_DB to a copy of the database. This test must not run on the live one.")
for v in ("CRT_MANAGER_PW", "CRT_EMPLOYEE_PW", "CRT_VIEWER_PW"):
    os.environ.setdefault(v, "unused")  # sec_test_lib asks for them; this suite makes its own accounts
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import sec_test_lib as L

PW, RUN = "Zz!" + secrets.token_hex(8), uuid.uuid4().hex[:6]
fails = total = 0

def check(name, ok, detail=""):
    global fails, total
    total += 1; fails += not ok
    print(f"[{'PASS' if ok else 'FAIL'}] {name} {'' if ok else detail}")

def sql(q):
    r = subprocess.run(["sqlcmd", "-S", os.environ.get("CRT_SQL_SERVER", "localhost"), "-d", DB, "-E", "-C", "-W", "-h", "-1", "-b", "-I",
                        "-Q", "SET NOCOUNT ON; " + q], capture_output=True, text=True)
    if r.returncode: sys.exit(f"SQL failed: {r.stdout}{r.stderr}")
    return r.stdout.strip()

def pw_hash(pw):
    """ASP.NET Core Identity v3 format: PBKDF2, HMAC-SHA512, 100,000 iterations."""
    salt = secrets.token_bytes(16)
    key = hashlib.pbkdf2_hmac("sha512", pw.encode(), salt, 100_000, 32)
    return base64.b64encode(b"\x01" + (2).to_bytes(4, "big") + (100_000).to_bytes(4, "big") + (16).to_bytes(4, "big") + salt + key).decode()

def add_user(name, role, company="NULL", must_change=0):
    u = f"zz{RUN}_{name}"
    sql(f"INSERT INTO dbo.Users (Username, FullName, Email, PasswordHash, Role, CompanyId, MustChangePassword) "
        f"VALUES ('{u}', 'ZZ {name} {RUN}', '{u}@example.com', '{pw_hash(PW)}', '{role}', {company}, {must_change})")
    return u

def outcome(st, h):
    loc = h.get("Location", "")
    if st == 403 or "AccessDenied" in loc: return "denied"
    if "/Account/Login" in loc: return "login"
    return {404: "notfound", 200: "ok", 302: "ok"}.get(st, f"http{st}")

S = {}
def sign_in(key, user, pw=PW):
    S[key], st, loc = L.login(user, pw)
    return st, loc
def get(who, path):
    st, h, b = L.req(S[who], path)
    return outcome(st, h), h, b
def post(who, path, data, page, files=()):
    _, _, b = get(who, page)
    boundary = "----zz" + uuid.uuid4().hex
    parts = [f'--{boundary}\r\nContent-Disposition: form-data; name="{k}"\r\n\r\n{v}\r\n'
             for k, v in {**data, "__RequestVerificationToken": L.token(b)}.items()]
    parts += [f'--{boundary}\r\nContent-Disposition: form-data; name="{f}"; filename="{n}"\r\nContent-Type: text/plain\r\n\r\n{c}\r\n' for f, n, c in files]
    st, h, b = L.req(S[who], path, ("".join(parts) + f"--{boundary}--\r\n").encode(), {"Content-Type": f"multipart/form-data; boundary={boundary}"})
    return outcome(st, h), h.get("Location", ""), b
def tid(loc):
    m = re.search(r"/Details/(\d+)", loc)
    return int(m.group(1)) if m else None

# ---------- accounts ----------
for role in ("Admin", "Manager", "Agent", "Viewer"):
    st, loc = sign_in(role.lower(), add_user(role.lower(), role))
    check(f"{role} signs in and lands on Home", st == 302 and loc == "/", f"{st} {loc}")

# ---------- admin creates the companies and one client through the screens ----------
NAME = {k: f"ZZ {k} {RUN}" for k in "AB"}
for k in "AB":
    o, loc, _ = post("admin", "/Companies/Create", {"Name": NAME[k], "IsActive": "true"}, "/Companies/Create")
    check(f"admin adds company {k}", o == "ok" and loc == "/Companies", f"{o} {loc}")
CID = {k: int(sql(f"SELECT Id FROM dbo.Companies WHERE Name = '{NAME[k]}'")) for k in "AB"}
_, _, b = post("admin", "/Companies/Create", {"Name": NAME["A"], "IsActive": "true"}, "/Companies/Create")
check("duplicate company name refused", "already exists" in b)

def user_form(name, **kw):
    return {"Username": f"zz{RUN}_{name}", "FullName": f"ZZ {name} {RUN}", "Email": f"{name}@example.com", "Password": PW,
            "IsActive": "true", "MustChangePassword": "false", **kw}
_, _, b = post("admin", "/Users/Create", user_form("nocomp", Role="Client"), "/Users/Create")
check("client without a company refused", "Choose an active company" in b)
o, loc, _ = post("admin", "/Users/Create", user_form("a1", Role="Client", CompanyId=CID["A"], TeamId=1, ManagerUserId=1), "/Users/Create")
check("admin creates a client account", loc == "/Users", f"{o} {loc}")
check("client has a company, no team and no manager",
      sql(f"SELECT CONCAT(CompanyId, '|', TeamId, '|', ManagerUserId) FROM dbo.Users WHERE Username = 'zz{RUN}_a1'") == f"{CID['A']}||")
o, loc, b = post("manager", "/Users/Create", user_form("mx", Role="Client", CompanyId=CID["A"]), "/Users/Create")
check("manager cannot create a client account", loc == "" and sql(f"SELECT COUNT(*) FROM dbo.Users WHERE Username = 'zz{RUN}_mx'") == "0")

a1 = f"zz{RUN}_a1"
a2, b1 = add_user("a2", "Client", CID["A"], must_change=1), add_user("b1", "Client", CID["B"])
A1ID = sql(f"SELECT Id FROM dbo.Users WHERE Username = '{a1}'")
st, loc = sign_in("a1", a1); check("client lands on the portal", loc.startswith("/Portal"), loc)
st, loc = sign_in("b1", b1); check("second company's client signs in", loc.startswith("/Portal"), loc)

# ---------- forced password change keeps the company ----------
st, loc = sign_in("a2", a2)
check("forced password change is shown", "ChangePassword" in loc, loc)
o, h, _ = get("a2", "/Portal"); check("portal waits for the new password", "ChangePassword" in h.get("Location", ""))
o, loc, _ = post("a2", "/Account/ChangePassword", {"CurrentPassword": PW, "NewPassword": PW + "x", "ConfirmPassword": PW + "x"}, "/Account/ChangePassword")
check("client can change their password", loc == "/", f"{o} {loc}")
o, _, b = get("a2", "/Portal"); check("company survives the password change", o == "ok" and NAME["A"] in b, o)

# ---------- staff pages are closed to clients ----------
for p in ("/Dashboard", "/ClientRequests", "/ClientRequests/Create", "/ClientRequests/Details/1", "/ClientRequests/Edit/1", "/ClientRequests/Archived",
          "/ClientRequests/ExportToExcel", "/ClientRequests/DownloadAttachment/1?attachmentId=1", "/Users", "/Users/Create", "/Users/Managers", "/Users/Requests",
          "/Teams", "/Companies", "/Companies/Create", "/SlaGenerator", "/SlaGenerator/Data", "/SlaGenerator/Template"):
    o, _, _ = get("a1", p); check(f"client blocked from {p}", o == "denied", o)
for who in ("admin", "manager", "agent", "viewer"):
    o, _, _ = get(who, "/Portal"); check(f"{who} is not a portal user", o == "denied", o)
    o, _, _ = get(who, "/ClientRequests"); check(f"{who} still opens Tickets", o == "ok", o)
    o, _, _ = get(who, "/Companies"); check(f"{who} Companies page {'open' if who == 'admin' else 'closed'}", o == ("ok" if who == "admin" else "denied"), o)
for p in ("/Portal", "/Portal/Create", "/Portal/Help", "/Account/Profile"):
    o, _, _ = get("a1", p); check(f"client opens {p}", o == "ok", o)
o, h, _ = get("a1", "/"); check("Home sends a client to the portal", h.get("Location") == "/Portal", h.get("Location"))
o, h, _ = get("a1", "/Account/HowToUse"); check("staff guide sends a client to Help", h.get("Location") == "/Portal/Help")
sql(f"INSERT INTO dbo.UserPermissions (UserId, Permission) VALUES ({A1ID}, 'SlaGenerator')")
o, _, _ = get("a1", "/SlaGenerator"); check("client with a stray SLA permission is still blocked", o == "denied", o)

# ---------- raise a ticket; extra posted fields are ignored ----------
form = {"Title": f"ZZ printer {RUN}", "RequestType": "Bug", "Priority": "High", "Description": "It broke."}
EVIL = "x');alert(1);('.txt"
o, loc, _ = post("a1", "/Portal/Create", {**form, "CompanyId": CID["B"], "ClientName": "Hacked", "AssignedToUserId": 1, "Status": "Completed", "Remarks": "Hacked"},
                 "/Portal/Create", [("Files", EVIL, "log text")])
T = tid(loc); check("client raises a ticket", T is not None, f"{o} {loc}")
_, _, b = get("a1", loc); check("confirmation shows the real ticket code", f"Ticket {sql(f'SELECT RequestCode FROM dbo.ClientRequests WHERE Id = {T}')} was sent" in b)
check("company, status and assignee come from the server",
      sql(f"SELECT CONCAT(CompanyId, '|', ClientName, '|', Status, '|', AssignedToUserId, '|', Remarks) FROM dbo.ClientRequests WHERE Id = {T}") == f"{CID['A']}|{NAME['A']}|Open||")
check("SLA due date is set from the priority", sql(f"SELECT DATEDIFF(HOUR, RequestDate, SlaDueDate) FROM dbo.ClientRequests WHERE Id = {T}") == "24")
n = sql("SELECT COUNT(*) FROM dbo.ClientRequests")
_, _, b = post("a1", "/Portal/Create", form, "/Portal/Create", [("Files", "bad.exe", "x")]); check("bad file type is reported", "not allowed" in b)
_, _, b = post("a1", "/Portal/Create", {**form, "Priority": "Mega"}, "/Portal/Create"); check("unknown priority refused", "Choose a priority" in b)
check("refused forms created nothing", sql("SELECT COUNT(*) FROM dbo.ClientRequests") == n)
ATT = int(sql(f"SELECT Id FROM dbo.RequestAttachments WHERE RequestId = {T}"))
D, SD = f"/Portal/Details/{T}", f"/ClientRequests/Details/{T}"

# ---------- isolation ----------
o, _, b = get("a2", D); check("colleague sees the ticket", o == "ok" and form["Title"] in b, o)
_, _, b = get("a2", "/Portal"); check("colleague sees it in the list", form["Title"] in b)
_, _, b = get("b1", "/Portal?view=all"); check("other company does not see it in the list", form["Title"] not in b)
_, _, b = get("b1", f"/Portal?view=all&search={T}"); check("other company cannot find it by number", D not in b)
o, _, _ = get("b1", D); check("other company cannot open it", o == "notfound", o)
o, _, _ = get("b1", f"/Portal/Download/{T}?attachmentId={ATT}"); check("other company cannot download its file", o == "notfound", o)
o, _, b = get("a2", f"/Portal/Download/{T}?attachmentId={ATT}"); check("colleague downloads the file", o == "ok" and "log text" in b, o)
o, _, _ = post("b1", f"/Portal/Reply/{T}", {"body": "intruder"}, "/Portal/Create"); check("other company cannot reply", o == "notfound", o)
o, _, _ = post("b1", f"/Portal/Upload/{T}", {}, "/Portal/Create", [("file", "i.txt", "i")]); check("other company cannot upload", o == "notfound", o)
o, loc, _ = post("b1", "/Portal/Create", {**form, "Title": f"ZZ B ticket {RUN}"}, "/Portal/Create"); TB = tid(loc)
o, _, _ = get("b1", f"/Portal/Download/{TB}?attachmentId={ATT}"); check("file id cannot be borrowed through an own ticket", o == "notfound", o)
for act in (f"UpdateStatus/{T}?status=Completed", f"AddComment/{T}", f"UploadAttachment/{T}", f"DeleteAttachment/{T}?attachmentId={ATT}", f"Assign/{T}", f"Archive/{T}"):
    o, _, _ = post("a1", f"/ClientRequests/{act}", {"body": "x"}, D); check(f"client blocked from staff action {act.split('/')[0]}", o == "denied", o)

# ---------- round trip with staff ----------
_, _, b = get("manager", "/ClientRequests"); check("staff list shows the ticket as raised by client", form["Title"] in b and "Raised by client" in b)
_, _, b = get("admin", SD); handlers = " ".join(H.unescape(x) for x in re.findall(r'onsubmit="([^"]*)"', b))
check("file name does not reach inline script", "alert(1)" not in handlers, handlers)
post("a1", f"/Portal/Reply/{T}", {"body": "client first"}, D)
check("client reply is not counted as first response", sql(f"SELECT ISNULL(CONVERT(varchar, FirstResponseDate), 'none') FROM dbo.ClientRequests WHERE Id = {T}") == "none")
post("manager", f"/ClientRequests/AddComment/{T}", {"body": "SECRET-INTERNAL", "isInternal": "true"}, SD)
post("manager", f"/ClientRequests/AddComment/{T}", {"body": "PUBLIC-ANSWER"}, SD)
sql(f"UPDATE dbo.ClientRequests SET Remarks = 'SECRET-REMARK' WHERE Id = {T}")
post("manager", f"/ClientRequests/UpdateStatus/{T}?status=Waiting%20for%20Client", {}, SD)
_, _, b = get("a1", D)
check("client sees the public answer", "PUBLIC-ANSWER" in b)
check("client never sees internal notes or remarks", "SECRET-" not in b)
check("client sees no audit trail, assignee or SLA", not re.search(r"Audit Trail|Assignee|SLA|Reporting Manager", b))
_, _, b = get("a1", "/Portal?view=waiting"); check("ticket is under 'Waiting for you'", form["Title"] in b)
post("a1", f"/Portal/Reply/{T}", {"body": "here you go", "isInternal": "true"}, D)
check("client reply moves it to In Progress", sql(f"SELECT Status FROM dbo.ClientRequests WHERE Id = {T}") == "In Progress")
check("client reply is never internal", sql(f"SELECT COUNT(*) FROM dbo.RequestComments WHERE RequestId = {T} AND UserId = {A1ID} AND IsInternal = 1") == "0")
post("a1", f"/Portal/Upload/{T}", {}, D, [("file", "more.txt", "more")])
check("client adds a file", sql(f"SELECT COUNT(*) FROM dbo.RequestAttachments WHERE RequestId = {T}") == "2")
o, _, _ = post("manager", f"/ClientRequests/Assign/{T}", {"assigneeId": A1ID}, SD); check("client cannot be made assignee", o == "http400", o)
post("manager", f"/ClientRequests/UpdateStatus/{T}?status=Completed", {}, SD)
post("a1", f"/Portal/Reply/{T}", {"body": "LATE"}, D)
check("no reply on a closed ticket", sql(f"SELECT COUNT(*) FROM dbo.RequestComments WHERE RequestId = {T} AND Body = 'LATE'") == "0")

# ---------- staff form and linking ----------
staff = {"Title": f"ZZ staff {RUN}", "RequestType": "Bug", "Priority": "Low", "Status": "Open", "Description": "d"}
_, _, b = post("agent", "/ClientRequests/Create", staff, "/ClientRequests/Create"); check("staff must give a company or a name", "Choose a company, or type" in b)
_, loc, _ = post("agent", "/ClientRequests/Create", {**staff, "CompanyId": CID["A"]}, "/ClientRequests/Create"); T2 = tid(loc)
o, _, b = get("a1", f"/Portal/Details/{T2}"); check("ticket logged by staff for the company is visible", o == "ok", o)
old = f"ZZ Old {RUN}"
_, loc, _ = post("agent", "/ClientRequests/Create", {**staff, "ClientName": old}, "/ClientRequests/Create"); T3 = tid(loc)
o, _, _ = get("a1", f"/Portal/Details/{T3}"); check("unlinked ticket is hidden from clients", o == "notfound", o)
edit = {**staff, "Id": T3, "ClientName": old, "CompanyId": CID["A"]}
post("agent", f"/ClientRequests/Edit/{T3}", edit, f"/ClientRequests/Edit/{T3}")
check("agent cannot link a ticket while editing", sql(f"SELECT ISNULL(CompanyId, 0) FROM dbo.ClientRequests WHERE Id = {T3}") == "0")
o, _, _ = post("manager", "/Companies/Link", {"clientName": old, "companyId": CID["A"]}, "/ClientRequests"); check("manager cannot bulk link", o == "denied", o)
post("admin", "/Companies/Link", {"clientName": old, "companyId": CID["A"]}, "/Companies")
o, _, _ = get("a1", f"/Portal/Details/{T3}"); check("linked ticket becomes visible", o == "ok", o)
check("original client name is kept", sql(f"SELECT ClientName FROM dbo.ClientRequests WHERE Id = {T3}") == old)
_, _, b = get("manager", f"/ClientRequests?view=all&companyId={CID['B']}"); check("company filter works", f"ZZ B ticket {RUN}" in b and form["Title"] not in b)
_, _, b = post("manager", f"/ClientRequests/Edit/{T}", {**staff, "Id": T, "ClientName": "x"}, f"/ClientRequests/Edit/{T}"); check("client-raised ticket cannot lose its company", "must stay linked" in b)
post("manager", f"/ClientRequests/Archive/{T2}", {}, f"/ClientRequests/Details/{T2}")
o, _, _ = get("a1", f"/Portal/Details/{T2}"); check("archived ticket leaves the portal", o == "notfound", o)

# ---------- client accounts stay out of managers' hands, and cannot become staff ----------
sql(f"UPDATE dbo.Users SET CreatedByUserId = (SELECT Id FROM dbo.Users WHERE Username = 'zz{RUN}_manager') WHERE Id = {A1ID}")
for p in (f"/Users/Edit/{A1ID}",):
    o, _, _ = get("manager", p); check("manager cannot edit a client account", o == "denied", o)
o, _, _ = post("manager", "/Users/ResetPassword", {"id": A1ID, "newPassword": "Hijacked1!"}, "/Users"); check("manager cannot reset a client password", o == "denied", o)
_, _, b = get("manager", "/Users"); check("manager's roster has no clients", a1 not in b)
_, _, b = post("admin", f"/Users/Edit/{A1ID}", {**user_form("a1", Role="Agent"), "Id": A1ID, "Password": ""}, f"/Users/Edit/{A1ID}")
check("client cannot be turned into staff", "cannot become a staff account" in b and sql(f"SELECT Role FROM dbo.Users WHERE Id = {A1ID}") == "Client")

# ---------- export ----------
def sheet(who, path):
    """All text in the workbook. L.req decodes bodies as text, so open the file directly."""
    with S[who].open(urllib.request.Request(L.BASE + path)) as r: data = r.read()
    z = zipfile.ZipFile(io.BytesIO(data))
    return H.unescape(" ".join(z.read(n).decode("utf-8") for n in z.namelist() if n.endswith(".xml")))
ALLX, ARCH = "/ClientRequests/ExportToExcel?view=all", "/ClientRequests/ExportToExcel?archived=true"
own, other, archived = form["Title"], f"ZZ B ticket {RUN}", f"ZZ arch {RUN}"
sql(f"UPDATE dbo.ClientRequests SET Title = '{archived}' WHERE Id = {T2}")
x = sheet("a1", "/Portal/Export"); check("client export has own tickets, closed ones included", own in x)
check("client export has no other company, archived ticket or remarks", other not in x and archived not in x and "SECRET-" not in x and "Remarks" not in x)
check("client export has no assignee or SLA", "Assignee" not in x and "SLA" not in x)
x = sheet("b1", "/Portal/Export"); check("second company exports only its own", other in x and own not in x)
x = sheet("a1", f"/Portal/Export?companyId={CID['B']}&archived=true"); check("client cannot widen the export", other not in x and archived not in x)
x = sheet("manager", ALLX); check("manager export has all tickets and remarks", own in x and other in x and "SECRET-REMARK" in x)
x = sheet("viewer", ALLX); check("viewer export has tickets but no remarks", own in x and "SECRET-" not in x and "Remarks" not in x)
x = sheet("agent", ALLX); check("agent export has only their tickets", staff["Title"] in x and own not in x and other not in x)
check("only managers export archived tickets", archived in sheet("manager", ARCH) and archived not in sheet("viewer", ARCH) and archived not in sheet("agent", ARCH))
for who in ("admin", "manager", "agent", "viewer", "a1"):
    _, _, b = get(who, "/Account/Profile"); check(f"{who} has one Export All link, in the profile menu", len(re.findall(r"</i> Export All", b)) == 1 and "Export All" not in (b.split("fms-sub-links")[1].split("</ul>")[0] if "fms-sub-links" in b else ""))

# ---------- adding accounts that already exist ----------
uid = lambda name: sql(f"SELECT Id FROM dbo.Users WHERE Username = 'zz{RUN}_{name}'")
AG, MG, AD = uid("agent"), uid("manager"), uid("admin")
ADD = f"/Companies/AddUser/{CID['B']}"
o, _, _ = get("manager", ADD); check("manager cannot open Add user to company", o == "denied", o)
o, _, _ = post("manager", ADD, {"userId": AG}, "/Users"); check("manager cannot add an existing user", o == "denied", o)
_, _, b = get("admin", ADD); values = re.findall(r'<option value="(\d+)"', b)
check("list offers agents and other clients, not admins or managers", AG in values and A1ID in values and MG not in values and AD not in values)
for who, i in (("admin", AD), ("manager", MG)):
    post("admin", ADD, {"userId": i}, ADD); check(f"{who} account is refused", sql(f"SELECT ISNULL(CompanyId, 0) FROM dbo.Users WHERE Id = {i}") == "0")
_, loc, _ = post("agent", "/ClientRequests/Create", {**staff, "Title": f"ZZ agent work {RUN}", "ClientName": f"ZZ Nobody {RUN}"}, "/ClientRequests/Create"); T4 = tid(loc)
post("agent", f"/ClientRequests/AddComment/{TB}", {"body": "x"}, "/ClientRequests")
sql(f"UPDATE dbo.ClientRequests SET AssignedToUserId = {AG} WHERE Id IN ({T4}, {T}); "
    f"UPDATE dbo.ClientRequests SET RequestDate = DATEADD(MINUTE, -5, RequestDate) WHERE Id = {T4}; "
    f"INSERT INTO dbo.RequestComments (RequestId, UserId, Body, IsInternal, CreatedDate) VALUES ({TB}, {AG}, 'OLD-STAFF-REPLY', 0, DATEADD(MINUTE, -5, SYSDATETIME())); "
    f"INSERT INTO dbo.UserPermissions (UserId, Permission) VALUES ({AG}, 'SlaGenerator')")
_, _, b = post("admin", f"/Users/Edit/{AG}", {**user_form("agent", Role="Client", CompanyId=CID["B"]), "Id": AG, "Password": ""}, f"/Users/Edit/{AG}")
check("Edit User points to Client Companies", "open Client Companies" in b)
o, loc, _ = post("admin", ADD, {"userId": AG}, ADD); check("admin adds an existing staff account", loc == "/Companies", f"{o} {loc}")
check("account is a client of the company, without team or manager",
      sql(f"SELECT CONCAT(Role, '|', CompanyId, '|', TeamId, '|', ManagerUserId) FROM dbo.Users WHERE Id = {AG}") == f"Client|{CID['B']}||")
check("feature permissions are removed", sql(f"SELECT COUNT(*) FROM dbo.UserPermissions WHERE UserId = {AG}") == "0")
check("open ticket is unassigned, closed ticket keeps its assignee",
      sql(f"SELECT CONCAT((SELECT ISNULL(AssignedToUserId, 0) FROM dbo.ClientRequests WHERE Id = {T4}), '|', (SELECT AssignedToUserId FROM dbo.ClientRequests WHERE Id = {T}))") == f"0|{AG}")
o, _, _ = get("agent", "/ClientRequests"); check("old staff session ends", o == "login", o)
st, loc = sign_in("agent", f"zz{RUN}_agent"); check("same password opens the portal", loc.startswith("/Portal"), loc)
o, _, _ = get("agent", "/ClientRequests"); check("former agent has no staff pages", o == "denied", o)
o, _, _ = get("agent", f"/Portal/Details/{T4}"); check("former agent cannot open their old staff ticket", o == "notfound", o)
_, _, b = get("agent", f"/Portal/Details/{TB}"); i = b.find("OLD-STAFF-REPLY")
check("old staff reply is still marked as support", i > 0 and "FMS Tech Support" in b[b.rfind("comment-card", 0, i):i])
_, _, b = get("admin", f"/ClientRequests/Details/{T4}"); check("old staff ticket is not marked raised by client", "Raised by client" not in b)
o, loc, _ = post("admin", f"/ClientRequests/Edit/{T4}", {**staff, "Id": T4, "ClientName": f"ZZ Nobody {RUN}"}, f"/ClientRequests/Edit/{T4}"); check("old staff ticket can still be edited", "/Details/" in loc, f"{o} {loc}")
_, loc, _ = post("agent", "/Portal/Create", {**form, "Title": f"ZZ new client {RUN}"}, "/Portal/Create")
_, _, b = get("admin", f"/ClientRequests/Details/{tid(loc)}"); check("their new ticket is marked raised by client", "Raised by client" in b)
a2id = uid("a2")
post("admin", ADD, {"userId": a2id}, ADD)
st, loc = sign_in("a2", a2, PW + "x"); o, _, _ = get("a2", D); check("moved client loses the old company's tickets", o == "notfound", o)
o, _, _ = get("a2", f"/Portal/Details/{TB}"); check("moved client sees the new company's tickets", o == "ok", o)

# ---------- deactivating the company ----------
post("admin", f"/Companies/Edit/{CID['A']}", {"Id": CID["A"], "Name": NAME["A"], "IsActive": "false"}, f"/Companies/Edit/{CID['A']}")
o, _, _ = get("a1", "/Portal"); check("deactivating the company ends open sessions", o == "login", o)
st, loc = sign_in("a1", a1); check("its users cannot sign in", st == 200, f"{st} {loc}")
o, _, _ = get("b1", "/Portal"); check("other companies are not affected", o == "ok", o)
o, loc, _ = post("b1", "/Account/Logout", {}, "/Portal"); check("client can sign out", "Login" in loc, f"{o} {loc}")

print(f"\nSUMMARY {total - fails} pass / {fails} fail (run {RUN})")
sys.exit(1 if fails else 0)
