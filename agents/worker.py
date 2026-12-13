"""Service weekly generation requests with a locally signed-in Codex or Claude CLI."""
import argparse
from http.client import HTTPException
import json
import os
import re
from pathlib import Path
import shutil
import signal
import socket
import subprocess
import sys
import tempfile
import time
from uuid import UUID, uuid4

from mealplanner_client import ApiResponseError, MealPlanner


def dinner_schema(days):
    def obj(**fields):
        return {"type": "object", "properties": fields, "required": list(fields), "additionalProperties": False}

    text, number, integer = {"type": "string"}, {"type": "number"}, {"type": "integer"}
    strings = {"type": "array", "items": text}
    ingredient = obj(name=text, quantity={"type": ["number", "null"]},
                     unit={"type": "string", "enum": ["Gram", "Kilogram", "Millilitre", "Litre", "Piece",
                                                       "Teaspoon", "Tablespoon", "Pinch", "ToTaste"]})
    recipe = obj(name=text, description=text, baseServings=integer, preparationMinutes=integer,
                 cookingMinutes=integer, difficulty={"type": "string", "enum": ["Easy", "Medium", "Advanced"]},
                 nutritionPerServing=obj(calories=number, proteinGrams=number, carbohydrateGrams=number, fatGrams=number),
                 tags=strings, ingredients={"type": "array", "items": ingredient}, steps=strings,
                 sourceSlug={"type": ["string", "null"], "description": "Use null without a supplied source."},
                 adaptationNotes=text)
    return obj(recipes={"type": "array", "items": recipe, "minItems": days, "maxItems": days})


def codex_args(options):
    model, effort = options.get("model"), options.get("effort")
    if model not in (None, "gpt-6-luna", "gpt-6.2-sol", "gpt-6.3-astra") or effort not in (None, "low", "medium", "high"):
        raise ValueError("Invalid Codex options.")
    return (["--model", model] if model else []) + (["-c", "model_reasoning_effort=" + effort] if effort else [])


def generate(executable, agent, prompt, days=7, heartbeat=None, codex=None):
    with tempfile.TemporaryDirectory(prefix="mealplanner-") as directory:
        output = Path(directory) / "week.json"
        if agent == "codex":
            args = ["exec", "--ignore-user-config", "--ephemeral", "--skip-git-repo-check",
                    "--sandbox", "read-only", "-c", "features.shell_tool=false", *codex_args(codex or {})]
            if days is not None:
                schema = Path(directory) / "schema.json"
                schema.write_text(json.dumps(dinner_schema(days)), encoding="utf-8")
                args.extend(["--output-schema", str(schema)])
            args.extend(["-o", str(output), "-"])
        else:
            args = ["-p", "--tools", "", "--strict-mcp-config", "--mcp-config", '{"mcpServers":{}}',
                    "--no-session-persistence", "--output-format", "text"]
        env = {k: v for k, v in os.environ.items() if not k.startswith("MEALPLANNER_")}
        limit = 300 if days and days > 1 else 155
        deadline = time.monotonic() + limit
        # A timed-out communicate() can leave a large prompt partially written to a pipe.
        # An anonymous file lets the CLI read at its own pace across heartbeat intervals.
        with tempfile.TemporaryFile(dir=directory) as source:
            source.write(prompt.encode("utf-8"))
            source.seek(0)
            stdout = run_cli(executable, args, source, directory, env, deadline, limit, heartbeat)
        text = output.read_text(encoding="utf-8") if agent == "codex" else stdout
        text = text.strip().removeprefix("\ufeff")
        text = re.sub(r"\A```(?:json)?\s*|\s*```\Z", "", text, flags=re.IGNORECASE)
        menu = json.loads(text)
        if not isinstance(menu, dict):
            raise ValueError("Expected a JSON object.")
        if days is not None and (not isinstance(menu.get("recipes"), list) or len(menu["recipes"]) != days):
            raise ValueError(f"Expected {days} recipes.")
        return menu


def run_cli(executable, args, source, directory, env, deadline, limit, heartbeat):
    with subprocess.Popen([executable, *args], text=True, encoding="utf-8", errors="replace", cwd=directory, env=env,
                          stdin=source, stdout=subprocess.PIPE, stderr=subprocess.PIPE,
                          start_new_session=os.name == "posix") as process:
        try:
            while True:
                remaining = deadline - time.monotonic()
                if remaining <= 0:
                    raise subprocess.TimeoutExpired(executable, limit)
                try:
                    stdout, stderr = process.communicate(timeout=min(remaining, 6))
                    break
                except subprocess.TimeoutExpired:
                    if heartbeat:
                        heartbeat()
            if process.returncode:
                raise subprocess.CalledProcessError(process.returncode, executable, stderr=stderr)
            return stdout
        finally:
            if process.poll() is None:
                try:
                    if os.name == "posix":
                        os.killpg(process.pid, signal.SIGKILL)
                    else:
                        process.kill()
                except ProcessLookupError:
                    pass


