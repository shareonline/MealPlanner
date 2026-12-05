"""Household-local dates and bounded weekly dashboard data."""

from dataclasses import dataclass
from datetime import date, datetime, timedelta
from zoneinfo import ZoneInfo, ZoneInfoNotFoundError

from .api import ApiError
from .const import WEEKDAYS

MEAL_ORDER = ("Breakfast", "Lunch", "Dinner", "Snack")


def household_zone(name):
    try:
        return ZoneInfo(name)
    except (ZoneInfoNotFoundError, ValueError) as err:
        raise ApiError(f"Unknown household time zone: {name}") from err


@dataclass
class Schedule:
    today: date
    start: date
    zone: ZoneInfo
    meals: list[dict]
    next_day: list[dict]

    @property
    def end(self):
        return self.start + timedelta(days=6)

    def dinner(self, offset=0):
        day = (self.today + timedelta(days=offset)).isoformat()
        return next((m for m in self.meals + self.next_day if m["date"] == day and m["type"] == "Dinner"), None)

    def average(self, nutrient):
        values = [m["nutrition"][nutrient] for m in self.meals]
        return round(sum(values) / len(values), 1) if values else None


async def load_week(client, now: datetime, week_start: str | None = None, get_zone=None):
    settings = await client.settings()
    zone = await get_zone(settings["timeZoneId"]) if get_zone else household_zone(settings["timeZoneId"])
    if zone is None:
        raise ApiError("Unknown household time zone")
    today = now.astimezone(zone).date()
    first = week_start or settings["weekStartsOn"]
    if first not in WEEKDAYS:
        raise ApiError("Unknown planning week start")
    start = today - timedelta(days=(today.weekday() - WEEKDAYS.index(first)) % 7)
    boundary = start + timedelta(days=7)
    days = 8 if today + timedelta(days=1) == boundary else 7
    rows = await client.meals(start, days)
    rows.sort(key=lambda m: (m["date"], MEAL_ORDER.index(m["type"]) if m["type"] in MEAL_ORDER else 99))
    return Schedule(today, start, zone, [m for m in rows if m["date"] < boundary.isoformat()],
                    [m for m in rows if m["date"] == boundary.isoformat()])
