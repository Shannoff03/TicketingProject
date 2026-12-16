"""Production-readiness checks for ClientRequestTracker (localhost, Development build).

Covers what the 14 Dec 2026 checklists add on top of sec_test.py:
object-level authorization (IDOR) per role, access-request scoping, assignee validation,
anonymous form rate limit, health endpoint and SRI tags.

Creates ZZ-prefixed fixtures through the app and SQL, and deletes them at the end.
Usage:  python -I readiness_test.py      (app must run on http://localhost:5237)
Needs:  sqlcmd on PATH, Windows auth to the local SQL Server (CRT_SQL_SERVER, default localhost) / FMS-VTS_Tracker.
"""
import os, re, subprocess, sys, time, json, base64, hashlib, urllib.request
from sec_test_lib import req, session, token, login, env_pw, ACCOUNTS
import secrets

DB = ["sqlcmd", "-S", os.environ.get("CRT_SQL_SERVER", "localhost"), "-d", os.environ.get("CRT_SQL_DB", "FMS-VTS_Tracker"), "-E", "-C", "-W", "-h", "-1", "-b", "-I"]
PW = "Zz@" + secrets.token_urlsafe(18)  # fresh password for the throwaway ZZ fixtures on every run
results = []


def rec(area, name, ok, detail=""):
    results.append({"area": area, "name": name, "ok": bool(ok), "detail": str(detail)})
    print(f"[{'PASS' if ok else 'FAIL'}] {area}: {name} {detail}")


def sql(q):
    out = subprocess.run(DB + ["-Q", "SET NOCOUNT ON; " + q], capture_output=True, text=True)
    if out.returncode != 0:
        raise RuntimeError(out.stdout + out.stderr)
    return [l.strip() for l in out.stdout.splitlines() if l.strip()]


def scalar(q):
    rows = sql(q)
    return rows[0] if rows else None


def form_post(op, get_path, post_path, data):
    """GET a page for its antiforgery token, then POST to it."""
    _, _, html = req(op, get_path)
    data = dict(data, __RequestVerificationToken=token(html))
    return req(op, post_path, data)


def cleanup():
    sql("""
    DECLARE @t TABLE (Id INT); INSERT @t SELECT Id FROM dbo.ClientRequests WHERE Title LIKE 'ZZ Test%';
    DELETE FROM dbo.RequestHistory WHERE RequestId IN (SELECT Id FROM @t);
    DELETE FROM dbo.RequestComments WHERE RequestId IN (SELECT Id FROM @t);
    DELETE FROM dbo.RequestAttachments WHERE RequestId IN (SELECT Id FROM @t);
    DELETE FROM dbo.ClientRequests WHERE Id IN (SELECT Id FROM @t);
    DELETE FROM dbo.AccountRequests WHERE FullName LIKE 'ZZ Test%';
    DELETE FROM dbo.RequestHistory WHERE UserId IN (SELECT Id FROM dbo.Users WHERE Username LIKE 'zz[_]%');
    DELETE FROM dbo.UserPermissions WHERE UserId IN (SELECT Id FROM dbo.Users WHERE Username LIKE 'zz[_]%');
    UPDATE dbo.Users SET ManagerUserId = NULL WHERE ManagerUserId IN (SELECT Id FROM dbo.Users WHERE Username LIKE 'zz[_]%');
    DELETE FROM dbo.Users WHERE Username LIKE 'zz[_]%';
    DELETE FROM dbo.Teams WHERE Name LIKE 'ZZ Test%';
    """)