def cli_failure(stderr):
    # Inspect CLI error lines only. Never send provider output, prompts or tokens back to the API.
    errors = " ".join(line.lower() for line in (stderr or "").splitlines() if line.lstrip().lower().startswith("error:"))
    if any(code in errors for code in ("insufficient_quota", "usage_limit_reached", "usage limit")):
        return "cli_quota"
    if any(code in errors for code in ("401 unauthorized", "invalid_api_key", "refresh_token_expired", "token expired",
                                       "refresh_token_reused", "please log in", "please sign in")):
        return "cli_login"
    if "rate_limit" in errors or "429 too many requests" in errors:
        return "cli_rate_limit"
    if any(code in errors for code in ("model_not_found", "unsupported_value", "reasoning.effort", "reasoning_effort")) or (
            "model" in errors and any(x in errors for x in ("not supported", "not available", "does not exist", "do not have access"))):
        return "cli_model"
    if any(code in errors for code in ("stream disconnected", "error sending request", "connection reset", "timed out",
                                       "502 bad gateway", "503 service unavailable", "504 gateway timeout")):
        return "cli_network"
    return "cli_exit"


def post(api, path, body=None, attempts=3):
    """Retry transport failures with the same claim or job ID. Never rerun inference here."""
    for attempt in range(attempts):
        try:
            return api.call("POST", path, body, timeout=5)
        except (HTTPException, OSError, ValueError, ApiResponseError) as err:
            if isinstance(err, ApiResponseError) and err.status < 500 and err.status not in (408, 429):
                raise
            if attempt + 1 == attempts:
                raise RuntimeError("API communication failed") from err
            time.sleep(1 + attempt)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("agent", choices=["codex", "claude"])
    args = parser.parse_args()
    executable = shutil.which(args.agent)
    if not executable:
        parser.error(f"Install {args.agent} and sign in first.")
    api = MealPlanner()
    claim_path = "local-agent/claim?jsonResults=true"
    container = args.agent == "codex" and os.environ.get("MEALPLANNER_CONTAINER_CODEX") == "1"
    if container:
        claim_path += "&containerCodex=true"
        release = Path(__file__).resolve().parents[1].name
        if re.fullmatch(r"v[0-9]+[.][0-9]+[.][0-9]+", release):
            claim_path += "&release=" + release
    notify_socket = os.environ.pop("NOTIFY_SOCKET", None)
    print(f"Waiting for MealPlanner weeks using {args.agent}.", flush=True)
    while True:
        try:
            job = post(api, claim_path + "&claimId=" + str(uuid4()), attempts=2)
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
                    def heartbeat():
                        try:
                            api.call("POST", path + "/heartbeat", timeout=4)
                        except (HTTPException, OSError, ValueError, ApiResponseError) as err:
                            if isinstance(err, ApiResponseError) and err.status in (401, 403, 404, 410):
                                raise
                            print(f"{path}: heartbeat failed ({getattr(err, 'status', type(err).__name__)}); retrying.", flush=True)
                    result = generate(executable, args.agent, job["prompt"], days, heartbeat if job.get("heartbeat") else None,
                                      job.get("codex") if container else None)
                    post(api, path + ("/json" if json_result else "/complete"), result)
                except ApiResponseError as err:
                    print(f"{path}: HTTP {err.status}.", file=sys.stderr, flush=True)
                    if err.status not in (401, 403, 404, 410):
                        post(api, path + "/fail?reason=" + ("invalid_recipe" if err.status in (400, 422) else "delivery"))
                except subprocess.TimeoutExpired:
                    print("Generation exceeded the CLI time limit.", file=sys.stderr, flush=True)
                    post(api, path + "/fail?timedOut=true")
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
                    post(api, path + "/fail?reason=" + reason)
        except (OSError, RuntimeError) as err:
            print(f"MealPlanner communication failed ({getattr(err, 'status', type(err).__name__)}).", file=sys.stderr, flush=True)
        time.sleep(4)


if __name__ == "__main__":
    try:
        main()
    except KeyboardInterrupt:
        pass
