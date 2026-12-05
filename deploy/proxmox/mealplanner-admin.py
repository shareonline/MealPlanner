#!/usr/bin/env python3
"""Install and manage MealPlanner in a dedicated Debian 13 systemd container."""
import argparse
import fcntl
import getpass
import grp
import hashlib
import ipaddress
import json
import os
from pathlib import Path
import platform
import pwd
import re
import secrets
import shutil
import subprocess
import sys
import tarfile
import tempfile
import time
from urllib.error import HTTPError
from urllib.request import build_opener, HTTPRedirectHandler, ProxyHandler, Request, urlopen

ROOT = Path("/opt/mealplanner")
CURRENT = ROOT / "current"
RELEASES = ROOT / "releases"
CONFIG = Path("/etc/mealplanner/appsettings.Production.json")
SERVICE = "mealplanner.service"
TIMER = "mealplanner-update.timer"
REPO = "shareonline/MealPlanner"
ASSET = "mealplanner-linux-x64.tar.gz"
LOCAL = "Host=/var/run/postgresql;Database=mealplanner;Username=mealplanner"
PORT = 5080
AGENT = "mealplanner-codex"
AGENT_HOME = Path("/var/lib") / AGENT
AGENT_UNIT = Path("/etc/systemd/system") / (AGENT + ".service")
AGENT_KEY = Path("/etc/mealplanner-codex/agent.key")
CLI_PREFIX = ROOT / "codex-cli"
CLI_VERSION = "0.174.0"
UNIT_MARKER = b"# Managed by MealPlanner\n"


def run(*args, **kwargs):
    return subprocess.run(args, check=True, **kwargs)


def apt(*packages):
    packages = [name for name in packages if subprocess.run(
        ["dpkg-query", "-W", "-f=${db:Status-Status}", name], capture_output=True, text=True
    ).stdout != "installed"]
    if not packages:
        return
    env = dict(os.environ, DEBIAN_FRONTEND="noninteractive")
    run("apt-get", "-o", "Acquire::Retries=4", "-o", "APT::Update::Error-Mode=any", "update", env=env)
    run("apt-get", "-o", "Acquire::Retries=4", "install", "-y", "--no-install-recommends", *packages, env=env)


def save(config):
    CONFIG.parent.mkdir(mode=0o750, parents=True, exist_ok=True)
    gid = grp.getgrnam("mealplanner").gr_gid
    os.chown(CONFIG.parent, 0, gid)
    with tempfile.NamedTemporaryFile(mode="w", dir=CONFIG.parent, delete=False) as out:
        try:
            json.dump(config, out, indent=2)
            out.write("\n")
            out.flush()
            os.fsync(out.fileno())
            os.fchown(out.fileno(), 0, gid)
            os.fchmod(out.fileno(), 0o640)
            os.replace(out.name, CONFIG)
        finally:
            Path(out.name).unlink(missing_ok=True)


def config():
    if not CONFIG.exists():
        raise ValueError("Install MealPlanner first.")
    return json.loads(CONFIG.read_text())


def postgres(mode):
    if mode == "local":
        apt("postgresql")
        run("systemctl", "enable", "--now", "postgresql")
        # These operations are idempotent on a dedicated local cluster.
        sql = r"""SELECT 'CREATE ROLE mealplanner LOGIN' WHERE NOT EXISTS
                  (SELECT FROM pg_roles WHERE rolname='mealplanner') \gexec
                 SELECT 'CREATE DATABASE mealplanner OWNER mealplanner' WHERE NOT EXISTS
                  (SELECT FROM pg_database WHERE datname='mealplanner') \gexec
        """
        run("runuser", "-u", "postgres", "--", "psql", "-X", "-v", "ON_ERROR_STOP=1",
            "-d", "postgres", input=sql, text=True)
        return LOCAL

    host = input("PostgreSQL host: ").strip()
    if not host or host.startswith("/") or "," in host:
        raise ValueError("Enter one PostgreSQL hostname or IP.")
    port = int(input("Port [5432]: ") or "5432")
    if not 1 <= port <= 65535:
        raise ValueError("Invalid PostgreSQL port.")
    database = input("Existing database [mealplanner]: ").strip() or "mealplanner"
    user = input("Database owner login [mealplanner]: ").strip() or "mealplanner"
    password = getpass.getpass("Database password: ")
    tls = input("TLS mode (verify-full / disable) [verify-full]: ").strip() or "verify-full"
    if tls not in ("verify-full", "disable"):
        raise ValueError("Select verify-full or disable.")
    fields = {"Host": host, "Port": str(port), "Database": database, "Username": user,
              "Password": password, "SSL Mode": "VerifyFull" if tls == "verify-full" else "Disable"}
    env = dict(os.environ, PGHOST=host, PGPORT=str(port), PGDATABASE=database, PGUSER=user,
               PGPASSWORD=password, PGSSLMODE=tls, PGCONNECT_TIMEOUT="8")
    if tls == "verify-full":
        ca = input("CA bundle [/etc/ssl/certs/ca-certificates.crt]: ").strip() or "/etc/ssl/certs/ca-certificates.crt"
        fields["Root Certificate"] = env["PGSSLROOTCERT"] = ca
    account = pwd.getpwnam("mealplanner")
    run("psql", "-X", "-w", "-Atqc", "SELECT 1", env=env, user=account.pw_uid,
        group=account.pw_gid, extra_groups=[], cwd="/", stdout=subprocess.DEVNULL)
    return ";".join(k + '="' + v.replace('"', '""') + '"' for k, v in fields.items())


