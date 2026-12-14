# Tests

These are black-box HTTP checks against a local copy of the app, at `http://localhost:5237`. Never point them at a server.

## Passwords

Passwords come from environment variables, so they never land in the repo. Set them in the shell first (PowerShell):

```powershell
$env:CRT_ADMIN_PW    = '<admin password>'
$env:CRT_MANAGER_PW  = '<manager password>'
$env:CRT_EMPLOYEE_PW = '<employee password>'
$env:CRT_VIEWER_PW   = '<viewer password>'
```

## Suites

| Script | What it checks |
|---|---|
| `readiness_test.py` | Access control and IDOR for every role, access-request scope, assignee checks, form rate limit, `/health`, SRI hashes. It creates `ZZ` test records and deletes them. It needs `sqlcmd` with Windows authentication. |
| `sec_test.py` | Sign-in, role matrix, CSRF, SQL injection and XSS probes, open redirect, headers, file exposure, login rate limit. |
| `load_test.py` | Load, stress and spike tests. It sends GET requests only. |
| `role_test.py`, `perm_ui_test.py` | These come from 11 Dec. They need a temporary admin account: set `CRT_ROLE_ADMIN_USER` and `CRT_ROLE_ADMIN_PW`. |

## Running them

Run the suites one at a time.

- Run `readiness_test.py` on a freshly started app, or more than 10 minutes after any post to the access-request form. That form allows 5 posts per 10 minutes.
- Wait 60 seconds between any two suites, because sign-in allows 10 tries per minute. `sec_test.py` uses up the whole minute on purpose.
