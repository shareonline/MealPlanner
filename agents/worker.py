"""Service weekly generation requests with a locally signed-in Codex or Claude CLI."""
import argparse
from concurrent.futures import ThreadPoolExecutor, wait
import json
import os
import re
from pathlib import Path
import shutil
import socket
import subprocess
import sys
import tempfile
import time
from uuid import UUID

from mealplanner_client import MealPlanner


def generate(executable, agent, prompt, days=7):
    with tempfile.TemporaryDirectory(prefix="mealplanner-") as directory:
        output = Path(directory) / "week.json"
        if agent == "codex":
            args = ["exec", "--ignore-user-config", "--ephemeral", "--skip-git-repo-check",
                    "--sandbox", "read-only", "-c", "features.shell_tool=false", "-o", str(output), "-"]
        else:
            args = ["-p", "--tools", "", "--strict-mcp-config", "--mcp-config", '{"mcpServers":{}}',
                    "--no-session-persistence", "--output-format", "text"]
        env = {k: v for k, v in os.environ.items() if not k.startswith("MEALPLANNER_")}
        result = subprocess.run([executable, *args], input=prompt, text=True, encoding="utf-8",
                                cwd=directory, env=env, capture_output=True, timeout=300 if days and days > 1 else 155, check=True)
        text = output.read_text(encoding="utf-8") if agent == "codex" else result.stdout
        text = text.strip().removeprefix("```json").removesuffix("```").strip()
        menu = json.loads(text)
        if not isinstance(menu, dict):
            raise ValueError("Expected a JSON object.")
        if days is not None and (not isinstance(menu.get("recipes"), list) or len(menu["recipes"]) != days):
            raise ValueError(f"Expected {days} recipes.")
        return menu


def cli_failure(stderr):
    # Inspect CLI error lines only. Never send provider output, prompts or tokens back to the API.
    errors = " ".join(line.lower() for line in (stderr or "").splitlines() if line.lstrip().lower().startswith("error:"))
    if any(code in errors for code in ("insufficient_quota", "usage_limit_reached", "usage limit")):
        return "cli_quota"
    if any(code in errors for code in ("401 unauthorized", "invalid_api_key", "refresh_token_expired", "token expired")):
        return "cli_login"
    if "rate_limit" in errors or "429 too many requests" in errors:
        return "cli_rate_limit"
    return "cli_exit"


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("agent", choices=["codex", "claude"])
    args = parser.parse_args()
    executable = shutil.which(args.agent)
    if not executable:
        parser.error(f"Install {args.agent} and sign in first.")
    api = MealPlanner()
    claim_path = "local-agent/claim"
    if args.agent == "codex" and os.environ.get("MEALPLANNER_CONTAINER_CODEX") == "1":
        claim_path += "?containerCodex=true&jsonResults=true"
        release = Path(__file__).resolve().parents[1].name
        if re.fullmatch(r"v[0-9]+[.][0-9]+[.][0-9]+", release):
            claim_path += "&release=" + release
    notify_socket = os.environ.pop("NOTIFY_SOCKET", None)
    print(f"Waiting for MealPlanner weeks using {args.agent}.", flush=True)
    while True:
        try:
            job = api.call("POST", claim_path)
            if notify_socket:
                address = "\0" + notify_socket[1:] if notify_socket.startswith("@") else notify_socket
                with socket.socket(socket.AF_UNIX, socket.SOCK_DGRAM) as sock:
                    sock.sendto(b"READY=1", address)
                notify_socket = None
            if job:
                path = "local-agent/" + str(UUID(job["id"]))
                try:
                    json_result = job.get("jsonResult") is True
                    days = None if json_result else job.get("days", 7)
                    with ThreadPoolExecutor(max_workers=1) as pool:
                        task = pool.submit(generate, executable, args.agent, job["prompt"], days)
                        if job.get("heartbeat"):
                            while not wait([task], timeout=6).done:
                                try:
                                    api.call("POST", path + "/heartbeat", timeout=4)
                                except (OSError, RuntimeError) as err:
                                    print(f"Heartbeat failed ({type(err).__name__}).", file=sys.stderr, flush=True)
                        result = task.result()
                    api.call("POST", path + ("/json" if json_result else "/complete"), result)
                except subprocess.TimeoutExpired:
                    print("Generation exceeded the CLI time limit.", file=sys.stderr, flush=True)
                    api.call("POST", path + "/fail?timedOut=true")
                except (OSError, ValueError, subprocess.SubprocessError, RuntimeError) as err:
                    print(f"Generation failed ({type(err).__name__}).", file=sys.stderr, flush=True)
                    if isinstance(err, subprocess.CalledProcessError):
                        reason = cli_failure(err.stderr)
                    elif isinstance(err, ValueError):
                        reason = "invalid_json"
                    elif isinstance(err, RuntimeError):
                        reason = "delivery"
                    else:
                        reason = "cli_io"
                    api.call("POST", path + "/fail?reason=" + reason)
        except (OSError, RuntimeError) as err:
            print(str(err), file=sys.stderr)
        time.sleep(4)


if __name__ == "__main__":
    try:
        main()
    except KeyboardInterrupt:
        pass
