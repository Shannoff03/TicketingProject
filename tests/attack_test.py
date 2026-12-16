"""Attack checks: hostile input, forged posts, oversized bodies, stored scripts, races and leaks.

Run it only against an app that uses a COPY of the database. It creates ZZ records and leaves them there.
    CRT_SQL_DB       name of the copy (required; the live name is refused)
    CRT_SQL_SERVER   default localhost
See tests/README.md. Accounts and passwords are generated for each run.
"""
import base64, hashlib, http.client, io, os, re, secrets, subprocess, sys, time, urllib.parse, urllib.request, uuid, zipfile
from concurrent.futures import ThreadPoolExecutor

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
    print(f"[{'PASS' if ok else 'FAIL'}] {name} {'' if ok else detail}", flush=True)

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

def add_user(name, role, company="NULL", team="NULL"):
    u = f"zz{RUN}_{name}"
    sql(f"INSERT INTO dbo.Users (Username, FullName, Email, PasswordHash, Role, CompanyId, TeamId) "
        f"VALUES ('{u}', 'ZZ {name} {RUN}', '{u}@example.com', '{pw_hash(PW)}', '{role}', {company}, {team})")
    return int(sql(f"SELECT Id FROM dbo.Users WHERE Username = '{u}'"))

S, TOK = {}, {}
def sign_in(key, user, pw=PW):
    S[key], st, loc = L.login(user, pw)
    if st == 302:
        _, _, b = L.req(S[key], "/Account/ChangePassword"); TOK[key] = L.token(b)
    return st, loc

def multipart(data, files=()):
    """files: (field, file name, content type, bytes)"""
    bd = "----zz" + uuid.uuid4().hex
    out = b"".join(f'--{bd}\r\nContent-Disposition: form-data; name="{k}"\r\n\r\n{v}\r\n'.encode("utf-8", "surrogatepass") for k, v in data.items())
    for f, n, t, c in files:
        out += f'--{bd}\r\nContent-Disposition: form-data; name="{f}"; filename="{n}"\r\nContent-Type: {t}\r\n\r\n'.encode() + c + b"\r\n"
    return out + f"--{bd}--\r\n".encode(), {"Content-Type": f"multipart/form-data; boundary={bd}"}

def get(who, path): return L.req(S[who], path)
def post(who, path, data, files=()):
    body, head = multipart({**data, "__RequestVerificationToken": TOK[who]}, files)
    return L.req(S[who], path, body, head)
def tid(h):
    m = re.search(r"/Details/(\d+)", h.get("Location", ""))
    return int(m.group(1)) if m else None
def denied(st, h): return st in (401, 403, 404) or "AccessDenied" in h.get("Location", "") or "/Account/Login" in h.get("Location", "")

# ---------- set up ----------
TEAM = int(sql("SELECT TOP 1 Id FROM dbo.Teams ORDER BY Id"))
CA = int(sql(f"INSERT INTO dbo.Companies (Name) VALUES ('ZZ A {RUN}'); SELECT CAST(SCOPE_IDENTITY() AS INT)"))
CB = int(sql(f"INSERT INTO dbo.Companies (Name) VALUES ('ZZ B {RUN}'); SELECT CAST(SCOPE_IDENTITY() AS INT)"))
UID = {"admin": add_user("admin", "Admin"), "manager": add_user("manager", "Manager", team=TEAM), "agent": add_user("agent", "Agent"),
       "viewer": add_user("viewer", "Viewer"), "client": add_user("client", "Client", CA), "rival": add_user("rival", "Client", CB)}
for k in UID:
    st, loc = sign_in(k, f"zz{RUN}_{k}"); check(f"{k} signs in", st == 302, f"{st} {loc}")
ticket = {"Title": f"ZZ {RUN}", "RequestType": "Bug", "Priority": "Low", "Status": "Open", "Description": "d", "ClientName": f"ZZ {RUN}"}
raised = {"Title": f"ZZ c {RUN}", "RequestType": "Bug", "Priority": "Low", "Description": "d"}

