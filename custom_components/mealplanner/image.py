"""Home Assistant image entities for today's and tomorrow's dinner."""

from homeassistant.components.image import ImageEntity
from homeassistant.core import callback
from homeassistant.exceptions import HomeAssistantError
from homeassistant.util import dt as dt_util

from .api import ApiError, Missing
from .entity import MealEntity

PARALLEL_UPDATES = 0


async def async_setup_entry(hass, entry, async_add_entities):
    async_add_entities([DinnerImage(entry.runtime_data, "today", 0), DinnerImage(entry.runtime_data, "tomorrow", 1)])


class DinnerImage(MealEntity, ImageEntity):
    _attr_content_type = "image/webp"

    def __init__(self, coordinator, key, offset):
        MealEntity.__init__(self, coordinator, "image_" + key)
        ImageEntity.__init__(self, coordinator.hass)
        self._offset = offset
        self._photo_key = None
        self._sync_photo()

    def _sync_photo(self):
        meal = self.coordinator.data.dinner(self._offset)
        key = (meal["id"], meal["version"]) if meal and meal["image"] else None
        if key != self._photo_key:
            self._photo_key = key
            self._attr_image_last_updated = dt_util.utcnow() if key else None

    @property
    def available(self):
        return super().available and self._photo_key is not None

    @callback
    def _handle_coordinator_update(self):
        self._sync_photo()
        super()._handle_coordinator_update()

    async def async_image(self):
        if not self.available:
            return None
        try:
            return await self.coordinator.client.image(self._photo_key[0], False)
        except Missing:
            return None
        except ApiError as err:
            raise HomeAssistantError(str(err)) from err
