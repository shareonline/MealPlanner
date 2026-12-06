"""Shared authenticated client for the workstation worker and MCP server."""
import json
import os
from pathlib import Path
from urllib.error import HTTPError
from urllib.parse import urlsplit
from urllib.request import build_opener, HTTPRedirectHandler, Request


class NoRedirect(HTTPRedirectHandler):
    def redirect_request(self, *args):
        return None


class ApiResponseError(RuntimeError):
    def __init__(self, status, title):
        self.status = status
        super().__init__(f"MealPlanner HTTP {status}: {str(title)[:250]}")


class MealPlanner:
    def __init__(self):
        self.base = os.environ["MEALPLANNER_URL"].rstrip("/")
        url = urlsplit(self.base)
        if url.scheme not in ("http", "https") or not url.hostname or url.username or url.password or url.query or url.fragment:
            raise ValueError("Set MEALPLANNER_URL to the API server address.")
        path = os.environ.get("MEALPLANNER_TOKEN_FILE")
        self.token = Path(path).read_text().strip() if path else os.environ["MEALPLANNER_TOKEN"]
        self.http = build_opener(NoRedirect)

    def call(self, method, path, body=None, *, timeout=220):
        data = json.dumps(body).encode() if body is not None else None
        req = Request(self.base + "/api/" + path, data=data, method=method,
                      headers={"Authorization": "Bearer " + self.token, "Content-Type": "application/json"})
        try:
            with self.http.open(req, timeout=timeout) as response:
                return None if response.status == 204 else json.load(response)
        except HTTPError as err:
            try:
                title = json.load(err).get("title", err.reason)
            except (ValueError, AttributeError):
                title = err.reason
            raise ApiResponseError(err.code, title) from None