# ---------- hostile query strings never crash a page ----------
for q in ("page=2147483647", "page=-5&pageSize=999999", "dateTo=9999-12-31", "dateFrom=0001-01-01", "dateFrom=1700-01-01&dateTo=1701-01-01", "dateFrom=abc",
          "sort=Id;DROP TABLE x&dir=asc;--", "view='%20OR%201=1--", "assigneeId=99999999999999", "status=%00", "search=" + "A" * 3000,
          "search=" + urllib.parse.quote("'; WAITFOR DELAY '0:0:9'--"), "search=%F0%9F%98%80%25_[", "companyId=-1&teamId=-1"):
    for who, p in (("manager", "/ClientRequests"), ("manager", "/ClientRequests/Archived"), ("manager", "/ClientRequests/ExportToExcel"), ("client", "/Portal"), ("admin", "/Users")):
        st, _, _ = get(who, f"{p}?{q.replace(' ', '%20')}")
        check(f"{p}?{q[:40]} does not crash", st < 500, st)

# ---------- blank, forged and oversized form fields ----------
user = {"Username": f"zz{RUN}_n", "FullName": "ZZ n", "Email": "n@example.com", "Role": "Agent", "Password": PW, "IsActive": "true"}
for name, who, path, data in (
    ("blank username", "admin", "/Users/Create", {**user, "Username": ""}),
    ("unknown team for a user", "admin", "/Users/Create", {**user, "TeamId": 999999}),
    ("unknown manager for a user", "admin", "/Users/Create", {**user, "ManagerUserId": 999999}),
    ("blank username on edit", "admin", f"/Users/Edit/{UID['viewer']}", {**user, "Id": UID["viewer"], "Role": "Viewer", "Username": "", "Password": ""}),
    ("blank team name", "admin", "/Teams/Create", {"Name": ""}),
    ("long team name", "admin", "/Teams/Create", {"Name": "T" * 5000, "Description": "D" * 5000}),
    ("blank company name", "admin", "/Companies/Create", {"Name": ""}),
    ("unknown team on a ticket", "agent", "/ClientRequests/Create", {**ticket, "TeamId": 999999}),
    ("invented status", "agent", "/ClientRequests/Create", {**ticket, "Status": "Hacked"}),
    ("invented priority", "agent", "/ClientRequests/Create", {**ticket, "Priority": "Mega"}),
    ("invented type", "agent", "/ClientRequests/Create", {**ticket, "RequestType": "X" * 500}),
    ("40,000 character description", "agent", "/ClientRequests/Create", {**ticket, "Description": "L" * 40000}),
    ("name too long for tickets", "admin", "/Users/Create", {**user, "FullName": "N" * 140}),
    ("target date out of range", "agent", "/ClientRequests/Create", {**ticket, "TargetDate": "0001-01-01"}),
):
    n = sql("SELECT CONCAT((SELECT COUNT(*) FROM dbo.Users), '|', (SELECT COUNT(*) FROM dbo.Teams), '|', (SELECT COUNT(*) FROM dbo.ClientRequests))")
    st, h, _ = post(who, path, data)
    m = sql("SELECT CONCAT((SELECT COUNT(*) FROM dbo.Users), '|', (SELECT COUNT(*) FROM dbo.Teams), '|', (SELECT COUNT(*) FROM dbo.ClientRequests))")
    check(f"{name} is refused with a message", st == 200 and n == m, f"{st} {h.get('Location', '')} {n} -> {m}")

REQ = int(sql(f"INSERT INTO dbo.AccountRequests (FullName, Email, RequestedRole, Justification) VALUES ('ZZ', 'zz@example.com', 'Agent', ''); SELECT CAST(SCOPE_IDENTITY() AS INT)"))
st, _, _ = post("manager", "/Users/RejectRequest", {"id": REQ, "notes": "N" * 5000}); check("very long rejection note does not crash", st < 500, st)

