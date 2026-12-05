"""Connect the MealPlanner API and load the bundled dashboard module."""

import json
from pathlib import Path

from homeassistant.components import frontend, panel_custom
from homeassistant.components.http import StaticPathConfig
from homeassistant.const import CONF_API_TOKEN, CONF_URL, Platform
from homeassistant.core import callback
from homeassistant.helpers import config_validation as cv
from homeassistant.helpers.aiohttp_client import async_get_clientsession
from homeassistant.loader import async_get_integration

from .api import PlannerClient
from .const import CARD_URL, DOMAIN
from .coordinator import MealCoordinator
from .views import RecipeView, WeekView

PLATFORMS = [Platform.SENSOR, Platform.CALENDAR, Platform.IMAGE]
CONFIG_SCHEMA = cv.config_entry_only_config_schema(DOMAIN)


class SidebarPanel:
    """Share one sidebar page across the configured MealPlanner servers."""

    def __init__(self, module_url, component_name):
        self.module_url = module_url
        self.component_name = component_name
        self.entries = set()
        self.path = DOMAIN

    async def attach(self, hass, entry):
        if not self.entries:
            self.path = DOMAIN
            suffix = 2
            while self.path in hass.data[frontend.DATA_PANELS]:
                self.path = f"{DOMAIN}-{suffix}"
                suffix += 1
            await panel_custom.async_register_panel(
                hass, frontend_url_path=self.path, webcomponent_name=self.component_name,
                sidebar_title="MealPlanner", sidebar_icon="mdi:silverware-fork-knife",
                module_url=self.module_url,
            )
        self.entries.add(entry.entry_id)

        @callback
        def detach():
            self.entries.remove(entry.entry_id)
            if not self.entries:
                frontend.async_remove_panel(hass, self.path)

        entry.async_on_unload(detach)


async def async_setup(hass, config):
    integration = await async_get_integration(hass, DOMAIN)
    version = str(integration.version)
    module_url = f"/mealplanner-static/{version}/mealplanner-card.js"
    bundle = str(Path(__file__).parent / "www" / "mealplanner-card.js")
    await hass.http.async_register_static_paths([
        StaticPathConfig(CARD_URL, bundle, False),
        StaticPathConfig(module_url, bundle, False),
    ])
    frontend.add_extra_js_url(hass, module_url)
    hass.data[DOMAIN] = SidebarPanel(module_url, f"mealplanner-panel-{version.replace('.', '-')}")
    hass.http.register_view(RecipeView())
    hass.http.register_view(WeekView())
    return True


async def async_setup_entry(hass, entry):
    client = PlannerClient(async_get_clientsession(hass), entry.data[CONF_URL], entry.data[CONF_API_TOKEN])
    coordinator = MealCoordinator(hass, entry, client)
    language = "en" if entry.options.get("language") == "en" else "da"
    translations = Path(__file__).parent / "translations" / f"{language}.json"
    names = json.loads(await hass.async_add_executor_job(translations.read_text, "utf-8"))["entity"]
    coordinator.entity_names = {key: value["name"] for platform in names.values() for key, value in platform.items()}
    await coordinator.async_config_entry_first_refresh()
    entry.runtime_data = coordinator
    await hass.data[DOMAIN].attach(hass, entry)
    await hass.config_entries.async_forward_entry_setups(entry, PLATFORMS)
    return True


async def async_unload_entry(hass, entry):
    return await hass.config_entries.async_unload_platforms(entry, PLATFORMS)
