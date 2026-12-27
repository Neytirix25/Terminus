"""Publishes the launcher and whatever launcher.json says.

  python publish.py            news or server changed: commits and pushes launcher.json
  python publish.py --launcher also builds Terminus.exe and releases it as the version in Launcher.cs

Game patches and addons need nothing here: put them in C:\\Terminus\\updates\\files on the VPS.

Uses the GitHub login git already has on this PC. It is never printed or saved.
"""
import hashlib, json, os, re, subprocess, sys, tempfile, urllib.error, urllib.request
REPO, HERE = "Neytirix25/Terminus", os.path.dirname(os.path.abspath(__file__))
API = "https://api.github.com"


def git(*a):
    return subprocess.run(["git", "-C", HERE, *a], check=True, capture_output=True, text=True).stdout.strip()


def token():
    out = subprocess.run(["git", "credential", "fill"], input="protocol=https\nhost=github.com\n\n", capture_output=True, text=True, check=True).stdout
    return re.search(r"^password=(.+)$", out, re.M).group(1)


def api(method, url, body=None, data=None):
    h = {"Authorization": "Bearer " + TOKEN, "Accept": "application/vnd.github+json", "User-Agent": "terminus-tools", "Content-Type": "application/octet-stream" if data else "application/json"}
    req = urllib.request.Request(url if url.startswith("http") else API + url, data or (json.dumps(body).encode() if body else None), h, method=method)
    try:
        with urllib.request.urlopen(req, timeout=120) as r:
            return json.loads(r.read() or b"{}")
    except urllib.error.HTTPError as e:
        if e.code == 404:
            return None
        sys.exit("GitHub said no (%d): %s" % (e.code, e.read().decode()[:300]))


def push(message):
    git("add", "-A")
    if git("status", "--porcelain"):
        git("commit", "-m", message + "\n\nCo-Authored-By: Claude Opus 5.6 <noreply@anthropic.com>")
    git("push", "-u", "origin", "main")


def save(feed):
    with open(os.path.join(HERE, "launcher.json"), "w", encoding="utf-8", newline="\n") as f:
        f.write(json.dumps(feed, indent=2) + "\n")


def main():
    if not api("GET", "/repos/" + REPO):
        api("POST", "/user/repos", {"name": REPO.split("/")[1], "description": "Launcher for Terminus, a 3.3.5a realm", "homepage": "https://terminus-realm.web.app/", "private": False, "has_wiki": False, "has_projects": False})
        print("made the repo", REPO)
    if not os.path.isdir(os.path.join(HERE, ".git")):
        me = api("GET", "/user")
        git("init", "-b", "main")
        git("config", "user.name", me["login"])
        git("config", "user.email", "%d+%s@users.noreply.github.com" % (me["id"], me["login"]))   # keeps the real address private
        git("remote", "add", "origin", "https://github.com/%s.git" % REPO)
    with open(os.path.join(HERE, "launcher.json"), encoding="utf-8") as f:
        feed = json.load(f)      # a broken file must not go out
    if "--launcher" in sys.argv:
        version = re.search(r'AssemblyVersion\("(\d+\.\d+\.\d+)\.0"\)', open(os.path.join(HERE, "Launcher.cs"), encoding="utf-8").read()).group(1)
        tag = "v" + version
        if api("GET", "/repos/%s/releases/tags/%s" % (REPO, tag)):
            sys.exit("%s is already out: raise AssemblyVersion in Launcher.cs first" % tag)
        out = tempfile.mkdtemp()
        subprocess.run(["pwsh", "-NoProfile", "-File", os.path.join(HERE, "build.ps1"), "-dist", out], check=True)
        exe = open(os.path.join(out, "Terminus.exe"), "rb").read()
        push("Launcher " + version)
        rel = api("POST", "/repos/%s/releases" % REPO, {"tag_name": tag, "target_commitish": "main", "name": "Terminus launcher " + version, "body": "Download `Terminus.exe` and open it. Older launchers update themselves.", "draft": True})
        api("POST", rel["upload_url"].split("{")[0] + "?name=Terminus.exe", data=exe)
        api("PATCH", "/repos/%s/releases/%d" % (REPO, rel["id"]), {"draft": False, "make_latest": "true"})
        # announced only now that the file is there
        feed["launcher"] = {"version": version + ".0", "url": "https://github.com/%s/releases/download/%s/Terminus.exe" % (REPO, tag), "sha256": hashlib.sha256(exe).hexdigest(), "size": len(exe)}
        feed["website"] = "https://terminus-realm.web.app/"
        save(feed)
        push("Announce launcher " + version)
        print("released", tag)
    else:
        push("Update launcher.json")
        print("pushed; launchers see it within about 5 minutes")


if __name__ == "__main__":
    TOKEN = token()
    main()
