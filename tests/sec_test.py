"""Black-box security and functional checks for ClientRequestTracker on localhost.
Read-only except logins/logouts and form posts that must fail validation."""
import http.cookiejar, re, sys, time, urllib.request, urllib.parse, urllib.error, json
from concurrent.futures import ThreadPoolExecutor

BASE = "http://localhost:5237"
from sec_test_lib import ACCOUNTS  # passwords come from environment variables
results = []

def rec(area, name, ok, detail=""):
    results.append((area, name, ok, detail))
    print(f"[{'PASS' if ok else 'FAIL'}] {area}: {name} {detail}")

class NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, *a, **k): return None

def session(follow=False):
    cj = http.cookiejar.CookieJar()
    handlers = [urllib.request.HTTPCookieProcessor(cj)]
    if not follow: handlers.append(NoRedirect())
    return urllib.request.build_opener(*handlers)

def req(op, path, data=None, headers=None, method=None):
    body = None
    h = dict(headers or {})
    if isinstance(data, dict):
        body = urllib.parse.urlencode(data).encode(); h.setdefault("Content-Type", "application/x-www-form-urlencoded")
    elif isinstance(data, (bytes, str)):
        body = data.encode() if isinstance(data, str) else data
    r = urllib.request.Request(BASE + path, data=body, headers=h, method=method)
    try:
        resp = op.open(r, timeout=30)
        return resp.status, dict(resp.headers), resp.read().decode("utf-8", "replace")
    except urllib.error.HTTPError as e:
        return e.code, dict(e.headers), e.read().decode("utf-8", "replace")

def token(html):
    m = re.search(r'name="__RequestVerificationToken"[^>]*value="([^"]+)"', html)
    return m.group(1) if m else ""

def login(user, pw):
    op = session()
    _, _, html = req(op, "/Account/Login")
    st, h, _ = req(op, "/Account/Login", {"Username": user, "Password": pw, "__RequestVerificationToken": token(html)})
    return op, st, h.get("Location", "")

# ---- 1. unauthenticated access ----
anon = session()
protected = ["/Dashboard", "/ClientRequests", "/ClientRequests/Details/1", "/ClientRequests/Create", "/Users", "/Teams",
             "/SlaGenerator", "/SlaGenerator/Data", "/SlaGenerator/Template", "/SlaGenerator/Client/1",
             "/ClientRequests/ExportToExcel", "/ClientRequests/DownloadAttachment/1?attachmentId=1", "/Account/Profile"]
for p in protected:
    st, h, _ = req(anon, p)
    rec("AuthN", f"anon GET {p} blocked", st in (302, 401) and "/Account/Login" in h.get("Location", ""), f"-> {st} {h.get('Location','')[:60]}")
st, _, _ = req(anon, "/SlaGenerator/SaveClient", '{"client_name":"x"}', {"Content-Type": "application/json"}, "POST")
rec("AuthN", "anon POST SaveClient blocked", st in (302, 400, 401), f"-> {st}")

# ---- 2. security headers / cookies ----
st, h, html = req(anon, "/Account/Login")
for hd in ["X-Content-Type-Options", "X-Frame-Options", "Referrer-Policy", "Permissions-Policy"]:
    rec("Headers", hd, hd in h, h.get(hd, "missing"))
rec("Headers", "Content-Security-Policy", "Content-Security-Policy" in h, h.get("Content-Security-Policy", "missing"))
rec("Headers", "Server header hidden", "Server" not in h, h.get("Server", ""))
rec("Headers", "X-Powered-By hidden", "X-Powered-By" not in h)

# ---- 3. logins ----
ops = {}
for u, pw in ACCOUNTS.items():
    op, st, loc = login(u, pw)
    ok = st == 302 and "Login" not in loc
    rec("Login", f"{u} signs in with seeded password", ok, f"-> {st} {loc}")
    if ok: ops[u] = op