def latest():
    req = Request(f"https://api.github.com/repos/{REPO}/releases/latest",
                  headers={"User-Agent": "mealplanner-lxc", "Accept": "application/vnd.github+json"})
    with urlopen(req, timeout=30) as reply:
        release = json.load(reply)
    version = release["tag_name"]
    if not re.fullmatch(r"v[0-9]+\.[0-9]+\.[0-9]+", version):
        raise ValueError("Latest release has an unsupported version tag.")
    asset = next((a for a in release["assets"] if a["name"] == ASSET), None)
    if not asset or not re.fullmatch(r"sha256:[0-9a-f]{64}", asset.get("digest") or ""):
        raise ValueError(f"{version} has no verified {ASSET} asset.")
    return version, asset["digest"].split(":")[1]


def download(version, digest):
    RELEASES.mkdir(parents=True, exist_ok=True)
    dest = RELEASES / version
    if dest.exists():
        if (dest / ".sha256").read_text().strip() != digest:
            raise ValueError("The published archive differs from the installed version.")
        return dest
    with tempfile.TemporaryDirectory(dir=RELEASES) as work:
        archive = Path(work) / ASSET
        url = f"https://github.com/{REPO}/releases/download/{version}/{ASSET}"
        run("curl", "--fail", "--silent", "--show-error", "--location", "--retry", "4",
            "--proto", "=https", "--proto-redir", "=https", url, "-o", archive)
        with archive.open("rb") as stream:
            if hashlib.file_digest(stream, "sha256").hexdigest() != digest:
                raise ValueError("Downloaded archive failed SHA-256 verification.")
        tree = Path(work) / "tree"
        tree.mkdir(mode=0o755)
        with tarfile.open(archive, "r:gz") as bundle:
            for member in bundle:
                if not (member.isfile() or member.isdir()):
                    raise ValueError("Unexpected link or device in the release archive.")
                bundle.extract(member, tree, filter="data")
        for path in ["api/MealPlanner.WebApi", "mealplanner-admin.py", SERVICE, TIMER, "mealplanner-update.service"]:
            if not (tree / path).is_file():
                raise ValueError(f"Incomplete release: missing {path}")
        (tree / ".sha256").write_text(digest)
        tree.rename(dest)
    return dest


def link(target, path):
    if path.exists() and not path.is_symlink():
        raise ValueError(f"Unmanaged file at {path}")
    temp = path.with_name(path.name + ".new")
    temp.unlink(missing_ok=True)
    temp.symlink_to(target)
    os.replace(temp, path)


def atomic_file(path, data, mode, gid=0):
    with tempfile.NamedTemporaryFile(dir=path.parent, delete=False) as out:
        try:
            out.write(data)
            out.flush()
            os.fchown(out.fileno(), 0, gid)
            os.fchmod(out.fileno(), mode)
            os.replace(out.name, path)
        finally:
            Path(out.name).unlink(missing_ok=True)


def managed_agent():
    return AGENT_UNIT.is_file() and AGENT_UNIT.read_bytes().startswith(UNIT_MARKER)


def wire():
    link(CURRENT / "mealplanner-admin.py", Path("/usr/local/sbin/mealplanner"))
    units = [SERVICE, TIMER, "mealplanner-update.service"]
    if managed_agent() and (CURRENT / AGENT_UNIT.name).is_file():
        units.append(AGENT_UNIT.name)
    for unit in units:
        atomic_file(Path("/etc/systemd/system") / unit, (CURRENT / unit).read_bytes(), 0o644)
    run("systemctl", "daemon-reload")
    run("systemctl", "enable", SERVICE)


