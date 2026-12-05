"""UI setup, reauthentication, and polling preferences."""

try:
    import probatio as vol
except ImportError:  # Older supported Core releases use voluptuous.
    import voluptuous as vol

from homeassistant import config_entries
from homeassistant.const import CONF_API_TOKEN, CONF_URL
from homeassistant.core import callback
from homeassistant.helpers.aiohttp_client import async_get_clientsession
from homeassistant.helpers.selector import SelectSelector, SelectSelectorConfig, TextSelector, TextSelectorConfig, TextSelectorType

from .api import ApiError, InvalidAuth, PlannerClient, normalize_url
from .const import DEFAULT_INTERVAL, DOMAIN, WEEKDAYS

TOKEN_FIELD = vol.Secret(CONF_API_TOKEN) if hasattr(vol, "Secret") else CONF_API_TOKEN
TOKEN = TextSelector(TextSelectorConfig(type=TextSelectorType.PASSWORD))


class MealPlannerFlow(config_entries.ConfigFlow, domain=DOMAIN):
    VERSION = 1

    async def _check(self, url, token):
        try:
            client = PlannerClient(async_get_clientsession(self.hass), url, token)
            await client.settings()
        except ValueError:
            return {CONF_URL: "invalid_url"}
        except InvalidAuth:
            return {"base": "invalid_auth"}
        except ApiError:
            return {"base": "cannot_connect"}
        return {}

    async def async_step_user(self, user_input=None):
        errors = {}
        if user_input is not None:
            errors = await self._check(user_input[CONF_URL], user_input[CONF_API_TOKEN])
            if not errors:
                url = normalize_url(user_input[CONF_URL])
                await self.async_set_unique_id(url)
                self._abort_if_unique_id_configured()
                return self.async_create_entry(title="MealPlanner", data={**user_input, CONF_URL: url})
        return self.async_show_form(step_id="user", data_schema=vol.Schema({
            vol.Required(CONF_URL): str, vol.Required(TOKEN_FIELD): TOKEN,
        }), errors=errors)

    async def async_step_reconfigure(self, user_input=None):
        entry = self._get_reconfigure_entry()
        errors = {}
        if user_input is not None:
            errors = await self._check(user_input[CONF_URL], user_input[CONF_API_TOKEN])
            if not errors:
                url = normalize_url(user_input[CONF_URL])
                if url != entry.unique_id:
                    await self.async_set_unique_id(url)
                    self._abort_if_unique_id_configured()
                return self.async_update_reload_and_abort(entry, unique_id=url, data={**user_input, CONF_URL: url})
        return self.async_show_form(step_id="reconfigure", data_schema=vol.Schema({
            vol.Required(CONF_URL, default=entry.data[CONF_URL]): str, vol.Required(TOKEN_FIELD): TOKEN,
        }), errors=errors)

    async def async_step_reauth(self, entry_data):
        return await self.async_step_reauth_confirm()

    async def async_step_reauth_confirm(self, user_input=None):
        entry = self._get_reauth_entry()
        errors = {}
        if user_input is not None:
            errors = await self._check(entry.data[CONF_URL], user_input[CONF_API_TOKEN])
            if not errors:
                return self.async_update_reload_and_abort(entry, data_updates=user_input)
        return self.async_show_form(step_id="reauth_confirm", data_schema=vol.Schema({
            vol.Required(TOKEN_FIELD): TOKEN,
        }), errors=errors)

    @staticmethod
    @callback
    def async_get_options_flow(config_entry):
        return MealPlannerOptions()


class MealPlannerOptions(config_entries.OptionsFlowWithReload):
    async def async_step_init(self, user_input=None):
        if user_input is not None:
            if user_input.get("week_start") in {day.lower() for day in WEEKDAYS}:
                user_input = {**user_input, "week_start": user_input["week_start"].capitalize()}
            return self.async_create_entry(data=user_input)
        options = self.config_entry.options
        return self.async_show_form(step_id="init", data_schema=vol.Schema({
            vol.Required("language", default=options.get("language", "da")):
                SelectSelector(SelectSelectorConfig(options=["da", "en"], translation_key="language")),
            vol.Required("interval", default=options.get("interval", DEFAULT_INTERVAL)):
                vol.All(vol.Coerce(int), vol.Range(min=1, max=120)),
            vol.Required("week_start", default=options.get("week_start", "household").lower()):
                SelectSelector(SelectSelectorConfig(options=["household", *(d.lower() for d in WEEKDAYS)], translation_key="week_start")),
        }))
