"""For each role: find links/forms a user can SEE but is not allowed to use."""
import re, sys
sys.path.insert(0, ".")
import sec_test_lib as L

START = ["/", "/Dashboard", "/ClientRequests", "/ClientRequests/Details/1", "/ClientRequests/Details/2", "/Account/Profile", "/Account/HowToUse",
         "/ClientRequests/Archived", "/Users", "/Users/Managers", "/Users/Requests", "/Teams", "/ClientRequests/Edit/1"]
SKIP = ("Logout", "/lib/", "/css/", "/js/", "/images/", "favicon", "javascript:", "mailto:", "#")

for user in ["viewer", "employee", "manager"]:
    op, st, _ = L.login(user, L.ACCOUNTS[user])
    assert st == 302, (user, st)
    bad_links, forms, checked = {}, {}, {}
    for page in START:
        st, h, body = L.req(op, page)
        if st != 200:
            continue
        for href in set(re.findall(r'<a [^>]*href="(/[^"]*)"', body)):
            href = href.replace("&amp;", "&")
            if any(s in href for s in SKIP):
                continue
            if href not in checked:
                s2, h2, _ = L.req(op, href)
                checked[href] = (s2, h2.get("Location", ""))
            s2, loc = checked[href]
            if s2 == 403 or "AccessDenied" in loc:
                bad_links.setdefault(href, set()).add(page)
        for action in set(re.findall(r'<form [^>]*action="(/[^"]*)"[^>]*method="post"', body, re.I) + re.findall(r'<form [^>]*method="post"[^>]*action="(/[^"]*)"', body, re.I)):
            if "Logout" in action:
                continue
            forms.setdefault(re.sub(r"/\d+", "/{id}", action.split("?")[0]), set()).add(page)
        for fa in set(re.findall(r'formaction="(/[^"]*)"', body)):
            forms.setdefault(re.sub(r"/\d+", "/{id}", fa.split("?")[0]), set()).add(page)
    print(f"\n=== {user} ===")
    print("visible links that are denied:", "none" if not bad_links else "")
    for k, v in bad_links.items():
        print("  ", k, "<- on", sorted(v))
    print("visible POST forms:")
    for k, v in sorted(forms.items()):
        print("  ", k, "<- on", sorted(v)[:4])