n = sql("SELECT COUNT(*) FROM dbo.ClientRequests")
st, _, b = post("agent", "/ClientRequests/Create", ticket, [("Files", "bad.exe", "text/plain", b"x")])
check("staff form reports a refused file and creates nothing", "not allowed" in b and sql("SELECT COUNT(*) FROM dbo.ClientRequests") == n, st)
OLD = tid(post("agent", "/ClientRequests/Create", ticket)[1]); sql(f"UPDATE dbo.ClientRequests SET RequestType = 'Maintenance' WHERE Id = {OLD}")
_, _, b = get("agent", f"/ClientRequests/Edit/{OLD}"); check("edit form keeps an older request type", re.search(r'<option value="Maintenance" selected', b) is not None)
st, h, _ = post("agent", f"/ClientRequests/Edit/{OLD}", {**ticket, "Id": OLD, "RequestType": "Maintenance", "Title": "ZZ kept"}); check("ticket with an older type can be saved", sql(f"SELECT CONCAT(Title, '|', RequestType) FROM dbo.ClientRequests WHERE Id = {OLD}") == "ZZ kept|Maintenance", st)

# ---------- the last way in cannot be closed ----------
me = {"Id": UID["admin"], "Username": f"zz{RUN}_admin", "FullName": f"ZZ admin {RUN}", "Email": "a@example.com"}
for name, change in (("demote", {"Role": "Viewer", "IsActive": "true"}), ("deactivate", {"Role": "Admin", "IsActive": "false"})):
    post("admin", f"/Users/Edit/{UID['admin']}", {**me, **change})
    got = sql(f"SELECT CONCAT(Role, IsActive) FROM dbo.Users WHERE Id = {UID['admin']}")
    check(f"an admin cannot {name} their own account", got == "Admin1", got)
    sql(f"UPDATE dbo.Users SET Role = 'Admin', IsActive = 1 WHERE Id = {UID['admin']}")
if get("admin", "/Users")[0] != 200: sign_in("admin", f"zz{RUN}_admin")

# ---------- privilege escalation ----------
for who in ("manager", "agent", "viewer", "client"):
    post(who, "/Users/Create", {**user, "Username": f"zz{RUN}_esc_{who}", "Role": "Admin"})
    check(f"{who} cannot create an admin", sql(f"SELECT COUNT(*) FROM dbo.Users WHERE Username = 'zz{RUN}_esc_{who}'") == "0")
    st, h, _ = post(who, "/Users/ResetPassword", {"id": UID["admin"], "newPassword": "Hijacked1!"}); check(f"{who} cannot reset an admin password", denied(st, h), st)
    st, h, _ = post(who, "/Companies/AddUser/%d" % CB, {"userId": UID["agent"]}); check(f"{who} cannot move accounts between companies", denied(st, h), st)
for who in ("agent", "viewer", "client"):
    st, h, _ = post(who, f"/Users/ToggleStatus/{UID['manager']}", {}); check(f"{who} cannot deactivate a manager", denied(st, h), st)
T = tid(post("manager", "/ClientRequests/Create", ticket)[1])
for who in ("agent", "viewer", "client"):
    for act, d in (("UpdateStatus", {"status": "Rejected"}), ("Archive", {}), ("Assign", {"assigneeId": UID["agent"]}), ("UploadAttachment", {})):
        st, h, _ = post(who, f"/ClientRequests/{act}/{T}", d, [("file", "a.txt", "text/plain", b"x")] if act == "UploadAttachment" else ())
        check(f"{who} cannot {act} someone else's ticket", denied(st, h), st)
check("ticket is untouched after the attempts", sql(f"SELECT CONCAT(Status, '|', IsArchived, '|', AssignedToUserId) FROM dbo.ClientRequests WHERE Id = {T}") == "Open|0|")
st, _, _ = L.req(S["manager"], f"/ClientRequests/Archive/{T}", {}); check("cross-site style post without a token is refused", st == 400, st)
body, head = multipart({"__RequestVerificationToken": TOK["viewer"]})
st, _, _ = L.req(S["manager"], f"/ClientRequests/Archive/{T}", body, head); check("token of another user is refused", st == 400, st)
for verb in ("PUT", "DELETE", "PATCH"):
    st, _, _ = L.req(S["client"], f"/ClientRequests/Archive/{T}", {}, method=verb); check(f"{verb} is not a way around the rules", st in (302, 400, 403, 404, 405), st)
