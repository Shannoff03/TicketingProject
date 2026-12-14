"""Full per-role test: Admin, Manager, Agent, Viewer.
Pages, actions, and visible buttons. Creates test tickets named 'ZZ ROLE TEST' (cleaned up by SQL afterwards)."""
import re, sys, uuid
sys.path.insert(0, ".")
import sec_test_lib as L

from sec_test_lib import env_pw
# zz_testadmin was a temporary account from 11 Dec; create it first, or point CRT_ROLE_ADMIN_USER at another admin.
import os
ACC = {"admin": (os.environ.get("CRT_ROLE_ADMIN_USER", "zz_testadmin"), env_pw("CRT_ROLE_ADMIN_PW")),
       "manager": ("manager", env_pw("CRT_MANAGER_PW")),
       "agent": ("employee", env_pw("CRT_EMPLOYEE_PW")), "viewer": ("viewer", env_pw("CRT_VIEWER_PW"))}
EMPLOYEE_ID, MANAGER_ID = 10, 9
res = []

def rec(role, area, name, ok, detail=""):
    res.append((role, area, name, ok))
    print(f"[{'PASS' if ok else 'FAIL'}] {role:7} {area:8} {name} {detail}")

def outcome(st, h):
    loc = h.get("Location", "")
    if st == 403 or "AccessDenied" in loc: return "denied"
    if "/Account/Login" in loc: return "login"
    if st == 404: return "notfound"
    if st in (200, 302): return "ok"
    return f"http{st}"

S = {}
for role, (u, pw) in ACC.items():
    op, st, loc = L.login(u, pw)
    ok = st == 302 and "Login" not in loc
    rec(role, "login", f"sign in as {u}", ok, f"-> {st} {loc}")
    S[role] = op

def get(role, path):
    st, h, b = L.req(S[role], path)
    return outcome(st, h), b

def post(role, path, data, page_for_token):
    _, _, html = L.req(S[role], page_for_token)
    data = dict(data); data["__RequestVerificationToken"] = L.token(html)
    st, h, b = L.req(S[role], path, data)
    return outcome(st, h), h.get("Location", "")

# ---------- 1. Page access matrix ----------
ALL = ["admin", "manager", "agent", "viewer"]; WORK = ["admin", "manager", "agent"]; MANAGE = ["admin", "manager"]; ADMIN = ["admin"]
PAGES = [("/", ALL), ("/Dashboard", ALL), ("/ClientRequests", ALL), ("/Account/Profile", ALL), ("/Account/HowToUse", ALL),
         ("/Account/ChangePassword", ALL), ("/ClientRequests/Create", WORK), ("/ClientRequests/Archived", MANAGE),
         ("/ClientRequests/ExportToExcel", MANAGE), ("/Users", MANAGE), ("/Users/Managers", MANAGE), ("/Users/Create", MANAGE),
         ("/Users/Requests", MANAGE), ("/Teams", MANAGE), ("/Teams/Create", ADMIN), ("/SlaGenerator", ADMIN), ("/SlaGenerator/Data", ADMIN)]
for path, allowed in PAGES:
    for role in ALL:
        o, _ = get(role, path)
        want = "ok" if role in allowed else "denied"
        rec(role, "page", f"{path} {'allowed' if want == 'ok' else 'blocked'}", o == want, f"(got {o})")

# ---------- 2. Ticket workflow ----------
tag = "ZZ ROLE TEST " + uuid.uuid4().hex[:6]
def create(role, title, assignee=None):
    d = {"ClientName": "ZZ Test Client", "Title": title, "RequestType": "Bug", "Priority": "Low", "Status": "Open", "Description": "Automated role test."}
    if assignee: d["AssignedToUserId"] = str(assignee)
    o, loc = post(role, "/ClientRequests/Create", d, "/ClientRequests/Create" if role in WORK else "/ClientRequests")
    m = re.search(r"/Details/(\d+)", loc)
    return o, (int(m.group(1)) if m else None)

o, T1 = create("admin", tag + " A", EMPLOYEE_ID)
rec("admin", "ticket", "create ticket assigned to agent", T1 is not None, f"id={T1}")
o, T2 = create("agent", tag + " B")
rec("agent", "ticket", "create own ticket", T2 is not None, f"id={T2}")
o, T3 = create("viewer", tag + " C")
rec("viewer", "ticket", "create ticket blocked", T3 is None and o == "denied", f"(got {o})")
o, T4 = create("manager", tag + " D")
rec("manager", "ticket", "create ticket", T4 is not None, f"id={T4}")
print("created ids:", T1, T2, T4)

D = f"/ClientRequests/Details/{T1}"
# view
for role in ALL:
    o, _ = get(role, D); rec(role, "ticket", "open ticket (agent is assignee)", o == "ok", f"(got {o})")
o, _ = get("agent", "/ClientRequests/Details/1")
rec("agent", "ticket", "cannot open someone else's ticket", o in ("denied", "notfound"), f"(got {o})")

# comment
for role in ALL:
    o, loc = post(role, f"/ClientRequests/AddComment/{T1}", {"body": f"comment by {role}"}, D)
    want = "denied" if role == "viewer" else "ok"
    rec(role, "action", f"comment {'allowed' if want == 'ok' else 'blocked'}", o == want, f"(got {o})")
# status
for role, status in [("agent", "In Progress"), ("manager", "Waiting for Client"), ("admin", "Open"), ("viewer", "Completed")]:
    o, _ = post(role, f"/ClientRequests/UpdateStatus/{T1}?status={status.replace(' ', '%20')}", {}, D)
    want = "denied" if role == "viewer" else "ok"
    rec(role, "action", f"change status {'allowed' if want == 'ok' else 'blocked'}", o == want, f"(got {o})")