op, st, loc = login("manager", "wrong-password")
rec("Login", "wrong password rejected", st == 200, f"-> {st}")
op, st, loc = login("' OR 1=1 --", "x")
rec("Injection", "SQLi in username rejected", st == 200, f"-> {st}")

# auth cookie flags
op = session(); _, _, html = req(op, "/Account/Login")
st, h, _ = req(op, "/Account/Login", {"Username": "viewer", "Password": ACCOUNTS["viewer"], "__RequestVerificationToken": token(html)})
sc = h.get("Set-Cookie", "")
rec("Cookies", "auth cookie HttpOnly", "httponly" in sc.lower(), sc[:80])
rec("Cookies", "auth cookie SameSite", "samesite" in sc.lower())

# ---- 4. open redirect ----
op = session(); _, _, html = req(op, "/Account/Login?returnUrl=https://evil.example.com")
st, h, _ = req(op, "/Account/Login?returnUrl=https%3A%2F%2Fevil.example.com",
               {"Username": "viewer", "Password": ACCOUNTS["viewer"], "ReturnUrl": "https://evil.example.com", "__RequestVerificationToken": token(html)})
rec("Redirect", "login returnUrl cannot leave site", "evil.example.com" not in h.get("Location", ""), h.get("Location", ""))

# ---- 5. authorization by role ----
matrix = [
    ("viewer", "/ClientRequests/Create", False), ("viewer", "/Users", False), ("viewer", "/Teams", False),
    ("viewer", "/ClientRequests/Archived", False), ("viewer", "/ClientRequests/ExportToExcel", False),
    ("employee", "/Users", False), ("employee", "/Teams/Create", False), ("employee", "/ClientRequests/Archived", False),
    ("manager", "/Teams/Create", False), ("manager", "/Users", True), ("employee", "/ClientRequests/Create", True),
    ("viewer", "/Dashboard", True), ("viewer", "/ClientRequests", True),
]
for sla_user in ACCOUNTS:  # none of the seeded accounts holds the SlaGenerator permission
    matrix += [(sla_user, "/SlaGenerator", False), (sla_user, "/SlaGenerator/Data", False), (sla_user, "/SlaGenerator/Template", False)]
for u, p, allowed in matrix:
    if u not in ops: continue
    st, h, _ = req(ops[u], p)
    got = st == 200
    denied = st == 403 or "AccessDenied" in h.get("Location", "")
    rec("AuthZ", f"{u} {'may' if allowed else 'may not'} open {p}", got if allowed else denied, f"-> {st} {h.get('Location','')[:50]}")

# POSTs to SLA endpoints by a user without the permission (with a valid token)
if "manager" in ops:
    _, _, html = req(ops["manager"], "/Dashboard")
    t = token(html)
    for p in ["/SlaGenerator/SaveClient", "/SlaGenerator/SaveTeam", "/SlaGenerator/DeleteClient/1", "/SlaGenerator/DeleteMember/1"]:
        st, h, _ = req(ops["manager"], p, '{"client_name":"probe"}', {"Content-Type": "application/json", "RequestVerificationToken": t}, "POST")
        rec("AuthZ", f"manager (no SLA permission) POST {p} denied", st in (400, 403) or "AccessDenied" in h.get("Location", ""), f"-> {st}")

# ---- 6. IDOR / row-level security ----
if "employee" in ops:
    st, h, body = req(ops["employee"], "/ClientRequests/Details/2")
    rec("AuthZ", "employee cannot open ticket 2 (not assigned/created by them)", st in (403, 404) or "AccessDenied" in h.get("Location", ""), f"-> {st}")
    st, h, body = req(ops["employee"], "/ClientRequests/Edit/2")
    rec("AuthZ", "employee cannot edit ticket 2", st in (403, 404) or "AccessDenied" in h.get("Location", ""), f"-> {st}")

