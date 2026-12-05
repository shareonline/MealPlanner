"""Boot real Home Assistant in a temporary config and exercise the installed integration.

Pass MEALPLANNER_TEST_URL and MEALPLANNER_TEST_TOKEN_FILE for a real API with a
published meal this week and an uploaded image. Otherwise use the local API fixture.
Run from the MealPlanner repository root on Linux with Home Assistant installed.
"""

import asyncio
import base64
from datetime import date, datetime, timedelta, timezone
import os
from pathlib import Path
import shutil
import socket
import tempfile
from uuid import uuid4

from aiohttp import ClientSession, web
from aiohttp.test_utils import TestServer

from homeassistant import bootstrap, loader
from homeassistant.components import frontend
from homeassistant.config_entries import ConfigEntryState
from homeassistant.core import HomeAssistant
from homeassistant.helpers import entity_registry as er

ROOT = Path(__file__).resolve().parents[2]
WEBP = base64.b64decode("UklGRjAAAABXRUJQVlA4ICQAAABwAQCdASoQAAwAAUAmJYwCdAIigAD+8U2tcXNkRRYYTA7AAAA=")


def fixture(token):
    today = datetime.now(timezone.utc).date()
    recipe = {"id": str(uuid4()), "revision": 2, "version": str(uuid4()), "name": "Chili con carne",
              "description": "Mild chili", "baseServings": 2, "preparationMinutes": 10, "cookingMinutes": 25,
              "totalMinutes": 35, "difficulty": "Easy", "tags": [], "imageUrl": "/protected/image",
              "nutritionPerServing": {"calories": 550, "proteinGrams": 40, "carbohydrateGrams": 59, "fatGrams": 15}}
    async def get(request):
        if request.headers.get("Authorization") != "Bearer " + token:
            raise web.HTTPUnauthorized
        path = request.match_info["path"]
        if path == "settings":
            return web.json_response({"timeZoneId": "UTC", "weekStartsOn": "Saturday"})
        if path == "mealplans/upcoming":
            start = date.fromisoformat(request.query["from"])
            if not start <= today < start + timedelta(days=int(request.query["days"])):
                return web.json_response([])
            return web.json_response([{"date": today.isoformat(), "mealType": "Dinner", "servings": 2,
                                       "cookServings": 2, "leftoverFrom": None, "recipe": recipe}])
        if path == f"recipes/{recipe['id']}/image":
            return web.Response(body=WEBP, content_type="image/webp")
        if path == f"recipes/{recipe['id']}" and request.query.get("revision") == "2":
            return web.json_response({"recipe": recipe, "steps": ["Simmer"], "ingredients": [{"name": "Beans", "quantity": 200, "unit": "Gram"}]})
        raise web.HTTPNotFound
    app = web.Application()
    app.router.add_get("/api/{path:.*}", get)
    return TestServer(app)