o, _ = get("agent", f"/ClientRequests/Edit/{T1}"); rec("agent", "action", "edit own assigned ticket", o == "ok", f"(got {o})")
o, _ = get("viewer", f"/ClientRequests/Edit/{T1}"); rec("viewer", "action", "edit blocked", o == "denied", f"(got {o})")
o, _ = get("agent", "/ClientRequests/Edit/1"); rec("agent", "action", "edit someone else's ticket blocked", o in ("denied", "notfound"), f"(got {o})")

# upload (multipart)
def upload(role, tid):
    _, _, html = L.req(S[role], f"/ClientRequests/Details/{tid}")
    b = "----zz" + uuid.uuid4().hex
    body = (f"--{b}\r\nContent-Disposition: form-data; name=\"__RequestVerificationToken\"\r\n\r\n{L.token(html)}\r\n"
            f"--{b}\r\nContent-Disposition: form-data; name=\"file\"; filename=\"zz-role-{role}.txt\"\r\nContent-Type: text/plain\r\n\r\nrole test\r\n--{b}--\r\n")
    st, h, _ = L.req(S[role], f"/ClientRequests/UploadAttachment/{tid}", body.encode(), {"Content-Type": f"multipart/form-data; boundary={b}"})
    return outcome(st, h)
for role in ALL:
    o = upload(role, T1); want = "denied" if role == "viewer" else "ok"
    rec(role, "action", f"upload file {'allowed' if want == 'ok' else 'blocked'}", o == want, f"(got {o})")
_, _, html = L.req(S["agent"], D)
att = re.findall(r"DownloadAttachment/\d+\?attachmentId=(\d+)|attachmentId=(\d+)", html)
ids = sorted({int(a or b) for a, b in att})
rec("agent", "action", "uploaded files listed", len(ids) >= 3, f"ids={ids}")
if ids:
    o, _ = get("viewer", f"/ClientRequests/DownloadAttachment/{T1}?attachmentId={ids[0]}")
    rec("viewer", "action", "download file", o == "ok", f"(got {o})")

# manager-only actions
for role in ["agent", "viewer"]:
    o, _ = post(role, f"/ClientRequests/Assign/{T1}", {"assigneeId": str(MANAGER_ID)}, D)
    rec(role, "action", "assign blocked", o == "denied", f"(got {o})")
    o, _ = post(role, f"/ClientRequests/Archive/{T1}", {}, D)
    rec(role, "action", "archive blocked", o == "denied", f"(got {o})")
o, _ = post("manager", f"/ClientRequests/Assign/{T4}", {"assigneeId": str(EMPLOYEE_ID)}, f"/ClientRequests/Details/{T4}")
rec("manager", "action", "assign ticket", o == "ok", f"(got {o})")
o, _ = get("agent", f"/ClientRequests/Details/{T4}")
rec("agent", "ticket", "sees ticket after manager assigns it", o == "ok", f"(got {o})")
for role, tid in [("manager", T4), ("admin", T2)]:
    o, _ = post(role, f"/ClientRequests/Archive/{tid}", {}, f"/ClientRequests/Details/{tid}")
    rec(role, "action", "archive ticket", o == "ok", f"(got {o})")
    o, _ = post(role, f"/ClientRequests/Restore/{tid}", {}, "/ClientRequests/Archived")
    rec(role, "action", "restore ticket", o == "ok", f"(got {o})")

# ---------- 3. Buttons shown on the ticket page ----------
_, _, h0 = L.req(S["admin"], D)
BTN = {"Edit": rf'href="/ClientRequests/Edit/{T1}"', "Archive": rf'action="/ClientRequests/Archive/{T1}', "Assign": rf'action="/ClientRequests/Assign/{T1}',
       "Status": rf'action="/ClientRequests/UpdateStatus/{T1}', "Comment": rf'action="/ClientRequests/AddComment/{T1}', "Upload": rf'action="/ClientRequests/UploadAttachment/{T1}'}
EXPECT = {"admin": set(BTN), "manager": set(BTN), "agent": {"Edit", "Status", "Comment", "Upload"}, "viewer": set()}
for role in ALL:
    _, _, html = L.req(S[role], D)
    seen = {k for k, rx in BTN.items() if re.search(rx, html)}
    rec(role, "buttons", f"ticket page shows {sorted(EXPECT[role]) or 'no action buttons'}", seen == EXPECT[role], f"(saw {sorted(seen)})")

# ---------- 4. Admin-only features ----------
o, _ = get("admin", "/SlaGenerator/Template"); rec("admin", "sla", "download SLA template", o == "ok", f"(got {o})")
for role in ["manager", "agent", "viewer"]:
    o, _ = get(role, "/SlaGenerator/Template"); rec(role, "sla", "SLA template blocked", o == "denied", f"(got {o})")
_, _, nav = L.req(S["admin"], "/Dashboard")
rec("admin", "buttons", "nav shows SLA Document + Teams", "SLA Document" in nav and "/Teams" in nav)
for role in ["manager", "agent", "viewer"]:
    _, _, nav = L.req(S[role], "/Dashboard")
    rec(role, "buttons", "nav hides SLA Document", "SLA Document" not in nav)

fails = [r for r in res if not r[3]]
print(f"\nSUMMARY {len(res) - len(fails)} pass / {len(fails)} fail")
for role in ALL:
    rr = [r for r in res if r[0] == role]; print(f"  {role:7} {sum(r[3] for r in rr)}/{len(rr)}")
print("TICKETS", T1, T2, T4)
