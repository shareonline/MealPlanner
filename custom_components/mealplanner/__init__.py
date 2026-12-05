"""Connect the MealPlanner API and load the bundled dashboard module."""

from pathlib import Path

from homeassistant.components.frontend import add_extra_js_url
from homeassistant.components.http import StaticPathConfig
from homeassistant.const import CONF_API_TOKEN, CONF_URL, Platform
from homeassistant.helpers import config_validation as cv
from homeassistant.helpers.aiohttp_client import async_get_clientsession
from homeassistant.loader import async_get_integration

from .api import PlannerClient
from .const import CARD_URL, DOMAIN
from .coordinator import MealCoordinator
from .views import RecipeView

PLATFORMS = [Platform.SENSOR, Platform.CALENDAR, Platform.IMAGE]
CONFIG_SCHEMA = cv.config_entry_only_config_schema(DOMAIN)


async def async_setup(hass, config):
    integration = await async_get_integration(hass, DOMAIN)
    await hass.http.async_register_static_paths([
        StaticPathConfig(CARD_URL, str(Path(__file__).parent / "www" / "mealplanner-card.js"), False)
    ])
    add_extra_js_url(hass, f"{CARD_URL}?v={integration.version}")
    hass.http.register_view(RecipeView())
    return True


async def async_setup_entry(hass, entry):
    client = PlannerClient(async_get_clientsession(hass), entry.data[CONF_URL], entry.data[CONF_API_TOKEN])
    coordinator = MealCoordinator(hass, entry, client)
    await coordinator.async_config_entry_first_refresh()
    entry.runtime_data = coordinator
    await hass.config_entries.async_forward_entry_setups(entry, PLATFORMS)
    return True


async def async_unload_entry(hass, entry):
    return await hass.config_entries.async_unload_platforms(entry, PLATFORMS)