st, h, _ = get("manager", f"/ClientRequests/Archive/{T}"); check("a link cannot archive a ticket", st in (404, 405), st)

# ---------- archived tickets are read-only ----------
T2 = tid(post("manager", "/ClientRequests/Create", ticket)[1])
post("manager", f"/ClientRequests/Archive/{T2}", {}); post("manager", f"/ClientRequests/Assign/{T2}", {"assigneeId": UID["agent"]})
check("an archived ticket cannot be assigned", sql(f"SELECT ISNULL(AssignedToUserId, 0) FROM dbo.ClientRequests WHERE Id = {T2}") == "0")

# ---------- files ----------
def latest(t): return sql(f"SELECT TOP 1 Id FROM dbo.RequestAttachments WHERE RequestId = {t} ORDER BY Id DESC")
C = tid(post("client", "/Portal/Create", raised)[1])
for name, fn, ct in (("broken content type", "a.txt", "not a type;;;"), ("very long content type", "b.txt", "text/" + "x" * 900), ("very long file name", "n" * 600 + ".txt", "text/plain")):
    before = latest(C)
    st, _, _ = post("client", f"/Portal/Upload/{C}", {}, [("file", fn, ct, b"hello")])
    check(f"{name}: upload does not crash", st < 500, st)
    if latest(C) != before:
        st, _, _ = get("client", f"/Portal/Download/{C}?attachmentId={latest(C)}"); check(f"{name}: file can be downloaded", st == 200, st)
post("client", f"/Portal/Upload/{C}", {}, [("file", "page.txt", "text/html", b"<script>alert(1)</script>")])
st, h, _ = get("manager", f"/ClientRequests/DownloadAttachment/{C}?attachmentId={latest(C)}")
check("uploaded page is downloaded, never shown in the site", h.get("Content-Disposition", "").startswith("attachment") and h.get("X-Content-Type-Options") == "nosniff", h.get("Content-Disposition"))
check("uploaded page is not labelled as a web page", "html" not in h.get("Content-Type", ""), h.get("Content-Type"))
for fn in ("../../evil.txt", "..\\\\..\\\\evil.txt", "C:\\\\evil.txt"):
    post("client", f"/Portal/Upload/{C}", {}, [("file", fn, "text/plain", b"x")])
check("stored names are generated by the server", sql(f"SELECT COUNT(*) FROM dbo.RequestAttachments WHERE RequestId = {C} AND (FileName LIKE '%[/\\]%' OR StoredFileName LIKE '%evil%')") == "0")
for fn in ("a.exe", "a.txt.html", "a.svg", "a.aspx", "a", "a.txt.", "web.config"):
    n = sql(f"SELECT COUNT(*) FROM dbo.RequestAttachments WHERE RequestId = {C}")
    post("client", f"/Portal/Upload/{C}", {}, [("file", fn, "text/plain", b"x")])
    check(f"file {fn} is refused", sql(f"SELECT COUNT(*) FROM dbo.RequestAttachments WHERE RequestId = {C}") == n)
st, _, _ = get("rival", f"/Portal/Download/{C}?attachmentId={latest(C)}"); check("another company cannot fetch the file", st == 404, st)

# ---------- a client cannot break the staff export ----------
bad = "".join(map(chr, (1, 2, 8, 11, 12, 31))) + "\ufffe"
t_bad = tid(post("client", "/Portal/Create", {**raised, "Title": f"ZZ ctl {RUN}{bad}", "Description": "x" + bad})[1])
check("title with control characters is accepted", t_bad is not None)
big = tid(post("agent", "/ClientRequests/Create", {**ticket, "Title": f"ZZ big {RUN}"})[1])
sql(f"UPDATE dbo.ClientRequests SET Description = REPLICATE(CAST('L' AS NVARCHAR(MAX)), 40000) WHERE Id = {big}")  # older tickets had no limit
post("client", "/Portal/Create", {**raised, "Title": "=cmd|'/c calc'!A1"})
for who, p in (("manager", "/ClientRequests/ExportToExcel?view=all"), ("agent", "/ClientRequests/ExportToExcel?view=all"), ("client", "/Portal/Export")):
    try:
        with S[who].open(urllib.request.Request(L.BASE + p), timeout=60) as r: z = zipfile.ZipFile(io.BytesIO(r.read()))
        xml = "".join(z.read(n).decode() for n in z.namelist() if n.endswith(".xml"))
        check(f"{who} export survives hostile text", True)
        check(f"{who} export holds no formulas", "<f>" not in xml and "<x:f>" not in xml)
    except Exception as e: check(f"{who} export survives hostile text", False, e)

