"""Authenticated, entity-scoped access to scheduled recipe revisions and images."""

from datetime import date, timedelta
from uuid import UUID

from aiohttp import web

from homeassistant.auth.permissions.const import POLICY_READ
from homeassistant.components.http import KEY_HASS, KEY_HASS_USER, HomeAssistantView
from homeassistant.config_entries import ConfigEntryState
from homeassistant.exceptions import HomeAssistantError
from homeassistant.helpers import entity_registry as er

from .api import ApiError, InvalidAuth, Missing, RequestRejected
from .const import DOMAIN


def week_entry(request, entity_id, *, manage=False):
    hass = request.app[KEY_HASS]
    user = request[KEY_HASS_USER]
    if (manage and not user.is_admin) or not user.permissions.check_entity(entity_id, POLICY_READ):
        raise web.HTTPForbidden
    entity = er.async_get(hass).async_get(entity_id)
    if entity is None or entity.platform != DOMAIN or entity.unique_id != f"{entity.config_entry_id}_week":
        raise web.HTTPNotFound
    entry = hass.config_entries.async_get_entry(entity.config_entry_id)
    if entry is None or entry.state != ConfigEntryState.LOADED:
        raise web.HTTPServiceUnavailable
    return entry


def planning_start(value, schedule):
    start = date.fromisoformat(value)
    if start.weekday() != schedule.start.weekday() or start > date.max - timedelta(days=6):
        raise ValueError
    return start


class RecipeView(HomeAssistantView):
    url = "/api/mealplanner/{entity_id}/{recipe_id}/{revision}/{kind}"
    name = "api:mealplanner:recipe"
    requires_auth = True

    async def get(self, request, entity_id, recipe_id, revision, kind):
        entry = week_entry(request, entity_id)
        coordinator = entry.runtime_data
        if not coordinator.last_update_success:
            raise web.HTTPServiceUnavailable
        headers = {"Cache-Control": "private, no-store"}
        try:
            schedule = coordinator.data
            if "start" in request.query:
                start = planning_start(request.query["start"], schedule)
                visible = schedule.meals if start == schedule.start else coordinator.browsed_weeks.get(start)
                if visible is None:
                    visible = await coordinator.client.meals(start, 7)
                    coordinator.remember_week(start, visible)
            else:
                # Older cards request the current and next weeks without a start parameter.
                visible = schedule.meals + coordinator.browsed_weeks.get(schedule.start + timedelta(days=7), [])
            meal = next((m for m in visible if m["id"] == recipe_id and str(m["revision"]) == revision), None)
            if meal is None:
                raise web.HTTPNotFound
            if kind == "recipe":
                data = await coordinator.client.recipe(recipe_id, meal["revision"])
                return web.json_response(data, headers=headers)
            if kind in {"image", "thumbnail"} and meal["image"]:
                data = await coordinator.client.image(recipe_id, kind == "thumbnail")
                return web.Response(body=data, content_type="image/webp", headers=headers)
            raise web.HTTPNotFound
        except ValueError as err:
            raise web.HTTPBadRequest from err
        except Missing as err:
            raise web.HTTPNotFound from err
        except InvalidAuth as err:
            entry.async_start_reauth(request.app[KEY_HASS])
            raise web.HTTPServiceUnavailable from err
        except ApiError as err:
            raise web.HTTPBadGateway from err


