"""Authenticated, entity-scoped access to scheduled recipe revisions and images."""

from aiohttp import web

from homeassistant.auth.permissions.const import POLICY_READ
from homeassistant.components.http import KEY_HASS, KEY_HASS_USER, HomeAssistantView
from homeassistant.config_entries import ConfigEntryState
from homeassistant.helpers import entity_registry as er

from .api import ApiError, InvalidAuth, Missing
from .const import DOMAIN


class RecipeView(HomeAssistantView):
    url = "/api/mealplanner/{entity_id}/{recipe_id}/{revision}/{kind}"
    name = "api:mealplanner:recipe"
    requires_auth = True

    async def get(self, request, entity_id, recipe_id, revision, kind):
        hass = request.app[KEY_HASS]
        if not request[KEY_HASS_USER].permissions.check_entity(entity_id, POLICY_READ):
            raise web.HTTPForbidden
        entity = er.async_get(hass).async_get(entity_id)
        if entity is None or entity.platform != DOMAIN or entity.unique_id != f"{entity.config_entry_id}_week":
            raise web.HTTPNotFound
        entry = hass.config_entries.async_get_entry(entity.config_entry_id)
        if entry is None or entry.state != ConfigEntryState.LOADED:
            raise web.HTTPServiceUnavailable
        coordinator = entry.runtime_data
        if not coordinator.last_update_success:
            raise web.HTTPServiceUnavailable
        meal = next((m for m in coordinator.data.meals
                     if m["id"] == recipe_id and str(m["revision"]) == revision), None)
        if meal is None:
            raise web.HTTPNotFound
        headers = {"Cache-Control": "private, no-store"}
        try:
            if kind == "recipe":
                data = await coordinator.client.recipe(recipe_id, meal["revision"])
                return web.json_response(data, headers=headers)
            if kind in {"image", "thumbnail"} and meal["image"]:
                data = await coordinator.client.image(recipe_id, kind == "thumbnail")
                return web.Response(body=data, content_type="image/webp", headers=headers)
            raise web.HTTPNotFound
        except Missing as err:
            raise web.HTTPNotFound from err
        except InvalidAuth as err:
            entry.async_start_reauth(hass)
            raise web.HTTPServiceUnavailable from err
        except ApiError as err:
            raise web.HTTPBadGateway from err