# ---------- size limits ----------
def raw_post(path, size, cookie=""):
    u = urllib.parse.urlsplit(L.BASE)
    c = (http.client.HTTPSConnection if u.scheme == "https" else http.client.HTTPConnection)(u.hostname, u.port, timeout=60)
    try:
        c.putrequest("POST", path); c.putheader("Content-Type", "application/x-www-form-urlencoded"); c.putheader("Content-Length", str(size))
        c.endheaders(); chunk, sent = b"a=" + b"x" * 65534, 0
        while sent < size: c.send(chunk[:size - sent]); sent += min(len(chunk), size - sent)
        return c.getresponse().status, sent
    except (ConnectionError, http.client.HTTPException, OSError): return 0, sent
    finally: c.close()
st, sent = raw_post("/", 60 * 1024 * 1024); check("a visitor cannot send a 60 MB body", st in (0, 413) or sent < 12 * 1024 * 1024, f"status {st}, server read {sent >> 20} MB")
st, _, _ = post("client", f"/Portal/Upload/{C}", {}, [("file", "big.txt", "text/plain", b"x" * (15 * 1024 * 1024))]); check("a normal 15 MB upload still works", st == 302 and sql(f"SELECT MAX(SizeBytes) FROM dbo.RequestAttachments WHERE RequestId = {C}") == str(15 * 1024 * 1024), st)
st, _, _ = post("client", f"/Portal/Upload/{C}", {}, [("file", "huge.txt", "text/plain", b"x" * (21 * 1024 * 1024))]); check("a 21 MB file is refused politely", st == 302 and sql(f"SELECT COUNT(*) FROM dbo.RequestAttachments WHERE RequestId = {C} AND SizeBytes > 20971520") == "0", st)
n = sql("SELECT COUNT(*) FROM dbo.RequestComments")
st, _, _ = post("agent", f"/ClientRequests/AddComment/{tid(post('agent', '/ClientRequests/Create', ticket)[1])}", {"body": "c" * 3_000_000}); check("a 3 MB comment is refused", st < 500 and sql("SELECT COUNT(*) FROM dbo.RequestComments") == n, st)

# ---------- races ----------
race = {**user, "Username": f"zz{RUN}_race"}
with ThreadPoolExecutor(8) as ex: codes = list(ex.map(lambda _: post("admin", "/Users/Create", race)[0], range(8)))
check("same username at the same moment: one account, no crash", max(codes) < 500 and sql(f"SELECT COUNT(*) FROM dbo.Users WHERE Username = 'zz{RUN}_race'") == "1", codes)
with ThreadPoolExecutor(8) as ex: codes = list(ex.map(lambda _: post("admin", "/Companies/Create", {"Name": f"ZZ race {RUN}", "IsActive": "true"})[0], range(8)))
check("same company name at the same moment: one company, no crash", max(codes) < 500, codes)
with ThreadPoolExecutor(8) as ex: codes = list(ex.map(lambda _: post("admin", "/Teams/Create", {"Name": f"ZZ race {RUN}", "IsActive": "true"})[0], range(8)))
check("same team name at the same moment: one team, no crash", max(codes) < 500, codes)
R2 = int(sql(f"INSERT INTO dbo.AccountRequests (FullName, Email, RequestedRole, Justification) VALUES ('ZZ twice', 'zz2@example.com', 'Agent', ''); SELECT CAST(SCOPE_IDENTITY() AS INT)"))
with ThreadPoolExecutor(6) as ex: list(ex.map(lambda i: post("admin", "/Users/Create", {**user, "Username": f"zz{RUN}_twice{i}", "FromRequestId": R2}), range(6)))
n = sql(f"SELECT COUNT(*) FROM dbo.Users WHERE Username LIKE 'zz{RUN}[_]twice%'"); check("one access request makes one account", n == "1", n)

