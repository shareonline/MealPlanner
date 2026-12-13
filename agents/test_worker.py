import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import time
import unittest
from unittest.mock import Mock, patch

import worker


class WorkerTests(unittest.TestCase):
    def test_codex_contract_and_large_input(self):
        prompt = "Bønner og løg\n" * 25000

        def fake_cli(executable, args, source, directory, env, deadline, limit, heartbeat):
            self.assertEqual(source.read().decode(), prompt)
            self.assertNotIn("MEALPLANNER_TOKEN", env)
            self.assertEqual(args[args.index("--model") + 1], "gpt-6.3-astra")
            self.assertIn("model_reasoning_effort=low", args)
            schema = json.loads(Path(args[args.index("--output-schema") + 1]).read_text())
            recipes = schema["properties"]["recipes"]
            self.assertEqual((recipes["minItems"], recipes["maxItems"]), (1, 1))
            self.assertIn("ingredients", recipes["items"]["required"])
            Path(args[args.index("-o") + 1]).write_text('{"recipes":[{}]}', encoding="utf-8")

        with patch.dict(os.environ, MEALPLANNER_TOKEN="secret"), patch.object(worker, "run_cli", fake_cli):
            self.assertEqual(worker.generate("codex", "codex", prompt, 1,
                             codex={"model": "gpt-6.3-astra", "effort": "low"}), {"recipes": [{}]})

    def test_json_jobs_have_no_recipe_schema_or_default_model_override(self):
        def fake_cli(executable, args, *unused):
            self.assertNotIn("--output-schema", args)
            self.assertNotIn("--model", args)
            self.assertFalse(any("model_reasoning_effort" in arg for arg in args))
            Path(args[args.index("-o") + 1]).write_text('{"ids":[1]}', encoding="utf-8")
        with patch.object(worker, "run_cli", fake_cli):
            self.assertEqual(worker.generate("codex", "codex", "test", None), {"ids": [1]})
        with self.assertRaises(ValueError):
            worker.codex_args({"model": "--other-flag"})
        with self.assertRaises(ValueError):
            worker.codex_args({"effort": "unknown"})

    def test_slow_reader_keeps_entire_input_and_heartbeat(self):
        heartbeat = Mock()
        data = b"x" * 500000
        with tempfile.TemporaryFile() as source:
            source.write(data)
            source.seek(0)
            result = worker.run_cli(sys.executable,
                                    ["-c", "import time,sys; time.sleep(6.2); print(len(sys.stdin.buffer.read()))"],
                                    source, os.getcwd(), os.environ, time.monotonic() + 15, 15, heartbeat)
        self.assertEqual(int(result), len(data))
        heartbeat.assert_called()

    def test_hung_cli_is_stopped(self):
        with tempfile.TemporaryFile() as source, self.assertRaises(subprocess.TimeoutExpired):
            worker.run_cli(sys.executable, ["-c", "import time; time.sleep(30)"], source, os.getcwd(),
                           os.environ, time.monotonic() + 0.1, 0.1, None)

    @patch("worker.time.sleep")
    def test_lost_ack_and_failed_transport_retry_only_the_same_post(self, sleep):
        api = Mock()
        api.call.side_effect = [TimeoutError(), worker.ApiResponseError(503, "offline"), {"id": 1}]
        self.assertEqual(worker.post(api, "claim?claimId=42"), {"id": 1})
        self.assertEqual(len(api.call.call_args_list), 3)
        for call in api.call.call_args_list:
            self.assertEqual(call.args, ("POST", "claim?claimId=42", None))
            self.assertEqual(call.kwargs["timeout"], 5)
        api.call.reset_mock()
        api.call.side_effect = worker.ApiResponseError(400, "invalid")
        with self.assertRaises(worker.ApiResponseError):
            worker.post(api, "complete", {})
        api.call.assert_called_once()

    def test_error_codes_do_not_include_output(self):
        for message, code in (("The selected model is not supported", "cli_model"),
                              ("refresh_token_reused", "cli_login"), ("stream disconnected", "cli_network"),
                              ("insufficient_quota", "cli_quota"), ("429 Too Many Requests", "cli_rate_limit")):
            self.assertEqual(worker.cli_failure("prompt\nERROR: " + message), code)
            self.assertEqual(worker.cli_failure(message), "cli_exit")
