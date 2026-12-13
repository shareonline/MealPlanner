"""Exercise the release in Debian systemd with a simulated personal Codex login."""
from uuid import uuid4
import hashlib
import configparser
import json
import time
import importlib.machinery
import importlib.util
import os
import pwd
import shutil
import subprocess
import sys
import tarfile
from pathlib import Path
from unittest.mock import patch
from urllib.request import Request, urlopen
from urllib.error import HTTPError

loader = importlib.machinery.SourceFileLoader("manager", "/assets/mealplanner-admin.py")
spec = importlib.util.spec_from_loader(loader.name, loader)
m = importlib.util.module_from_spec(spec)
loader.exec_module(m)


def verify_shell_menu():
    env = dict(os.environ, PATH="/usr/bin:/bin")
    menu = subprocess.run(["sh", "-c", "command -v mealplanner && mealplanner"], input="\n",
                          text=True, capture_output=True, check=True, env=env)
    assert "/usr/bin/mealplanner" in menu.stdout and "Opsæt Codex-agent" in menu.stdout


if "--check" in sys.argv:
    m.healthy()
    verify_shell_menu()
    m.run("systemctl", "is-enabled", "--quiet", m.AGENT_UNIT.name)
    m.run("systemctl", "is-active", "--quiet", m.AGENT_UNIT.name)
    admin = m.config()["Authentication"]["AdminToken"]
    assert m.local_api("GET", "kitchen/connection", admin)["workerOnline"]
    reports = m.local_api("GET", "kitchen/diagnostics", admin)["runs"]
    assert any(r["action"] == "generate" and r["week"] == "2036-06-07" and r["status"] == "ok" for r in reports)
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


if "--upgrade-from-v150" in sys.argv:
    old_archive = Path("/tmp/mealplanner-v1.5.0.tar.gz")
    with old_archive.open("rb") as stream:
        old_digest = hashlib.file_digest(stream, "sha256").hexdigest()
    assert old_digest == "1416a7a31d18bbd03270cfbdb341cf7ca89d3a1b6a278e3d4fac12e28963996e"
    with tarfile.open(old_archive) as bundle:
        bundle.extract("./mealplanner-admin.py", "/tmp/v150-installer", filter="data")
    loader = importlib.machinery.SourceFileLoader("old_manager", "/tmp/v150-installer/mealplanner-admin.py")
    legacy = importlib.util.module_from_spec(importlib.util.spec_from_loader(loader.name, loader))
    loader.exec_module(legacy)
    current_archive = archive
    with patch.object(legacy, "latest", return_value=("v1.5.0", old_digest)) as latest, patch.object(legacy, "run", local_run):
        archive = old_archive
        legacy.main(["install", "local"])
        assert shutil.which("mealplanner", path="/usr/bin:/bin") is None
        archive = current_archive
        latest.return_value = ("v1.5.1", digest)
        legacy.main(["update"])
    verify_shell_menu()
    # This operation calls runuser from /usr/sbin with a restricted caller PATH.
    original_run("mealplanner", "database", "local", env=dict(os.environ, PATH="/usr/bin:/bin"))
    sys.exit(0)


def status(token):
    try:
        with urlopen(Request("http://127.0.0.1:5080/api/settings", headers={"Authorization": "Bearer " + token})) as res:
            return res.status
    except HTTPError as exc:
        return exc.code


