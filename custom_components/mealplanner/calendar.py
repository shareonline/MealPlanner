"""All-day published meals. HA requests use an exclusive upper time bound."""

from datetime import date, timedelta

from homeassistant.components.calendar import CalendarEntity, CalendarEvent
from homeassistant.exceptions import HomeAssistantError
from homeassistant.util import dt as dt_util

from .api import ApiError
from .entity import MealEntity

PARALLEL_UPDATES = 0


def as_event(meal):
    day = date.fromisoformat(meal["date"])
    return CalendarEvent(start=day, end=day + timedelta(days=1), summary=meal["name"],
                         description=meal["description"], uid=f"{day}-{meal['type']}")


async def async_setup_entry(hass, entry, async_add_entities):
    async_add_entities([MealCalendar(entry.runtime_data, "calendar")])


class MealCalendar(MealEntity, CalendarEntity):
    @property
    def event(self):
        data = self.coordinator.data
        return next((as_event(m) for m in data.meals + data.next_day if m["date"] >= data.today.isoformat()), None)

    async def async_get_events(self, hass, start_date, end_date):
        if end_date <= start_date:
            return []
        # HA displays a date-only calendar event on that date in its local zone.
        start = dt_util.as_local(start_date).date()
        end = dt_util.as_local(end_date - timedelta(microseconds=1)).date()
        events = []
        try:
            while start <= end:
                days = min(366, (end - start).days + 1)
                events.extend(as_event(m) for m in await self.coordinator.client.meals(start, days))
                start += timedelta(days=days)
        except ApiError as err:
            raise HomeAssistantError(str(err)) from err
        return events
