"""Week, dinner and nutrition sensors derived from the same API snapshot."""

from homeassistant.components.sensor import SensorEntity

from .entity import MealEntity

PARALLEL_UPDATES = 0


def dinner_value(schedule, field, offset=0):
    meal = schedule.dinner(offset)
    if meal is None:
        return None
    if field in ("calories", "proteinGrams"):
        return meal["nutrition"][field]
    return meal[field]


SENSORS = {
    "today": (lambda s: dinner_value(s, "name"), None),
    "tomorrow": (lambda s: dinner_value(s, "name", 1), None),
    "today_calories": (lambda s: dinner_value(s, "calories"), "kcal"),
    "today_protein": (lambda s: dinner_value(s, "proteinGrams"), "g"),
    "today_cooking_time": (lambda s: dinner_value(s, "minutes"), "min"),
    "average_calories": (lambda s: s.average("calories"), "kcal"),
    "average_protein": (lambda s: s.average("proteinGrams"), "g"),
}


async def async_setup_entry(hass, entry, async_add_entities):
    async_add_entities([WeekSensor(entry.runtime_data, "week"),
                        *(MealSensor(entry.runtime_data, key) for key in SENSORS)])


class MealSensor(MealEntity, SensorEntity):
    def __init__(self, coordinator, key):
        super().__init__(coordinator, key)
        self._value, self._attr_native_unit_of_measurement = SENSORS[key]

    @property
    def native_value(self):
        return self._value(self.coordinator.data)


class WeekSensor(MealEntity, SensorEntity):
    _unrecorded_attributes = frozenset({"meals"})

    @property
    def native_value(self):
        return len(self.coordinator.data.meals)

    @property
    def extra_state_attributes(self):
        data = self.coordinator.data
        return {"mealplanner_week": True, "mealplanner_language": self.coordinator.config_entry.options.get("language", "da"), "today": data.today.isoformat(),
                "start_date": data.start.isoformat(), "end_date": data.end.isoformat(), "meals": data.meals}
