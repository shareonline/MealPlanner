"""Boot real Home Assistant in a temporary config and exercise the installed integration.

Pass MEALPLANNER_TEST_URL and MEALPLANNER_TEST_TOKEN_FILE for a real API with a
published meal this week and an uploaded image. Otherwise use the local API fixture.
Run from the MealPlanner repository root on Linux with Home Assistant installed.
"""

import asyncio
import base64
import json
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
from homeassistant.auth.const import GROUP_ID_ADMIN, GROUP_ID_USER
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
            return web.json_response({"timeZoneId": "UTC", "weekStartsOn": "Saturday", "version": str(uuid4()),
                                      "proteinWeights": [30, 20, 20, 15, 15]})
        if path.startswith("weeks/") and path.endswith("/ingredients"):
            return web.json_response([{"name": "Beans", "unit": "Gram", "quantity": 200}])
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
    integration = await loader.async_get_integration(hass, "mealplanner")
    version = str(integration.version)
    assert panel_module["name"] == f"mealplanner-panel-{version.replace('.', '-')}"
    assert panel_module["module_url"] == f"/mealplanner-static/{version}/mealplanner-card.js"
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
        week_route = f"{base}/api/mealplanner/{week_id}/week"
        query = {"start": week.attributes["start_date"]}
        async with session.get(week_route + "/calendar", headers=headers, params=query) as response:
            assert response.status == 200 and (await response.json())["meals"]
        async with session.post(week_route + "/generate", headers=access, params=query, json={"source": "library"}) as response:
            assert response.status == 403
        async with session.get(week_route + "/weights", headers=headers, params=query) as response:
            assert response.status == 200 and sum((await response.json())["weights"]) == 100
        async with session.get(week_route + "/ingredients", headers=headers, params=query) as response:
            assert response.status == 200 and isinstance(await response.json(), list)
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
    await hass.config_entries.options.async_configure(options["flow_id"], {"interval": 5, "week_start": "sunday"})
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


