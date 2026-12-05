"""Regression tests for the HTTP contract and household-local week boundaries."""

from datetime import date, datetime, timezone
from unittest import IsolatedAsyncioTestCase
from unittest.mock import AsyncMock

from aiohttp import ClientSession, web
from aiohttp.test_utils import TestServer

from custom_components.mealplanner.api import ApiError, InvalidAuth, Missing, PlannerClient, normalize_url
from custom_components.mealplanner.schedule import load_week


class ScheduleTests(IsolatedAsyncioTestCase):
    async def test_friday_in_copenhagen_includes_next_saturdays_dinner(self):
        client = AsyncMock()
        client.settings.return_value = {"timeZoneId": "Europe/Copenhagen", "weekStartsOn": "Saturday"}
        client.meals.return_value = [{"date": d, "type": t} for d, t in [
            ("2026-12-05", "Dinner"), ("2026-12-04", "Dinner"), ("2026-12-04", "Lunch")]]
        week = await load_week(client, datetime(2026, 12, 3, 23, 30, tzinfo=timezone.utc))
        client.meals.assert_awaited_once_with(date(2026, 11, 28), 8)
        self.assertEqual(week.today.isoformat(), "2026-12-04")
        self.assertEqual([m["type"] for m in week.meals], ["Lunch", "Dinner"])
        self.assertEqual(week.dinner(1)["date"], "2026-12-05")

    async def test_start_override_dst_and_empty_calendar(self):
        client = AsyncMock()
        client.settings.return_value = {"timeZoneId": "Europe/Copenhagen", "weekStartsOn": "Saturday"}
        client.meals.return_value = []
        week = await load_week(client, datetime(2026, 3, 29, 22, 30, tzinfo=timezone.utc), "Monday")
        client.meals.assert_awaited_once_with(date(2026, 3, 30), 7)
        self.assertIsNone(week.dinner())
        self.assertIsNone(week.average("calories"))

    async def test_credentials_failures_missing_image_and_redirects(self):
        hits = []
        async def handler(request):
            hits.append((request.path, request.headers.get("Authorization")))
            if request.path.endswith("/settings"):
                return web.json_response({"timeZoneId": "Europe/Copenhagen", "weekStartsOn": "Saturday"})
            if request.path.endswith("/image"):
                raise web.HTTPNotFound
            if request.path.endswith("/upcoming"):
                raise web.HTTPFound(location="/unexpected")
            raise web.HTTPUnauthorized
        app = web.Application()
        app.router.add_get("/{path:.*}", handler)
        rid = "574b4a1a-6c77-43c6-b891-e8f0d26c94bf"
        async with TestServer(app) as server, ClientSession() as session:
            client = PlannerClient(session, str(server.make_url("/household/")), "test-read-token")
            self.assertEqual((await client.settings())["weekStartsOn"], "Saturday")
            with self.assertRaises(Missing):
                await client.image(rid, True)
            with self.assertRaises(InvalidAuth):
                await client.recipe(rid, 1)
            with self.assertRaises(ApiError):
                await client.meals(date(2026,12,5), 7)
        self.assertTrue(all(path.startswith("/household/api/") and auth == "Bearer test-read-token" for path, auth in hits))
        self.assertEqual(len(hits), 4)

    def test_base_url_validation(self):
        for url in ("file:///etc", "https://user:pass@example.com", "https://example.com/?token=x"):
            with self.subTest(url=url), self.assertRaises(ValueError):
                normalize_url(url)
        self.assertEqual(normalize_url(" HTTPS://Example.com/nested/ "), "https://example.com/nested")
