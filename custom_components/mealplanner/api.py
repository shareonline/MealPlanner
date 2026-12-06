"""Async client for the published MealPlanner controller contract."""

from datetime import date
from urllib.parse import urlsplit
from uuid import UUID

from aiohttp import ClientError, ClientSession, ClientTimeout
from yarl import URL


class ApiError(Exception):
    """The API was unreachable or its response could not be used."""


class RequestRejected(ApiError):
    def __init__(self, status, message, target=None):
        super().__init__(message)
        self.status = status
        self.target = target


class InvalidAuth(ApiError):
    """Credentials were rejected."""


class Missing(ApiError):
    """The requested resource no longer exists."""


def normalize_url(value: str) -> str:
    """Accept an origin and optional deployment prefix, never embedded credentials."""
    raw = value.strip()
    parts = urlsplit(raw)
    url = URL(raw)
    if (url.scheme not in {"http", "https"} or not url.host or parts.username is not None
            or parts.query or parts.fragment or "\\" in raw):
        raise ValueError("Invalid API base URL")
    return str(url).rstrip("/")


class PlannerClient:
    def __init__(self, session: ClientSession, url: str, token: str, user_id=None):
        self.session = session
        self.base = normalize_url(url)
        self._token = token
        self._user_id = user_id

    def for_user(self, user_id):
        return PlannerClient(self.session, self.base, self._token, str(UUID(user_id)))

    async def _get(self, path, *, params=None, image=False):
        return await self.request("GET", path, params=params, image=image)

    async def request(self, method, path, *, params=None, image=False, body=None, form=None, timeout=15):
        try:
            async with self.session.request(method,
                f"{self.base}/api/{path}", params=params,
                headers={"Authorization": f"Bearer {self._token}", **(
                    {"X-MealPlanner-User": self._user_id} if self._user_id else {})},
                json=body, data=form, timeout=ClientTimeout(total=timeout), allow_redirects=False,
            ) as response:
                if response.status in (401, 403):
                    raise InvalidAuth("The API rejected the token")
                if response.status == 404:
                    raise Missing("Resource not found")
                if response.status >= 400:
                    detail = f"MealPlanner returned HTTP {response.status}"
                    target = None
                    if response.content_type in ("application/problem+json", "application/json"):
                        problem = await response.json(content_type=None)
                        if isinstance(problem, dict):
                            detail = str(problem.get("title") or detail)[:300]
                            target = problem.get("target")
                    raise RequestRejected(response.status, detail, target)
                if response.status == 204:
                    return None
                if response.status not in (200, 201, 202):
                    raise ApiError(f"MealPlanner returned HTTP {response.status}")
                if image:
                    if response.content_type != "image/webp":
                        raise ApiError("Unexpected image format")
                    return await response.read()
                return await response.json()
        except (ClientError, TimeoutError, ValueError) as err:
            raise ApiError("Could not read the MealPlanner response") from err

    async def settings(self):
        data = await self._get("settings")
        if not isinstance(data, dict) or not isinstance(data.get("timeZoneId"), str) or not data.get("weekStartsOn"):
            raise ApiError("Invalid MealPlanner settings")
        return data

    async def meals(self, start: date, days: int):
        rows = await self._get("mealplans/upcoming", params={"from": start.isoformat(), "days": days})
        if not isinstance(rows, list):
            raise ApiError("Expected a list of published meals")
        try:
            return [display_meal(row) for row in rows]
        except (ValueError, KeyError, TypeError, AttributeError) as err:
            raise ApiError("Invalid scheduled meal") from err

    async def recipe(self, recipe_id: str, revision: int):
        data = await self._get(f"recipes/{UUID(recipe_id)}", params={"revision": revision})
        if (not isinstance(data, dict) or not isinstance(data.get("recipe"), dict)
                or data["recipe"].get("id") != recipe_id or data["recipe"].get("revision") != revision
                or not isinstance(data.get("ingredients"), list) or not isinstance(data.get("steps"), list)):
            raise ApiError("Invalid recipe revision")
        return data

    async def image(self, recipe_id: str, thumbnail: bool):
        return await self._get(f"recipes/{UUID(recipe_id)}/image",
                               params={"thumbnail": str(thumbnail).lower()}, image=True)


def display_meal(row):
    """Only copy fields used by entities and cards. Construct all fetch URLs locally."""
    recipe = row["recipe"]
    return {
        "date": date.fromisoformat(row["date"]).isoformat(), "type": row["mealType"],
        "servings": row["servings"], "cook_servings": row["cookServings"], "leftover_from": row["leftoverFrom"],
        "id": str(UUID(recipe["id"])), "revision": int(recipe["revision"]), "version": str(UUID(recipe["version"])),
        "name": recipe["name"], "description": recipe["description"][:250],
        "favorite": recipe.get("favorite", False), "isStandard": recipe.get("isStandard", True), "rating": recipe.get("rating"),
        "image": bool(recipe["imageUrl"]), "minutes": recipe["totalMinutes"],
        "nutrition": recipe["nutritionPerServing"],
    }