def main():
    cleanup()  # leftovers from an aborted run

    # ---------------- Fixtures ----------------
    admin, st, _ = login(os.environ.get("CRT_ADMIN_USER", "admin"), env_pw("CRT_ADMIN_PW"))
    rec("setup", "admin signs in", st == 302, st)
    team_a = int(scalar("SELECT TOP 1 Id FROM dbo.Teams WHERE Name NOT LIKE 'ZZ Test%' ORDER BY Id"))
    st, _, _ = form_post(admin, "/Teams/Create", "/Teams/Create", {"Name": "ZZ Test Team B", "Description": "test", "IsActive": "true"})
    team_b = int(scalar("SELECT Id FROM dbo.Teams WHERE Name = 'ZZ Test Team B'"))

    def mk_user(username, role, team):
        st, h, _ = form_post(admin, "/Users/Create", "/Users/Create", {
            "FullName": f"ZZ Test {username}", "Username": username, "Email": f"{username}@example.com",
            "Role": role, "TeamId": str(team) if team else "", "ManagerUserId": "",
            "Password": PW, "MustChangePassword": "false", "IsActive": "true"})
        uid = scalar(f"SELECT Id FROM dbo.Users WHERE Username = '{username}'")
        rec("setup", f"create {username} ({role})", uid is not None, st)
        return int(uid)

    mgr_a = mk_user("zz_mgr_a", "Manager", team_a)
    mgr_b = mk_user("zz_mgr_b", "Manager", team_b)
    agent_a = mk_user("zz_agent_a", "Agent", team_a)
    agent_b = mk_user("zz_agent_b", "Agent", team_b)
    viewer_a = mk_user("zz_viewer_a", "Viewer", team_a)
    inactive = mk_user("zz_inactive", "Agent", team_a)
    sql(f"UPDATE dbo.Users SET IsActive = 0 WHERE Id = {inactive}")

    def mk_request(name, role, team):
        team_sql = str(team) if team else "NULL"
        return int(scalar(f"""INSERT INTO dbo.AccountRequests (FullName, Email, RequestedRole, TeamId, Justification)
            VALUES ('ZZ Test {name}', '{name}@example.com', '{role}', {team_sql}, ''); SELECT CAST(SCOPE_IDENTITY() AS int)"""))

    rq_a = mk_request("ReqTeamA", "Agent", team_a)
    rq_b = mk_request("ReqTeamB", "Agent", team_b)
    rq_none_viewer = mk_request("ReqNoTeamViewer", "Viewer", None)
    rq_none_manager = mk_request("ReqNoTeamManager", "Manager", None)

    # Ticket owned by admin, not assigned: agents must not reach it.
    ticket = int(scalar(f"""INSERT INTO dbo.ClientRequests (ClientName, RequestType, Priority, Title, Description, CreatedByUserId)
        VALUES ('ZZ Test Client', 'Bug', 'Low', 'ZZ Test Ticket private', 'x', 1); SELECT CAST(SCOPE_IDENTITY() AS int)"""))
    own = int(scalar(f"""INSERT INTO dbo.ClientRequests (ClientName, RequestType, Priority, Title, Description, CreatedByUserId, AssignedToUserId)
        VALUES ('ZZ Test Client', 'Bug', 'Low', 'ZZ Test Ticket assigned', 'x', 1, {agent_a}); SELECT CAST(SCOPE_IDENTITY() AS int)"""))
    att = int(scalar(f"""INSERT INTO dbo.RequestAttachments (RequestId, FileName, StoredFileName, ContentType, SizeBytes, UploadedByUserId)
        VALUES ({ticket}, 'zz.txt', 'zz-missing.txt', 'text/plain', 1, 1); SELECT CAST(SCOPE_IDENTITY() AS int)"""))

    # ---------------- Sessions (6 logins < login limit of 10/min) ----------------
    ma, s1, _ = login("zz_mgr_a", PW)
    nomgr, s2, _ = login("manager", ACCOUNTS["manager"])  # seeded manager has no team
    ag, s3, _ = login("zz_agent_a", PW)
    vw, s4, _ = login("zz_viewer_a", PW)
    rec("setup", "test users sign in", all(s == 302 for s in (s1, s2, s3, s4)), (s1, s2, s3, s4))
    no_team = scalar("SELECT ISNULL(CAST(TeamId AS varchar), 'NULL') FROM dbo.Users WHERE Username = 'manager'")

    # ---------------- Access requests: listing scope ----------------
    _, _, html = req(ma, "/Users/Requests?status=Pending")
    rec("requests", "team A manager sees own-team request", "ZZ Test ReqTeamA" in html)
    rec("requests", "team A manager sees no-team Viewer request", "ZZ Test ReqNoTeamViewer" in html)
    rec("requests", "team A manager does not see team B request", "ZZ Test ReqTeamB" not in html)
    rec("requests", "team A manager does not see no-team Manager request", "ZZ Test ReqNoTeamManager" not in html)
    if no_team == "NULL":
        _, _, html = req(nomgr, "/Users/Requests?status=Pending")
        rec("requests", "manager without team does not see team A/B requests",
            "ZZ Test ReqTeamA" not in html and "ZZ Test ReqTeamB" not in html)
        rec("requests", "manager without team sees no-team Viewer request", "ZZ Test ReqNoTeamViewer" in html)
    _, _, html = req(admin, "/Users/Requests?status=Pending")
    rec("requests", "admin sees all four test requests",
        all(n in html for n in ("ReqTeamA", "ReqTeamB", "ReqNoTeamViewer", "ReqNoTeamManager")))

    # ---------------- Access requests: IDOR on approve / reject ----------------
    st, _, html = req(ma, f"/Users/Create?fromRequestId={rq_b}")
    rec("requests", "manager cannot open other team's request in Create", st in (403, 302) and "ReqTeamB@example.com" not in html, st)
    st, _, _ = req(ma, f"/Users/Create?fromRequestId={rq_none_manager}")
    rec("requests", "manager cannot open no-team Manager request", st in (403, 302), st)
    st, _, _ = form_post(ma, "/Users/Create", "/Users/Create", {
        "FullName": "ZZ Test Sneaky", "Username": "zz_sneaky", "Email": "zz_sneaky@example.com", "Role": "Agent",
        "Password": PW, "MustChangePassword": "false", "IsActive": "true", "FromRequestId": str(rq_b)})
    status_b = scalar(f"SELECT Status FROM dbo.AccountRequests WHERE Id = {rq_b}")
    sneaky = scalar("SELECT COUNT(*) FROM dbo.Users WHERE Username = 'zz_sneaky'")
    rec("requests", "manager cannot approve other team's request", status_b == "Pending" and sneaky == "0", (st, status_b, sneaky))
    _, _, html = req(ma, "/Users/Requests")
    st, _, _ = req(ma, "/Users/RejectRequest", {"id": str(rq_b), "__RequestVerificationToken": token(html)})
    status_b = scalar(f"SELECT Status FROM dbo.AccountRequests WHERE Id = {rq_b}")
    rec("requests", "manager cannot reject other team's request", status_b == "Pending", (st, status_b))
    st, _, _ = req(ma, f"/Users/Create?fromRequestId={rq_none_viewer}")
    rec("requests", "manager can open no-team Viewer request", st == 200, st)

    # ---------------- User management IDOR ----------------
    _, _, html = req(ma, "/Users")
    tok = token(html)
    for target, label in ((agent_b, "team B agent"), (mgr_b, "other manager"), (1, "admin")):
        st, _, _ = req(ma, f"/Users/Edit/{target}")
        rec("users", f"manager cannot open Edit for {label}", st in (403, 302), st)
        before = scalar(f"SELECT CONCAT(IsActive, '|', TeamId, '|', LEFT(PasswordHash, 20)) FROM dbo.Users WHERE Id = {target}")
        for action, extra in (("ToggleStatus", {}), ("ResetPassword", {"newPassword": "Hacked@123456"}), ("RemoveFromTeam", {})):
            req(ma, f"/Users/{action}", dict(extra, id=str(target), __RequestVerificationToken=tok))
        after = scalar(f"SELECT CONCAT(IsActive, '|', TeamId, '|', LEFT(PasswordHash, 20)) FROM dbo.Users WHERE Id = {target}")
        rec("users", f"manager cannot toggle/reset/remove {label}", before == after)
    st, _, _ = req(ma, f"/Users/Edit/{agent_a}")
    rec("users", "manager can open Edit for own team agent", st == 200, st)
    for op, label in ((ag, "agent"), (vw, "viewer")):
        st, _, _ = req(op, "/Users")
        rec("users", f"{label} denied /Users", st in (403, 302), st)

    # ---------------- Ticket IDOR (agent) ----------------
    st, _, _ = req(ag, f"/ClientRequests/Details/{ticket}")
    rec("tickets", "agent cannot view unassigned ticket", st in (403, 302), st)
    st, _, _ = req(ag, f"/ClientRequests/Edit/{ticket}")
    rec("tickets", "agent cannot edit unassigned ticket", st in (403, 302), st)
    st, _, _ = req(ag, f"/ClientRequests/DownloadAttachment/{ticket}?attachmentId={att}")
    rec("tickets", "agent cannot download attachment of unassigned ticket", st in (403, 302), st)
    _, _, html = req(ag, f"/ClientRequests/Details/{own}")
    tok = token(html)
    rec("tickets", "agent can view own assigned ticket", bool(tok))
    st, _, _ = req(ag, "/ClientRequests/UpdateStatus", {"id": str(ticket), "status": "Completed", "__RequestVerificationToken": tok})
    rec("tickets", "agent cannot change status of unassigned ticket",
        scalar(f"SELECT Status FROM dbo.ClientRequests WHERE Id = {ticket}") != "Completed", st)
    st, _, _ = req(ag, "/ClientRequests/AddComment", {"id": str(ticket), "body": "zz idor", "__RequestVerificationToken": tok})
    rec("tickets", "agent cannot comment on unassigned ticket",
        scalar(f"SELECT COUNT(*) FROM dbo.RequestComments WHERE RequestId = {ticket}") == "0", st)
    st, _, _ = req(ag, "/ClientRequests/Assign", {"id": str(own), "assigneeId": str(agent_a), "__RequestVerificationToken": tok})
    rec("tickets", "agent cannot use Assign", st in (403, 302), st)
    st, _, _ = req(ag, "/ClientRequests/DeleteAttachment", {"id": str(ticket), "attachmentId": str(att), "__RequestVerificationToken": tok})
    rec("tickets", "agent cannot delete another user's attachment",
        scalar(f"SELECT COUNT(*) FROM dbo.RequestAttachments WHERE Id = {att}") == "1", st)
    # Viewer is read-only.
    _, _, html = req(vw, f"/ClientRequests/Details/{own}")
    st, _, _ = req(vw, "/ClientRequests/UpdateStatus", {"id": str(own), "status": "Completed", "__RequestVerificationToken": token(html)})
    rec("tickets", "viewer cannot change status",
        scalar(f"SELECT Status FROM dbo.ClientRequests WHERE Id = {own}") != "Completed", st)
    st, _, _ = req(vw, "/ClientRequests/Create")
    rec("tickets", "viewer cannot open Create", st in (403, 302), st)

    # ---------------- Assignee validation ----------------
    _, _, html = req(admin, f"/ClientRequests/Details/{own}")
    tok = token(html)
    for bad, label in ((viewer_a, "a Viewer"), (inactive, "an inactive user"), (999999, "an unknown id")):
        st, _, _ = req(admin, "/ClientRequests/Assign", {"id": str(own), "assigneeId": str(bad), "__RequestVerificationToken": tok})
        cur = scalar(f"SELECT ISNULL(AssignedToUserId, 0) FROM dbo.ClientRequests WHERE Id = {own}")
        rec("tickets", f"ticket cannot be assigned to {label}", st == 400 and cur == str(agent_a), (st, cur))
    st, _, _ = req(admin, "/ClientRequests/Assign", {"id": str(own), "assigneeId": str(agent_b), "__RequestVerificationToken": tok})
    rec("tickets", "ticket can be assigned to an active agent",
        scalar(f"SELECT AssignedToUserId FROM dbo.ClientRequests WHERE Id = {own}") == str(agent_b), st)

    # Create/Edit forms must apply the same assignee rule as Assign.
    base = {"ClientName": "ZZ Test Client", "RequestType": "Bug", "Priority": "Low", "Status": "Open", "Description": "x"}
    form_post(ag, "/ClientRequests/Create", "/ClientRequests/Create", dict(base, Title="ZZ Test agent create", AssignedToUserId="1"))
    got = scalar("SELECT CONCAT(COUNT(*), '|', ISNULL(MAX(AssignedToUserId), 0)) FROM dbo.ClientRequests WHERE Title = 'ZZ Test agent create'")
    rec("tickets", "agent Create ignores a posted assignee", got == "1|0", got)
    form_post(admin, "/ClientRequests/Create", "/ClientRequests/Create", dict(base, Title="ZZ Test bad assignee", AssignedToUserId=str(viewer_a)))
    rec("tickets", "Create refuses a Viewer as assignee",
        scalar("SELECT COUNT(*) FROM dbo.ClientRequests WHERE Title = 'ZZ Test bad assignee'") == "0")
    form_post(admin, f"/ClientRequests/Edit/{own}", "/ClientRequests/Edit",
              dict(base, Id=str(own), Title="ZZ Test Ticket assigned", AssignedToUserId=str(inactive)))
    cur = scalar(f"SELECT AssignedToUserId FROM dbo.ClientRequests WHERE Id = {own}")
    rec("tickets", "Edit refuses an inactive assignee", cur == str(agent_b), cur)

    # ---------------- Health, SRI, headers ----------------
    st, h, body = req(session(), "/health")
    rec("ops", "/health returns Healthy without sign-in", st == 200 and body.strip() == "Healthy", (st, body[:40]))
    rec("ops", "/health leaks no detail", len(body) < 20)
    # SRI: every CDN tag needs integrity=, and the hash must match what the CDN serves now
    # (a stale hash makes the browser block the file, as chart.umd.min.js did on 14 Dec).
    for op, page in ((ma, "/Dashboard"), (session(), "/Account/Login")):
        _, _, html = req(op, page)
        tags = re.findall(r'<(?:link|script)[^>]+cdn\.jsdelivr\.net[^>]*>', html)
        rec("supply-chain", f"every CDN tag on {page} has integrity=", all("integrity=" in t for t in tags), len(tags))
        for t in tags:
            url = re.search(r'(?:href|src)="([^"]+)"', t).group(1)
            want = re.search(r'integrity="sha384-([^"]+)"', t)
            body = urllib.request.urlopen(url, timeout=30).read()
            got = base64.b64encode(hashlib.sha384(body).digest()).decode()
            rec("supply-chain", f"SRI hash matches CDN for {url.split('/npm/')[-1]}", bool(want) and want.group(1) == got)
    st, _, _ = req(ma, "/lib/chartjs/chart.umd.js")
    rec("supply-chain", "chart.js is served from the app, not the CDN", st == 200, st)

    # ---------------- Anonymous request form: rate limit (5 per 10 min per IP) ----------------
    anon = session()
    codes = []
    for i in range(7):
        st, _, _ = form_post(anon, "/Account/RegisterRequest", "/Account/RegisterRequest", {
            "FullName": f"ZZ Test Flood {i}", "Email": f"zz.flood{i}@example.com", "RequestedRole": "Viewer", "TeamId": ""})
        codes.append(st)
    rec("abuse", "access-request form limited to 5 per 10 min", codes[:5] == [302] * 5 and codes[5:] == [429, 429], codes)
    rec("abuse", "flood rows capped at 5", scalar("SELECT COUNT(*) FROM dbo.AccountRequests WHERE FullName LIKE 'ZZ Test Flood%'") == "5")

    cleanup()
    left = scalar("SELECT (SELECT COUNT(*) FROM dbo.Users WHERE Username LIKE 'zz[_]%') + (SELECT COUNT(*) FROM dbo.AccountRequests WHERE FullName LIKE 'ZZ Test%') + (SELECT COUNT(*) FROM dbo.ClientRequests WHERE Title LIKE 'ZZ Test%') + (SELECT COUNT(*) FROM dbo.Teams WHERE Name LIKE 'ZZ Test%')")
    rec("cleanup", "all ZZ test records deleted", left == "0", left)

    passed = sum(r["ok"] for r in results)
    print(f"\nSUMMARY {passed} pass / {len(results) - passed} fail")
    json.dump(results, open("readiness_results.json", "w"), indent=1)
    return 0 if passed == len(results) else 1


if __name__ == "__main__":
    try:
        sys.exit(main())
    except Exception:
        cleanup()
        raise