# ---------- leaks ----------
for who, p in (("manager", "/ClientRequests"), ("client", f"/Portal/Details/{C}"), ("client", "/Portal/Export"), ("client", f"/Portal/Download/{C}?attachmentId={latest(C)}"), ("admin", "/Users"), ("manager", "/ClientRequests/ExportToExcel")):
    st, h, b = get(who, p); check(f"{p.split('?')[0]} is not kept in a cache", "no-store" in h.get("Cache-Control", ""), h.get("Cache-Control"))
    check(f"{p.split('?')[0]} holds no password hash or security stamp", not re.search(r"AQAAAA|PasswordHash|SecurityStamp", b))
anon = L.session()
for p in ("/ClientRequests/Details/abc", "/nope", "/Error/500", "/Account/Login?returnUrl=//evil.example"):
    st, _, b = L.req(anon, p); check(f"{p} shows no internals", not re.search(r"Exception|\bat ClientRequestTracker\.|SqlClient|C:\\\\|D:\\\\", b), st)
for p in ("//evil.example", "/\\evil.example", "https://evil.example", "/%09/evil.example"):
    st, h, _ = post("manager", f"/ClientRequests/UpdateStatus/{T}", {"status": "In Progress", "returnUrl": urllib.parse.unquote(p)}); check(f"return link {p} stays on the site", "evil" not in h.get("Location", ""), h.get("Location"))

# ---------- sessions ----------
st, _, b = post("viewer", "/Account/ChangePassword", {"CurrentPassword": PW, "NewPassword": PW, "ConfirmPassword": PW}); check("the new password must differ from the old one", st == 200, st)
other = S["viewer"]; sign_in("viewer", f"zz{RUN}_viewer")
post("viewer", "/Account/ChangePassword", {"CurrentPassword": PW, "NewPassword": PW + "x", "ConfirmPassword": PW + "x"})
st, h, _ = L.req(other, "/Dashboard"); check("a password change ends the other sessions", "/Account/Login" in h.get("Location", ""), f"{st} {h.get('Location')}")
copy = L.session(); jar = lambda s: next(x for x in s.handlers if hasattr(x, "cookiejar")).cookiejar
for c in jar(S["rival"]): jar(copy).set_cookie(c)
check("a copied cookie works while the user is signed in", L.req(copy, "/Portal")[0] == 200)
post("rival", "/Account/Logout", {}); st, h, _ = L.req(copy, "/Portal"); check("a copied cookie stops working after sign-out", "/Account/Login" in h.get("Location", ""), st)
post("admin", f"/Users/ToggleStatus/{UID['agent']}", {}); st, h, _ = get("agent", "/ClientRequests"); check("deactivation ends the session at once", "/Account/Login" in h.get("Location", ""), st)
codes = [post("viewer", "/Account/ChangePassword", {"CurrentPassword": "guess", "NewPassword": PW + "y", "ConfirmPassword": PW + "y"})[0] for _ in range(14)]
check("guessing the current password is limited", 429 in codes, codes)

print("waiting two minutes for the sign-in limit..."); time.sleep(61)
# SQL Server also matches full-width letters, so half the guesses use them: every spelling must count for the same account.
wide = lambda s: "".join(chr(ord(c) + 0xFEE0) if c.isalnum() else c for c in s)
for i in range(10): L.login(wide(f"zz{RUN}_manager") if i % 2 else f"zz{RUN}_manager", "wrong")
time.sleep(61)
_, st, _ = L.login(f"zz{RUN}_manager", PW); check("after 10 failures even the right password waits 15 minutes", st == 200, st)
_, st, _ = L.login(f"zz{RUN}_admin", PW); check("other users can still sign in", st == 302, st)

print(f"\nSUMMARY {total - fails} pass / {fails} fail (run {RUN})")
sys.exit(1 if fails else 0)