async def verify_empty_installation(hass, url, token, port):
    # This mode runs only with a disposable CI database.
    flow = hass.config_entries.flow
    result = await flow.async_init("mealplanner", context={"source": "user"})
    result = await flow.async_configure(result["flow_id"], {"url": url, "api_token": token})
    await hass.async_block_till_done()
    entry = result["result"]
    assert entry.state == ConfigEntryState.LOADED
    week_id = er.async_get(hass).async_get_entity_id("sensor", "mealplanner", entry.entry_id + "_week")
    week = hass.states.get(week_id)
    assert week.state == "0", "This test needs a fresh database"
    user = await hass.auth.async_create_user("Kitchen administrator", group_ids=[GROUP_ID_ADMIN])
    refresh = await hass.auth.async_create_refresh_token(user, client_id="http://localhost/")
    headers = {"Authorization": "Bearer " + hass.auth.async_create_access_token(refresh)}
    root = f"http://127.0.0.1:{port}/api/mealplanner/{week_id}"
    query = {"start": week.attributes["start_date"]}
    async with ClientSession(headers=headers) as session:
        async def call(method, action, *, body=None, **extra):
            async with session.request(method, root + "/week/" + action, params=query | extra, json=body) as response:
                assert response.status == 200, (action, response.status, await response.text())
                return await response.json()

        weights = await call("GET", "weights")
        weights["weights"] = [100, 0, 0, 0, 0]
        saved = await call("POST", "weights", body=weights)
        assert saved["weights"] == weights["weights"]
        for offset in (-14, 0, 7):
            query["start"] = (date.fromisoformat(week.attributes["start_date"]) + timedelta(days=offset)).isoformat()
            assert not (await call("GET", "calendar"))["meals"]
            await call("POST", "generate", body={"source": "library", "language": "da"})
            calendar = await call("GET", "calendar")
            assert len({meal["date"] for meal in calendar["meals"]}) == 7
            # A 100% preference still allows variety when the library has only three chicken dishes.
            assert len({meal["id"] for meal in calendar["meals"]}) == 7
            chicken = sum("kylling" in meal["name"].lower() for meal in calendar["meals"])
            assert 0 < chicken < 7
            assert any(line["quantity"] > 0 for line in await call("GET", "ingredients") if line["quantity"] is not None)
            meal = calendar["meals"][0]
            async with session.get(f"{root}/{meal['id']}/{meal['revision']}/recipe", params=query if offset < 0 else None) as response:
                assert response.status == 200 and (await response.json())["steps"]
            async with session.post(root + "/week/generate", params=query, json={"source": "library"}) as response:
                assert response.status == 409
        history = (date.fromisoformat(week.attributes["start_date"]) - timedelta(days=14)).isoformat()
        historical_meal = (await call("GET", "calendar", start=history))["meals"][0]
        original_week = (await call("GET", "calendar", start=history))["meals"]
        for start in (week.attributes["start_date"], query["start"]):
            before = (await call("GET", "calendar", start=start))["meals"]
            target = next((m for m in before if m["id"] != historical_meal["id"]), before[0])
            await call("POST", "edit", start=start, body={"action":"copy", "date":target["date"],
                       "fromMeal":week_slots([historical_meal])[0], "expected":week_slots(before)})
            after = (await call("GET", "calendar", start=start))["meals"]
            copied = next(m for m in after if m["date"] == target["date"])
            assert (copied["id"], copied["revision"]) == (historical_meal["id"], historical_meal["revision"])
            assert [m for m in before if m["date"] != target["date"]] == [m for m in after if m["date"] != target["date"]]
        assert original_week == (await call("GET", "calendar", start=history))["meals"]
        calendar = await call("GET", "calendar")
        historical_path = f"{root}/{historical_meal['id']}/{historical_meal['revision']}/recipe"
        async with session.get(historical_path, params={"start": history}) as response:
            assert response.status == 200 and (await response.json())["steps"]
        async with session.get(historical_path, params={"start":"2000-01-01"}) as response:
            assert response.status in (400, 404)
        assert hass.states.get(week_id).state == "7"
        results = await call("GET", "search", q="kylling")
        detail = await call("GET", "recipe", id=results[0]["id"], revision=str(results[0]["revision"]))
        assert detail["ingredients"] and detail["steps"]
        connection = await call("GET", "connection")
        assert connection["provider"] == "environment" and "apiKey" not in connection
        dinner_prompts = []
        async def answer(request):
            assert request.headers.get("Authorization") == "Bearer fixture-key"
            payload = await request.json()
            assert payload["model"] == "test-model"
            prompt = payload["messages"][0]["content"]
            answer = {"ok": True}
            if "Create one dinner" in prompt:
                dinner_prompts.append(prompt)
                assert "Danish" in prompt
                answer = {"recipes":[{"name":"Kartoffelfad fra testmodellen", "baseServings":2, "cookingMinutes":20,
                          "nutritionPerServing":{"calories":500,"proteinGrams":40},
                          "ingredients":[{"name":"Kartofler","quantity":400,"unit":"Gram"}],"steps":["Bag kartoflerne."]}]}
            return web.json_response({"choices": [{"message": {"content": json.dumps(answer)}}]})
        model = web.Application()
        model.router.add_post("/v1/chat/completions", answer)
        async with TestServer(model) as provider:
            saved = await call("POST", "connection", body={"provider":"local", "endpoint":str(provider.make_url("/v1")),
                               "model":"test-model", "apiKey":"fixture-key", "version":connection["version"]})
            assert saved["hasKey"] and "fixture-key" not in str(saved)
            assert (await call("POST", "connection-test", body={}))["ok"]
            async with session.post(root + "/week/codex-test", params=query, json={}) as response:
                assert response.status == 503 and (await response.json())["code"] == "codex_offline"
            paired = await call("POST", "worker", body={"name": "Testcontainer"})
            async with ClientSession(headers={"Authorization": "Bearer " + paired["token"]}) as worker:
                agent_url = url.rstrip("/") + "/api/local-agent"
                async with worker.post(agent_url + "/claim?containerCodex=true") as response:
                    assert response.status == 204
                assert (await call("POST", "connection-test", body={}))["target"] == "local"
                server = await call("POST", "connection", body={"provider":"environment", "model":"", "endpoint":"", "version":saved["version"]})
                assert server["serverTarget"] == "codex" and server["containerOnline"]
                preview = asyncio.create_task(call("POST", "connection-test", body={"language": "da"}))
                try:
                    async with asyncio.timeout(15):
                        while True:
                            async with worker.post(agent_url + "/claim?containerCodex=true") as response:
                                if response.status == 200:
                                    job = await response.json()
                                    break
                                assert response.status == 204
                            await asyncio.sleep(.1)
                    assert job["days"] == 1 and "Danish" in job["prompt"]
                    sample = {"name":"Codex-testgryde", "baseServings":2, "nutritionPerServing":{"calories":500},
                              "ingredients":[{"name":"Bønner","quantity":300,"unit":"Gram"}], "steps":["Kog bønnerne."]}
                    async with worker.post(agent_url + "/" + job["id"] + "/complete", json={"recipes":[sample]}) as response:
                        assert response.status == 204
                    verified = await preview
                    assert verified["target"] == "codex" and verified["recipe"]["name"] == sample["name"]
                finally:
                    if not preview.done():
                        preview.cancel()
                    await asyncio.gather(preview, return_exceptions=True)
                await call("POST", "connection", body={"provider":"local", "endpoint":str(provider.make_url("/v1")),
                           "model":"test-model", "apiKey":"fixture-key", "version":server["version"]})
            assert (await call("GET", "calendar"))["meals"] == calendar["meals"]
            assert not await call("GET", "search", q="Codex-testgryde")
            rows = (await call("GET", "calendar"))["meals"]
            job_id = str(uuid4())
            accepted = await call("POST", "job-start", id=job_id, body={"action":"day", "date":rows[0]["date"],
                                  "source":"provider", "instructions":"Behold retten og brug kalkun", "withPhotos":False, "expected":week_slots(rows)})
            assert accepted["id"] == job_id
            async with asyncio.timeout(30):
                while (job := await call("GET", "job-status", id=job_id))["status"] == "running":
                    await asyncio.sleep(.2)
            assert job["status"] == "ok", job
            assert "Behold retten og brug kalkun" in dinner_prompts[-1]
            context = dinner_prompts[-1].split("Currently scheduled dinners referenced by the one-time request: ")[1]
            dinners, _ = json.JSONDecoder().raw_decode(context)
            assert len(dinners) == 1 and dinners[0]["Name"] == rows[0]["name"] and dinners[0]["ingredients"]
            after_ai = (await call("GET", "calendar"))["meals"]
            assert after_ai[0]["name"] == "Kartoffelfad fra testmodellen" and rows[1:] == after_ai[1:]
        diagnostics = await call("GET", "diagnostics")
        assert diagnostics["apiVersion"] and "containerOnline" in diagnostics["agent"]
        ordinary = await hass.auth.async_create_user("Madplanlægger", group_ids=[GROUP_ID_USER])
        token = await hass.auth.async_create_refresh_token(ordinary, client_id="http://localhost/")
        ordinary_headers = {"Authorization": "Bearer " + hass.auth.async_create_access_token(token)}
        members = await call("GET", "members")
        assert any(u["id"].replace("-", "") == ordinary.id for u in members["users"])
        await call("POST", "members", body={"id":ordinary.id,"name":ordinary.name,"role":"Planner"})
        async with session.get(root+"/week/permissions", params=query, headers=ordinary_headers) as response:
            assert await response.json() == {"plan": True, "edit": False, "admin": False}
        async with session.get(root+"/week/connection", params=query, headers=ordinary_headers) as response:
            assert response.status == 403
        async with session.post(root+"/week/codex-test", params=query, headers=ordinary_headers, json={}) as response:
            assert response.status == 403
        for method, action in (("GET", "diagnostics"), ("POST", "diagnostic-week")):
            async with session.request(method, root+"/week/"+action, params=query, headers=ordinary_headers) as response:
                assert response.status == 403
        before = (await call("GET", "calendar"))["meals"]
        change = {"action":"day", "date":before[0]["date"], "expected":week_slots(before)}
        async with session.post(root+"/week/edit", params=query, headers=ordinary_headers, json=change) as response:
            assert response.status == 200, await response.text()
        after = (await call("GET", "calendar"))["meals"]
        assert before[0]["id"] != after[0]["id"] and before[1:] == after[1:]
        await call("POST", "members", body={"id":ordinary.id,"revoke":True})
        async with session.post(root+"/week/edit", params=query, headers=ordinary_headers, json=change) as response:
            assert response.status == 403
    print("Real API and Home Assistant passed: empty installation, preferences, both weeks, recipes, ingredients and duplicate protection.")


def week_slots(rows):
    return [{"id":m["id"], "date":m["date"], "type":m["type"], "revision":m["revision"],
             "servings":m["servings"], "leftoverFrom":m["leftover_from"]} for m in rows]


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
                if os.environ.get("MEALPLANNER_TEST_EMPTY_INSTALL") == "1":
                    assert os.environ.get("MEALPLANNER_TEST_URL")
                    await verify_empty_installation(hass, url, token, port)
                else:
                    await verify(hass, url, token, port)
            finally:
                await hass.async_stop(force=True)


if __name__ == "__main__":
    asyncio.run(main())