def healthy():
    token = config()["Authentication"]["ReadToken"]
    req = Request(f"http://127.0.0.1:{PORT}/api/settings", headers={"Authorization": "Bearer " + token})
    deadline = time.monotonic() + 120
    while time.monotonic() < deadline:
        try:
            with urlopen(req, timeout=3) as reply:
                if "timeZoneId" in json.load(reply):
                    return
        except (OSError, ValueError):
            pass
        time.sleep(2)
    raise RuntimeError("API health check failed. See journalctl -u mealplanner.service.")


def restart():
    run("systemctl", "restart", SERVICE)
    healthy()


def reconfigure(new):
    old = config()
    save(new)
    try:
        restart()
    except BaseException:
        save(old)
        restart()
        raise


def backup_local():
    if config()["ConnectionStrings"]["MealPlanner"] != LOCAL:
        return
    folder = Path("/var/backups/mealplanner")
    folder.mkdir(mode=0o700, parents=True, exist_ok=True)
    with tempfile.NamedTemporaryFile(dir=folder, delete=False) as dump:
        path = Path(dump.name)
        try:
            run("runuser", "-u", "mealplanner", "--", "pg_dump", "-Fc", "-d", "mealplanner", stdout=dump)
            os.replace(path, folder / "before-update.dump")
        finally:
            path.unlink(missing_ok=True)


def deploy(install_mode=None, reboot=False):
    version, digest = latest()
    old = CURRENT.resolve(strict=True) if CURRENT.is_symlink() else None
    if old and old.name == version and not install_mode:
        print(f"MealPlanner {version} is current.")
        return
    if not install_mode and (not old or not CONFIG.is_file()):
        raise ValueError("Install MealPlanner first.")
    if install_mode:
        apt("curl", "ca-certificates", "libicu76", "libssl3t64", "libgssapi-krb5-2", "zlib1g",
            "libstdc++6", "tzdata", "postgresql-client")
        try:
            pwd.getpwnam("mealplanner")
        except KeyError:
            run("useradd", "--system", "--user-group", "--home-dir", "/var/lib/mealplanner",
                "--shell", "/usr/sbin/nologin", "mealplanner")
    target = download(version, digest)
    if install_mode and not CONFIG.is_file():
        conn = postgres(install_mode)
        save({"ConnectionStrings": {"MealPlanner": conn},
              "Authentication": {"ReadToken": secrets.token_hex(32), "AdminToken": secrets.token_hex(32)}})
    if old and old != target:
        backup_local()
    link(target, CURRENT)
    try:
        wire()
        restart()
    except BaseException:
        if old and target != old:
            print("Restoring the previous application release.", file=sys.stderr)
            link(old, CURRENT)
            wire()
            restart()
        raise
    print(f"MealPlanner {version} is running.")
    if managed_agent():
        run("systemctl", "--no-block", "try-restart", AGENT_UNIT.name)
    for folder in RELEASES.iterdir():
        if folder not in (old, target) and re.fullmatch(r"v[0-9]+\.[0-9]+\.[0-9]+", folder.name):
            if not folder.is_symlink() and (folder / ".sha256").is_file():
                shutil.rmtree(folder)
    if reboot:
        run("systemctl", "--no-block", "reboot")


def pairing():
    addresses = run("hostname", "-I", capture_output=True, text=True).stdout.split()
    for address in addresses:
        if ipaddress.ip_address(address).version == 4:
            print(f"API URL: http://{address}:{PORT}")
    print("Home Assistant read key:", config()["Authentication"]["ReadToken"])


class NoRedirect(HTTPRedirectHandler):
    def redirect_request(self, *args):
        return None


def local_api(method, path, token, body=None):
    req = Request(f"http://127.0.0.1:{PORT}/api/{path}", method=method,
                  data=json.dumps(body).encode() if body is not None else None,
                  headers={"Authorization": "Bearer " + token, "Content-Type": "application/json"})
    with build_opener(ProxyHandler({}), NoRedirect).open(req, timeout=15) as reply:
        return json.load(reply)


def worker_key_valid(token):
    try:
        return bool(re.fullmatch(r"[a-fA-F0-9]{64}", token)) and local_api(
            "GET", "local-agent/identity", token)["worker"]
    except HTTPError as err:
        if err.code in (401, 403):
            return False
        raise