async def verify(hass, url, token, port):
    flow = hass.config_entries.flow
    result = await flow.async_init("mealplanner", context={"source": "user"})
    assert result["step_id"] == "user", result
    bad = await flow.async_configure(result["flow_id"], {"url": url, "api_token": "invalid"})
    assert bad["errors"] == {"base": "invalid_auth"}, bad
    result = await flow.async_configure(result["flow_id"], {"url": url, "api_token": token})
    assert result["type"] == "create_entry", result["type"]
    await hass.async_block_till_done()
    entry = result["result"]
    assert entry.state == ConfigEntryState.LOADED, entry.state
    panel = hass.data[frontend.DATA_PANELS]["mealplanner"]
    assert panel.sidebar_title == "MealPlanner" and not panel.require_admin
    panel_module = panel.config["_panel_custom"]
    assert panel_module["name"] == "mealplanner-panel"
    registry = er.async_get(hass)
    entities = er.async_entries_for_config_entry(registry, entry.entry_id)
    assert len(entities) == 11, [e.entity_id for e in entities]
    week_id = registry.async_get_entity_id("sensor", "mealplanner", entry.entry_id + "_week")
    week = hass.states.get(week_id)
    assert week and int(week.state) == len(week.attributes["meals"]) > 0
    meal = next(m for m in week.attributes["meals"] if m["image"])
    cal = next(e.entity_id for e in entities if e.domain == "calendar")
    events = await hass.services.async_call("calendar", "get_events", {"start_date_time": week.attributes["start_date"] + " 00:00:00",
        "duration": {"days": 7}, "entity_id": cal}, blocking=True, return_response=True)
    assert any(e["summary"] == meal["name"] for e in events[cal]["events"]), events

    user = await hass.auth.async_create_user("MealPlanner test owner")
    refresh = await hass.auth.async_create_refresh_token(user, client_id="http://localhost/")
    headers = {"Authorization": "Bearer " + hass.auth.async_create_access_token(refresh)}
    restricted = await hass.auth.async_create_user("No entity access", group_ids=[])
    limited = await hass.auth.async_create_refresh_token(restricted, client_id="http://localhost/")
    access = {"Authorization": "Bearer " + hass.auth.async_create_access_token(limited)}
    base = f"http://127.0.0.1:{port}"
    route = f"{base}/api/mealplanner/{week_id}/{meal['id']}/{meal['revision']}"
    async with ClientSession() as session:
        async with session.get(base + "/mealplanner") as response:
            assert response.status == 200 and response.content_type == "text/html"
        async with session.get(base + panel_module["module_url"]) as response:
            bundle = await response.text()
            assert response.status == 200 and "mealplanner-panel" in bundle and "mealplanner-week-card" in bundle
        async with session.get(route + "/recipe") as response:
            assert response.status == 401, response.status
        async with session.get(route + "/recipe", headers=access) as response:
            assert response.status == 403, response.status
        async with session.get(route + "/recipe", headers=headers) as response:
            assert response.status == 200, await response.text()
            details = await response.json()
            assert details["recipe"]["revision"] == meal["revision"] and details["ingredients"] and details["steps"]
        for variant in ("thumbnail", "image"):
            async with session.get(route + "/" + variant, headers=headers) as response:
                assert response.content_type == "image/webp" and (await response.read())[8:12] == b"WEBP"
        for entity in entities:
            if entity.domain == "image" and hass.states.get(entity.entity_id).state != "unavailable":
                async with session.get(f"{base}/api/image_proxy/{entity.entity_id}", headers=headers) as response:
                    assert response.status == 200 and (await response.read())[8:12] == b"WEBP"
        async with session.get(route.replace(meal["id"], str(uuid4())) + "/recipe", headers=headers) as response:
            assert response.status == 404
    assert token not in str(week.attributes)
    options = await hass.config_entries.options.async_init(entry.entry_id)
    await hass.config_entries.options.async_configure(options["flow_id"], {"interval": 5, "week_start": "Sunday"})
    await hass.async_block_till_done()
    assert entry.runtime_data.update_interval == timedelta(minutes=5)
    assert entry.runtime_data.week_start == "Sunday"
    async with fixture(token) as second_api:
        panels = hass.data[frontend.DATA_PANELS]
        original_paths = set(panels)
        panel = panels["mealplanner"]
        second = await flow.async_init("mealplanner", context={"source": "user"})
        second = await flow.async_configure(second["flow_id"], {"url": str(second_api.make_url("/")), "api_token": token})
        await hass.async_block_till_done()
        assert second["result"].state == ConfigEntryState.LOADED
        assert set(panels) == original_paths
        assert await hass.config_entries.async_unload(entry.entry_id)
        assert panels["mealplanner"] is panel
        removed = await hass.config_entries.async_remove(second["result"].entry_id)
        assert not removed["require_restart"]
        assert "mealplanner" not in panels
    assert await hass.config_entries.async_setup(entry.entry_id)
    await hass.async_block_till_done()
    assert entry.state == ConfigEntryState.LOADED
    assert "mealplanner" in hass.data[frontend.DATA_PANELS]
    print(f"Core smoke passed: {len(entities)} entities, {week.state} scheduled meals, recipe revision, full photo, thumbnail, permissions, options and reload.")


async def main():
    token = uuid4().hex
    async with fixture(token) as local:
        url = os.environ.get("MEALPLANNER_TEST_URL", str(local.make_url("/")))
        if os.environ.get("MEALPLANNER_TEST_URL"):
            token = Path(os.environ["MEALPLANNER_TEST_TOKEN_FILE"]).read_text().strip()
        with tempfile.TemporaryDirectory() as tmp:
            shutil.copytree(ROOT / "custom_components", Path(tmp) / "custom_components")
            with socket.socket() as sock:
                sock.bind(("127.0.0.1", 0))
                port = sock.getsockname()[1]
            hass = HomeAssistant(tmp)
            loader.async_setup(hass)
            config = {"homeassistant": {"time_zone": "UTC", "latitude": 0, "longitude": 0,
                                         "elevation": 0, "unit_system": "metric"},
                      "http": {"server_host": "127.0.0.1", "server_port": port}, "frontend": {}}
            try:
                assert await bootstrap.async_from_config_dict(config, hass)
                await hass.async_start()
                await verify(hass, url, token, port)
            finally:
                await hass.async_stop(force=True)


if __name__ == "__main__":
    asyncio.run(main())
