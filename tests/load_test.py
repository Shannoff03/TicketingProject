"""Load and stress test against the LOCAL app only (localhost:5237). Read-only GETs with signed-in sessions."""
import time, statistics, threading
from concurrent.futures import ThreadPoolExecutor
import sec_test_lib as L

def run(name, op_for, paths, total, conc):
    lat, errs, lock = [], {}, threading.Lock()
    def one(i):
        p = paths[i % len(paths)]
        t0 = time.perf_counter()
        try:
            st, _, _ = L.req(op_for(i), p)
        except Exception as e:
            st = type(e).__name__
        dt = (time.perf_counter() - t0) * 1000
        with lock:
            lat.append(dt)
            if st != 200: errs[st] = errs.get(st, 0) + 1
    t0 = time.perf_counter()
    with ThreadPoolExecutor(conc) as ex: list(ex.map(one, range(total)))
    wall = time.perf_counter() - t0
    lat.sort()
    q = lambda f: lat[min(len(lat) - 1, int(len(lat) * f))]
    print(f"{name:34} n={total:5} conc={conc:3} rps={total / wall:7.1f} p50={q(.5):6.0f}ms p95={q(.95):6.0f}ms p99={q(.99):6.0f}ms max={lat[-1]:6.0f}ms errors={errs or 0}")

sessions = []
for u in ["manager", "viewer", "employee"]:
    op, st, loc = L.login(u, L.ACCOUNTS[u])
    assert st == 302, (u, st)
    sessions.append(op)
pick = lambda i: sessions[i % len(sessions)]
anon = L.session()

pages = ["/Dashboard", "/ClientRequests", "/ClientRequests?view=active&sort=code&dir=asc", "/ClientRequests/Details/1", "/Account/Profile"]
run("warm-up", pick, pages, 100, 5)
run("load: login page (anon)", lambda i: anon, ["/Account/Login"], 2000, 25)
run("load: signed-in pages", pick, pages, 3000, 25)
run("stress: signed-in pages", pick, pages, 5000, 100)
run("spike: 300 at once", pick, pages, 300, 300)
run("static assets", lambda i: anon, ["/css/site.css", "/js/site.js"], 2000, 50)
