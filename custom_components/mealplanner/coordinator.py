"""Shared published schedule for a configured household."""

from collections import OrderedDict
from datetime import timedelta
import logging

from homeassistant.exceptions import ConfigEntryAuthFailed
from homeassistant.helpers.update_coordinator import DataUpdateCoordinator, UpdateFailed
from homeassistant.util import dt as dt_util

from .api import ApiError, InvalidAuth
from .const import DEFAULT_INTERVAL, DOMAIN
from .schedule import Schedule, load_week


class MealCoordinator(DataUpdateCoordinator[Schedule]):
    def __init__(self, hass, entry, client):
        super().__init__(hass, logging.getLogger(__name__), name=DOMAIN, config_entry=entry,
                         update_interval=timedelta(minutes=entry.options.get("interval", DEFAULT_INTERVAL)),
                         always_update=False)
        self.client = client
        self.browsed_weeks = OrderedDict()
        start = entry.options.get("week_start", "household")
        self.week_start = None if start == "household" else start

    async def _async_update_data(self):
        try:
            data = await load_week(self.client, dt_util.utcnow(), self.week_start, dt_util.async_get_time_zone)
            self.browsed_weeks.clear()
            return data
        except InvalidAuth as err:
            raise ConfigEntryAuthFailed("MealPlanner rejected its API token") from err
        except ApiError as err:
            raise UpdateFailed(str(err)) from err

    def remember_week(self, start, meals):
        self.browsed_weeks[start] = meals
        self.browsed_weeks.move_to_end(start)
        if len(self.browsed_weeks) > 8:
            self.browsed_weeks.popitem(last=False)