def configure_agent_key(admin, gid):
    token = getpass.getpass("Agentnøgle fra Home Assistant (Enter for at genbruge eller oprette automatisk): ").strip()
    if token and not worker_key_valid(token):
        raise ValueError("Ugyldig agentnøgle. Brug en nøgle fra AI-forbindelse → Opret agentnøgle.")
    folder = AGENT_KEY.parent
    folder.mkdir(mode=0o750, exist_ok=True)
    os.chown(folder, 0, gid)
    os.chmod(folder, 0o750)
    if not token and AGENT_KEY.exists() and worker_key_valid(AGENT_KEY.read_text().strip()):
        print("Den gemte agentnøgle er gyldig.")
        return
    issued = None
    if not token:
        issued = local_api("POST", "kitchen/workers", admin, {"name": "Codex i MealPlanner-containeren"})
        token = issued["token"]
    try:
        atomic_file(AGENT_KEY, (token + "\n").encode(), 0o640, gid)
    except OSError:
        if issued:
            local_api("DELETE", "kitchen/members/" + issued["id"], admin)
        raise


def setup_codex():
    admin = config()["Authentication"]["AdminToken"]
    unit = (CURRENT / AGENT_UNIT.name).read_bytes()
    custom_unit = AGENT_UNIT.exists() and not managed_agent()
    if custom_unit and input("Erstat den eksisterende Codex-tjeneste og gem en sikkerhedskopi? [j/N] ").strip().lower() != "j":
        return
    try:
        account = pwd.getpwnam(AGENT)
    except KeyError:
        run("useradd", "--system", "--user-group", "--create-home", "--home-dir", AGENT_HOME,
            "--shell", "/usr/sbin/nologin", AGENT)
        account = pwd.getpwnam(AGENT)
    if (account.pw_uid == 0 or account.pw_gid != grp.getgrnam(AGENT).gr_gid
            or account.pw_dir != str(AGENT_HOME) or not AGENT_HOME.is_dir()):
        raise ValueError(f"Tjek tjenestekontoen {AGENT} og dens hjemmemappe {AGENT_HOME}.")

    cli = CLI_PREFIX / "bin/codex"
    env = {"HOME": str(AGENT_HOME), "USER": AGENT, "LOGNAME": AGENT,
           "TERM": os.environ.get("TERM", "xterm"), "PATH": "/usr/bin:/bin"}
    as_agent = dict(user=account.pw_uid, group=account.pw_gid, extra_groups=[], env=env, cwd=AGENT_HOME)
    version = subprocess.run([cli, "--version"], capture_output=True, text=True, **as_agent) if cli.is_file() else None
    if not version or version.returncode or version.stdout.strip() != "codex-cli " + CLI_VERSION:
        print("Installerer Codex CLI …", flush=True)
        apt("npm")
        run("npm", "install", "--global", "--prefix", CLI_PREFIX, "--ignore-scripts",
            "--include=optional", "--no-audit", "--no-fund", "@openai/codex@" + CLI_VERSION)
        run(cli, "--version", **as_agent)
    if subprocess.run([cli, "login", "status"], capture_output=True, **as_agent).returncode:
        print("Åbn linket fra Codex på din telefon eller computer og godkend enhedskoden. "
              "Aktivér om nødvendigt login med enhedskode i din ChatGPT-kontos sikkerhedsindstillinger.", flush=True)
        run(cli, "login", "--device-auth", **as_agent)
        run(cli, "login", "status", **as_agent)
    else:
        print("Codex er allerede logget ind.")
    configure_agent_key(admin, account.pw_gid)
    if custom_unit:
        with tempfile.NamedTemporaryFile(prefix=AGENT_UNIT.name + ".backup-", dir=AGENT_UNIT.parent, delete=False) as out:
            out.write(AGENT_UNIT.read_bytes())
            print("Tidligere tjeneste gemt i", out.name)
    atomic_file(AGENT_UNIT, unit, 0o644)
    run("systemctl", "daemon-reload")
    run("systemctl", "restart", AGENT_UNIT.name)
    run("systemctl", "enable", AGENT_UNIT.name)
    print("Agenten er forbundet til MealPlanner og starter automatisk efter genstart. "
          "Vælg ‘Serverens opsætning’ under AI-forbindelse i Home Assistant, og tryk ‘Test den gemte forbindelse’.")