def exercise_codex():
    cli = m.CLI_PREFIX / "bin/codex"
    marker = m.AGENT_HOME / "smoke-login"
    real_subprocess = subprocess.run
    logins = []

    def simulate_login(args, **kwargs):
        if list(args[:2]) == [cli, "login"]:
            assert kwargs["user"] == pwd.getpwnam(m.AGENT).pw_uid != 0
            assert kwargs["env"]["HOME"] == str(m.AGENT_HOME)
            if args[2] == "--device-auth":
                logins.append(True)
                return real_subprocess(["touch", marker], **kwargs)
            assert args[2] == "status"
            return real_subprocess(["test", "-f", marker], **kwargs)
        return real_subprocess(args, **kwargs)

    with patch.object(subprocess, "run", simulate_login), patch("getpass.getpass", return_value=""):
        with patch("builtins.input", return_value="9"):
            m.main(m.menu())
        first = m.AGENT_KEY.read_text()
        assert m.worker_key_valid(first.strip())
        assert m.AGENT_KEY.stat().st_mode & 0o777 == 0o640
        assert marker.stat().st_uid == pwd.getpwnam(m.AGENT).pw_uid
        help_text = original_run(cli, "exec", "--help", capture_output=True, text=True).stdout
        for flag in ("--ignore-user-config", "--ephemeral", "--skip-git-repo-check", "--sandbox", "--output-last-message"):
            assert flag in help_text
        m.main(["codex", "setup"])
        assert logins == [True] and m.AGENT_KEY.read_text() == first
        admin = m.config()["Authentication"]["AdminToken"]
        members = m.local_api("GET", "kitchen/members", admin)
        assert sum(member["role"] == "Worker" for member in members) == 1
        for invalid in [admin, m.config()["Authentication"]["ReadToken"], "0" * 64]:
            with patch("getpass.getpass", return_value=invalid):
                try:
                    m.main(["codex", "setup"])
                    raise AssertionError("Invalid worker key accepted")
                except ValueError as exc:
                    assert "Ugyldig agentnøgle" in str(exc)
            assert m.AGENT_KEY.read_text() == first
        pasted = m.local_api("POST", "kitchen/workers", admin, {"name": "Home Assistant"})["token"]
        with patch("getpass.getpass", return_value=pasted):
            m.main(["codex", "setup"])
        assert m.AGENT_KEY.read_text().strip() == pasted
        assert m.local_api("GET", "kitchen/connection", admin)["workerOnline"]
        installed_cli = cli.rename(cli.with_name("codex-installed"))
        try:
            shutil.copyfile("/tests/codex-recipe.py", cli)
            cli.chmod(0o755)
            before = m.local_api("GET", "recipes", admin)["totalCount"]
            calendar = "mealplans/upcoming?from=2026-12-05&days=7"
            meals = m.local_api("GET", calendar, admin)
            try:
                m.local_api("POST", "kitchen/connection/test-codex?language=en", admin)
                raise AssertionError("Invalid generated recipe accepted")
            except HTTPError as exc:
                assert exc.code == 502
            recipe = m.local_api("POST", "kitchen/connection/test-codex", admin)
            assert recipe["name"] == "Bønnegryde fra containertesten" and recipe["steps"] and recipe["ingredients"]
            state = m.local_api("GET", "kitchen/connection", admin)
            assert state["provider"] == "environment" and state["serverTarget"] == "codex" and state["containerOnline"]
            options = {"model": "gpt-6.2-sol", "effort": "low"}
            saved = m.local_api("PUT", "kitchen/connection", admin, {
                "provider": "environment", "model": "", "endpoint": "", "version": state["version"], "codex": options})
            assert saved["codex"] == options
            assert m.local_api("POST", "kitchen/connection/test", admin) == {"ok": True, "target":"codex", "recipe":recipe}
            assert m.local_api("POST", "recipes/suggest", admin, {"description":"Bønner til aftensmad"}) == recipe
            assert m.local_api("GET", "recipes", admin)["totalCount"] == before
            assert m.local_api("GET", calendar, admin) == meals
            m.local_api("POST", "weeks/2035-05-05/generate?source=library", admin)
            # Exercise the installed worker with a week longer than the presence window.
            route = "weeks/2036-06-07/jobs/" + str(uuid4())
            payload = {"action":"generate", "source":"provider", "expected":[], "withPhotos":False}
            request = Request(f"http://127.0.0.1:{m.PORT}/api/" + route, method="POST",
                              data=json.dumps(payload).encode(),
                              headers={"Authorization":"Bearer " + admin, "Content-Type":"application/json"})
            with urlopen(request, timeout=5) as reply:
                assert reply.status == 202
                run_id = json.load(reply)["id"]
            # Close the initiating connection and reattach while the installed CLI is busy.
            for _ in range(20):
                if m.local_api("GET", "kitchen/connection", admin)["containerBusy"]:
                    break
                time.sleep(.5)
            else:
                raise AssertionError("Container did not pick up the week")
            time.sleep(32)
            replay = m.local_api("POST", route, admin, payload)
            assert replay["id"] == run_id and replay["status"] == "running" and replay["lastHeartbeat"]
            assert replay["requestedCodex"] == options
            assert "container_picked_up" in [e["code"] for e in replay["events"]]
            for _ in range(90):
                report = m.local_api("GET", route, admin)
                if report["status"] != "running":
                    break
                time.sleep(.5)
            assert report["status"] == "ok", report
            assert len(m.local_api("GET", "mealplans/upcoming?from=2036-06-07&days=7", admin)) == 7
            draft = m.local_api("POST", "mealplans/generate", admin, {"startDate":"2035-05-12","days":2,"useAi":True})
            assert len(draft["meals"]) == 2
            interrupted = "weeks/2036-06-14/jobs/" + str(uuid4())
            m.local_api("POST", interrupted, admin, payload)
            for _ in range(25):
                if m.local_api("GET", "kitchen/connection", admin)["containerBusy"]:
                    break
                time.sleep(.5)
            else:
                raise AssertionError("Container did not pick up the restart test")
            original_run("systemctl", "restart", "mealplanner.service")
            m.healthy()
            report = m.local_api("GET", interrupted, admin)
            assert (report["status"], report["reason"]) == ("interrupted", "restart"), report
            assert m.local_api("POST", interrupted, admin, payload)["status"] == "interrupted"
            assert m.local_api("GET", "mealplans/upcoming?from=2036-06-14&days=7", admin) == []
            assert m.local_api("GET", route, admin)["status"] == "ok"
        finally:
            installed_cli.replace(cli)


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
    timer = configparser.ConfigParser()
    timer.read(Path("/etc/systemd/system") / m.TIMER)
    schedule = subprocess.check_output(
        ["systemd-analyze", "calendar", "--base-time=2026-01-15 00:00:00", "--iterations=5", timer["Timer"]["OnCalendar"]],
        text=True, env=dict(os.environ, TZ="UTC", LC_ALL="C"))
    for when in ("15 04", "15 10", "15 16", "15 22", "16 04"):
        assert f"2026-01-{when}:00:00" in schedule, schedule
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
    exercise_codex()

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
