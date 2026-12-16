"""Black-box security and functional checks for ClientRequestTracker on localhost.
Read-only except logins/logouts and form posts that must fail validation."""
import http.cookiejar, re, sys, time, urllib.request, urllib.parse, urllib.error, json
from concurrent.futures import ThreadPoolExecutor

import os
BASE = os.environ.get("CRT_BASE_URL", "http://localhost:5237")  # for example https://localhost:44355 for IIS Express


def env_pw(var):
    """Passwords come from environment variables so they never land in the repo or Git history."""
    value = os.environ.get(var)
    if not value:
        sys.exit(f"Set {var} first (see tests/README.md).")
    return value


ACCOUNTS = {"manager": env_pw("CRT_MANAGER_PW"), "employee": env_pw("CRT_EMPLOYEE_PW"), "viewer": env_pw("CRT_VIEWER_PW")}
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