# ---- 7. CSRF ----
if "employee" in ops:
    st, _, _ = req(ops["employee"], "/ClientRequests/AddComment", {"id": "1", "body": "csrf probe"})
    rec("CSRF", "POST without antiforgery token rejected", st == 400, f"-> {st}")
    st, _, _ = req(ops["employee"], "/Account/Logout", {})
    rec("CSRF", "logout without token rejected", st == 400, f"-> {st}")

# ---- 8. injection / XSS reflection on search ----
if "manager" in ops:
    for q in ["' OR 1=1--", "'; WAITFOR DELAY '0:0:5'--", "<script>alert(1)</script>", "%", "[", "\"><img src=x onerror=alert(1)>"]:
        t0 = time.time()
        st, _, body = req(ops["manager"], "/ClientRequests?search=" + urllib.parse.quote(q))
        dt = time.time() - t0
        rec("Injection", f"search {q!r} safe", st == 200 and dt < 4 and "<script>alert(1)</script>" not in body and "<img src=x" not in body, f"-> {st} {dt:.2f}s")
    st, _, body = req(ops["manager"], "/ClientRequests?page=-5&pageSize=100000&sort=Id;DROP")
    rec("Input", "bad paging/sort params handled", st == 200, f"-> {st}")
    st, _, _ = req(ops["manager"], "/ClientRequests/Details/999999")
    rec("Input", "missing ticket gives 404", st == 404, f"-> {st}")
    st, _, _ = req(ops["manager"], "/ClientRequests/Details/abc")
    rec("Input", "non-numeric id handled", st in (400, 404), f"-> {st}")

# ---- 9. form validation (must fail, nothing saved) ----
if "employee" in ops:
    _, _, html = req(ops["employee"], "/ClientRequests/Create")
    st, h, body = req(ops["employee"], "/ClientRequests/Create", {"__RequestVerificationToken": token(html), "ClientName": "", "Title": "", "Description": ""})
    rec("Validation", "empty ticket form re-shown with errors", st == 200 and ("field-validation-error" in body or "is required" in body), f"-> {st}")

# ---- 10. crawl links as manager: no 404/500 ----
if "manager" in ops:
    seen, broken = set(), []
    queue = ["/Dashboard"]
    while queue and len(seen) < 120:
        p = queue.pop(0)
        if p in seen: continue
        seen.add(p)
        st, h, body = req(ops["manager"], p)
        if st >= 400 and st != 403: broken.append((p, st))
        if st == 200 and "text/html" in h.get("Content-Type", ""):
            for href in re.findall(r'href="(/[^"#]*)"', body):
                href = href.replace("&amp;", "&")
                if any(x in href for x in ["Logout", "ExportToExcel", "Download", "/lib/", "/css/", "/js/", "/favicon"]): continue
                if href not in seen: queue.append(href)
    rec("Links", f"crawled {len(seen)} pages as manager, no 404/500", not broken, str(broken[:10]))

# ---- 11. static asset / sensitive path exposure ----
for p in ["/appsettings.json", "/App_Data/", "/web.config", "/.git/config", "/Database/Schema.sql", "/Resources/SlaGenerator/SlaTemplate.docx", "/ClientRequestTracker.dll"]:
    st, _, _ = req(anon, p)
    rec("Exposure", f"{p} not served", st in (302, 404), f"-> {st}")

# ---- 12. login brute-force rate limit (bogus user, last because it blocks this IP for 1 minute) ----
codes = []
for i in range(13):
    op = session(); _, _, html = req(op, "/Account/Login")
    st, _, _ = req(op, "/Account/Login", {"Username": "no-such-user-ratetest", "Password": "x", "__RequestVerificationToken": token(html)})
    codes.append(st)
rec("RateLimit", "login limited after 10 tries/min", 429 in codes, str(codes))

print("\nSUMMARY", sum(1 for r in results if r[2]), "pass /", sum(1 for r in results if not r[2]), "fail")
json.dump(results, open(sys.argv[1] if len(sys.argv) > 1 else "sec_results.json", "w"), indent=1)