def menu():
    options = [
        ("Vis forbindelsesoplysninger til Home Assistant", ["pair"]),
        ("Brug PostgreSQL i denne container", ["database", "local"]),
        ("Brug en eksisterende PostgreSQL-server", ["database", "external"]),
        ("Forny administratornøglen", ["key", "rotate", "admin"]),
        ("Forny læsenøglen til Home Assistant", ["key", "rotate", "read"]),
        ("Installér seneste version og genstart containeren", ["update", "--reboot"]),
        ("Aktivér automatiske opdateringer og genstart", ["auto-update", "on"]),
        ("Slå automatiske opdateringer fra", ["auto-update", "off"]),
        ("Opsæt Codex-agent i containeren", ["codex", "setup"]),
    ]
    for index, (name, _) in enumerate(options, 1):
        print(f"{index}) {name}")
    selection = input("Vælg et nummer (Enter for at afslutte): ").strip()
    if not selection:
        return None
    if not selection.isdigit() or not 1 <= int(selection) <= len(options):
        raise ValueError("Ugyldigt menupunkt.")
    return options[int(selection) - 1][1]


def arguments(argv):
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest="command", required=True)
    for name in ("install", "database"):
        commands.add_parser(name).add_argument("mode", choices=["local", "external"])
    commands.add_parser("pair")
    commands.add_parser("codex").add_argument("action", choices=["setup"])
    commands.add_parser("ai").add_argument("provider", choices=["openai", "anthropic", "off"])
    key = commands.add_parser("key")
    key.add_argument("action", choices=["show", "rotate"])
    key.add_argument("role", choices=["admin", "read"])
    commands.add_parser("update").add_argument("--reboot", action="store_true")
    commands.add_parser("auto-update").add_argument("setting", choices=["on", "off", "status"])
    return parser.parse_args(argv)


def main(argv):
    args = arguments(argv)
    os.umask(0o022)
    if os.getuid() != 0:
        raise ValueError("Use the root shell inside the MealPlanner container.")
    # A Proxmox console or 'su' can inherit a PATH without administrative tools.
    os.environ["PATH"] = "/usr/local/sbin:/usr/local/bin:/usr/sbin:/usr/bin:/sbin:/bin"
    if args.command == "install" or (args.command == "update" and args.reboot):
        if subprocess.run(["systemd-detect-virt", "--quiet", "--container"]).returncode:
            raise ValueError("This operation must run inside the MealPlanner container.")
    if args.command == "install" and (platform.machine() != "x86_64" or
                                      platform.freedesktop_os_release().get("VERSION_ID") != "13" or
                                      platform.freedesktop_os_release().get("ID") != "debian"):
        raise ValueError("Use a dedicated Debian 13 amd64 container.")
    with open("/run/mealplanner-admin.lock", "a") as lock:
        fcntl.flock(lock, fcntl.LOCK_EX)
        if args.command == "install":
            deploy(install_mode=args.mode)
            print("Run 'mealplanner pair' to display the API address and Home Assistant read key.")
        elif args.command == "update":
            deploy(reboot=args.reboot)
        elif args.command == "database":
            new = config()
            new["ConnectionStrings"]["MealPlanner"] = postgres(args.mode)
            reconfigure(new)
            print("Database changed and API verified.")
        elif args.command == "key":
            key = args.role.title() + "Token"
            new = config()
            if args.action == "rotate":
                new["Authentication"][key] = secrets.token_hex(32)
                reconfigure(new)
            print(new["Authentication"][key])
        elif args.command == "ai":
            new = config()
            provider = {"openai": "OpenAI", "anthropic": "Anthropic"}.get(args.provider)
            if provider:
                model = input("Text model ID: ").strip()
                key = getpass.getpass("Provider API key: ").strip()
                if not model or not key:
                    raise ValueError("Both model ID and key are required.")
            for name in ("OpenAI", "Anthropic"):
                new.setdefault(name, {}).pop("TextModel", None)
                if name == "Anthropic" or not new[name].get("ImageModel"):
                    new[name].pop("ApiKey", None)
            if provider:
                new[provider].update({"TextModel": model, "ApiKey": key})
            reconfigure(new)
            print("Text generation settings saved.")
        elif args.command == "pair":
            pairing()
        elif args.command == "codex":
            setup_codex()
        elif args.setting == "status":
            print(subprocess.run(["systemctl", "is-enabled", TIMER], capture_output=True, text=True).stdout.strip())
        else:
            run("systemctl", "enable" if args.setting == "on" else "disable", "--now", TIMER)


if __name__ == "__main__":
    try:
        args = sys.argv[1:] or menu()
        if args:
            main(args)
    except (OSError, ValueError, RuntimeError, subprocess.CalledProcessError, EOFError) as err:
        sys.exit(f"MealPlanner: {err}")