class WeekView(HomeAssistantView):
    url = "/api/mealplanner/{entity_id}/week/{action}"
    name = "api:mealplanner:week"
    requires_auth = True

    async def get(self, request, entity_id, action):
        return await self._handle(request, entity_id, action, False)

    async def post(self, request, entity_id, action):
        return await self._handle(request, entity_id, action, True)

    async def _handle(self, request, entity_id, action, write):
        if action not in (("job-start", "diagnostic-week", "generate", "edit", "meal-update", "meal-remove", "weights", "household", "connection", "connection-test", "codex-test", "members", "member-token", "worker", "manage")
                          if write else ("job-status", "diagnostics", "calendar", "ingredients", "weights", "search", "recipe", "permissions", "planning-ai", "household", "connection", "members")):
            raise web.HTTPNotFound
        user = request[KEY_HASS_USER]
        admin_action = action in ("diagnostics", "diagnostic-week", "connection", "connection-test", "codex-test", "members", "member-token", "worker")
        entry = week_entry(request, entity_id, manage=admin_action)
        coordinator = entry.runtime_data
        client = coordinator.client
        schedule = coordinator.data
        try:
            if not user.is_admin:
                client = client.for_user(user.id)
                if write or action in ("job-status", "search", "recipe", "household"):
                    permissions = await client.request("GET", "kitchen/permissions")
                    right = "edit" if action in ("weights", "household", "meal-update") else "plan"
                    if permissions.get(right) is not True:
                        raise web.HTTPForbidden
            start = planning_start(request.query.get("start", ""), schedule)
            body = await request.json() if write else {}
            if not isinstance(body, dict):
                raise ValueError
            if action == "permissions":
                result = await client.request("GET", "kitchen/permissions")
                result["admin"] = user.is_admin and result.get("admin") is True
            elif action == "planning-ai":
                result = await client.request("GET", "kitchen/planning-ai")
            elif action in ("job-start", "job-status"):
                job_id = UUID(request.query["id"])
                result = await client.request("POST" if write else "GET", f"weeks/{start}/jobs/{job_id}",
                                              body=body if write else None)
                if result.get("status") == "ok":
                    request.app[KEY_HASS].async_create_task(coordinator.async_request_refresh())
            elif action == "diagnostics":
                result = await client.request("GET", "kitchen/diagnostics")
            elif action == "diagnostic-week":
                result = await client.request("POST", "kitchen/diagnostics/week", params={
                    "start": start.isoformat(), "withPhotos": "false" if body.get("withPhotos") is False else "true",
                    "language": "en" if body.get("language") == "en" else "da"})
            elif action == "connection":
                result = await client.request("PUT" if write else "GET", "kitchen/connection", body=body if write else None)
            elif action == "worker":
                result = await client.request("POST", "kitchen/workers", body={"name": body["name"]})
                result["url"] = client.base
            elif action == "connection-test":
                result = await client.request("POST", "kitchen/connection/test",
                                              params={"language": "en" if body.get("language") == "en" else "da"}, timeout=210)
            elif action == "codex-test":
                language = "en" if body.get("language") == "en" else "da"
                result = await client.request("POST", "kitchen/connection/test-codex",
                                              params={"language": language}, timeout=210)
            elif action == "members" and not write:
                users = await request.app[KEY_HASS].auth.async_get_users()
                grants = await client.request("GET", "kitchen/members")
                result = {"users": [{"id": str(UUID(u.id)), "name": u.name or u.id} for u in users
                                    if u.is_active and not u.system_generated and not u.is_admin], "grants": grants}
            elif action in ("members", "member-token"):
                member_path = "kitchen/members/" + str(UUID(body["id"]))
                if action == "member-token":
                    result = await client.request("POST", member_path + "/token")
                elif body.get("revoke") is True:
                    result = await client.request("DELETE", member_path)
                else:
                    result = await client.request("PUT", member_path, body={"name": body["name"], "role": body["role"]})
            elif action == "household":
                result = await client.request("PUT", "settings", params={"version": str(UUID(body["version"]))}, body=body) if write else await client.settings()
                if write:
                    await coordinator.async_refresh()
            elif action == "edit":
                result = await client.request("POST", f"weeks/{start}/edit", body=body, timeout=840)
                await coordinator.async_refresh()
            elif action in ("meal-update", "meal-remove"):
                result = await client.request("POST", f"weeks/{start}/meal/{action[5:]}", body=body)
                await coordinator.async_refresh()
            elif action == "manage":
                from .management import manage
                result = await manage(client, body)
                if body.get("method") != "GET" and body.get("resource") not in (
                    "recipes/{id}/reference", "recipes/{id}/suggest-update", "recipes/{id}/image/suggest",
                    "recipes/{id}/image/preview-upload", "recipes/{id}/image/preview-link",
                ):
                    await coordinator.async_refresh()
            elif action == "calendar":
                meals = await client.meals(start, 7)
                if start != schedule.start:
                    coordinator.remember_week(start, meals)
                result = {"mealplanner_week": True, "start_date": start.isoformat(),
                          "end_date": (start + timedelta(days=6)).isoformat(), "today": schedule.today.isoformat(), "meals": meals}
            elif action == "ingredients":
                result = await client.request("GET", f"weeks/{start}/ingredients")
            elif action == "search":
                term = request.query.get("q", "").strip()
                if not 1 <= len(term) <= 200:
                    raise ValueError
                page = await client.request("GET", "recipes", params={"search": term, "pageSize": 25})
                result = [{"id": item["id"], "name": item["name"], "revision": item["revision"]} for item in page["items"]]
            elif action == "recipe":
                recipe = await client.recipe(str(UUID(request.query["id"])), int(request.query["revision"]))
                result = {"name": recipe["recipe"]["name"], "servings": recipe["recipe"]["baseServings"],
                          **{k: recipe["recipe"][k] for k in ("sourceSlug", "sourceCredit", "imageCredit", "adaptationNotes") if k in recipe["recipe"]},
                          "ingredients": recipe["ingredients"], "steps": recipe["steps"]}
            elif action == "weights":
                if write:
                    weights = body.get("weights")
                    if not isinstance(weights, list) or len(weights) != 5 or any(type(w) is not int or not 0 <= w <= 100 for w in weights) or sum(weights) != 100:
                        raise ValueError
                    settings = await client.request("PUT", "settings/protein-weights",
                                                    params={"version": str(UUID(str(body["version"])))}, body=weights)
                else:
                    settings = await client.settings()
                if "proteinWeights" not in settings:
                    raise Missing()
                result = {"weights": settings["proteinWeights"], "version": settings["version"]}
            else:
                source = body.get("source")
                language = "en" if str(body.get("language", "")).startswith("en") else "da"
                photo_option = {"withPhotos": "false"} if body.get("withPhotos") is False else {}
                request_options = {"instructions": body["instructions"]} if source != "library" and body.get("instructions") else {}
                if source in ("library", "provider", "local", "auto"):
                    try:
                        await client.request("POST", f"weeks/{start}/generate",
                                             params={"source": source, "language": language, **photo_option}, body=request_options or None, timeout=840)
                    except RequestRejected as err:
                        if err.status != 409 or body.get("expected") != [] or "overlap" not in str(err).lower():
                            raise
                        # The visible week can be empty within a longer published plan.
                        await client.request("POST", f"weeks/{start}/edit",
                                             body={"action":"week", "expected":[], "source":source, "language":language,
                                                   "withPhotos":body.get("withPhotos") is not False, **request_options}, timeout=840)
                else:
                    raise ValueError
                await coordinator.async_refresh()
                result = {"start": start.isoformat()}
        except (ValueError, KeyError, TypeError):
            raise web.HTTPBadRequest from None
        except InvalidAuth:
            return web.json_response({"code": "manage_key" if user.is_admin and (write or admin_action) else "auth"}, status=403)
        except Missing:
            return web.json_response({"code": "missing_recipe" if action == "recipe" else "update_api"}, status=404)
        except RequestRejected as err:
            if action in ("connection-test", "codex-test") and err.target in (
                    "worker_update", "cli_model", "cli_network", "cli_login", "cli_quota", "cli_rate_limit", "cli_io", "cli_exit"):
                return web.json_response({"code": err.target}, status=err.status)
            if action in ("job-start", "job-status") and err.target in ("active_job", "job_gone"):
                return web.json_response({"code": err.target}, status=err.status)
            if err.target == "photo_source" and action in ("edit", "generate"):
                return web.json_response({"code":"photo_source"}, status=err.status)
            if err.target == "local_agent" and action in ("edit", "generate"):
                code = {409: "agent_busy", 502: "agent_failed", 503: "agent_no_pickup", 504: "agent_timeout"}.get(err.status)
                if code:
                    return web.json_response({"code": code}, status=err.status)
            if action == "codex-test" or (action == "connection-test" and err.target == "codex"):
                code = {409: "codex_busy", 502: "codex_failed", 503: "codex_offline", 504: "codex_timeout"}.get(err.status)
                if code:
                    return web.json_response({"code": code}, status=err.status)
            if action in ("edit", "meal-update", "meal-remove") and err.status == 409:
                await coordinator.async_request_refresh()
            return web.json_response({"message": str(err)}, status=err.status)
        except (ApiError, HomeAssistantError, TimeoutError):
            return web.json_response({"code": "unreachable"}, status=502)
        return web.json_response(result, headers={"Cache-Control": "private, no-store"})
