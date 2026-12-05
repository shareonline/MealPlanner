"""Exercise the real package and systemd service. Only GitHub downloads and reboot are intercepted."""
import hashlib
import importlib.machinery
import importlib.util
import shutil
import subprocess
import sys
from pathlib import Path
from unittest.mock import patch
from urllib.request import Request, urlopen
from urllib.error import HTTPError

loader = importlib.machinery.SourceFileLoader("manager", "/assets/mealplanner-admin.py")
spec = importlib.util.spec_from_loader(loader.name, loader)
m = importlib.util.module_from_spec(spec)
loader.exec_module(m)

if "--check" in sys.argv:
    m.healthy()
    sys.exit(0)

archive = Path("/assets") / m.ASSET
with archive.open("rb") as stream:
    digest = hashlib.file_digest(stream, "sha256").hexdigest()
original_run = m.run
reboots = []


def local_run(*args, **kwargs):
    if args[0] == "curl":
        shutil.copyfile(archive, args[-1])
        return
    if args == ("systemctl", "--no-block", "reboot"):
        reboots.append(True)
        return
    return original_run(*args, **kwargs)


def status(token):
    try:
        with urlopen(Request("http://127.0.0.1:5080/api/settings", headers={"Authorization": "Bearer " + token})) as res:
            return res.status
    except HTTPError as exc:
        return exc.code


with patch.object(m, "run", local_run), patch.object(m, "latest", return_value=("v1.0.0", digest)) as latest:
    m.main(["install", "local"])
    initial = m.config()
    assert m.CONFIG.stat().st_mode & 0o777 == 0o640
    assert status(initial["Authentication"]["ReadToken"]) == 200
    assert subprocess.check_output(["mealplanner", "key", "show", "admin"], text=True).strip() == initial["Authentication"]["AdminToken"]
    subprocess.run(["mealplanner", "key", "rotate", "admin"], stdout=subprocess.DEVNULL, check=True)
    assert status(initial["Authentication"]["AdminToken"]) == 401
    assert status(initial["Authentication"]["ReadToken"]) == 200
    m.main(["auto-update", "on"])
    original_run("systemctl", "is-enabled", "--quiet", m.TIMER)
    m.main(["auto-update", "off"])

    # Run a second database through TCP/password auth, as with a separate PostgreSQL CT.
    sql = """CREATE ROLE remoteplanner LOGIN PASSWORD 'smoke;"only';
             CREATE DATABASE remoteplanner OWNER remoteplanner;"""
    original_run("runuser", "-u", "postgres", "--", "psql", "-v", "ON_ERROR_STOP=1", "-d", "postgres", input=sql, text=True)
    answers = ["127.0.0.1", "", "remoteplanner", "remoteplanner", "disable"]
    with patch("builtins.input", side_effect=answers), patch("getpass.getpass", return_value='smoke;"only'):
        m.main(["database", "external"])
    assert "remoteplanner" in m.config()["ConnectionStrings"]["MealPlanner"]
    m.healthy()
    m.main(["database", "local"])
    assert m.config()["ConnectionStrings"]["MealPlanner"] == m.LOCAL

    m.main(["update", "--reboot"])
    assert not reboots
    previous_config = m.CONFIG.read_bytes()
    latest.return_value = ("v1.1.0", "0" * 64)
    try:
        m.main(["update", "--reboot"])
        raise AssertionError("Corrupt archive accepted")
    except ValueError as exc:
        assert "SHA-256" in str(exc)
    assert m.CURRENT.resolve().name == "v1.0.0" and not reboots

    latest.return_value = ("v1.1.0", digest)
    m.main(["update", "--reboot"])
    assert reboots == [True] and m.CURRENT.resolve().name == "v1.1.0"
    assert m.CONFIG.read_bytes() == previous_config
    assert Path("/var/backups/mealplanner/before-update.dump").stat().st_size > 1000
    m.healthy()
print("Guest installation, key rotation, database switching, verified update and reboot request passed.")
