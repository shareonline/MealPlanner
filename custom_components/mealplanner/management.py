"""Map collection operations to the authenticated household API."""
import base64
from uuid import UUID

from aiohttp import FormData

COLLECTIONS = {
    "recipes": {"GET", "POST"}, "recipes/suggest": {"POST"}, "recipes/discover": {"POST"},
    "recipes/{id}": {"GET", "PUT", "DELETE"}, "recipes/{id}/feedback": {"PUT"},
    "recipes/{id}/image": {"GET", "PUT", "DELETE"}, "recipes/{id}/image/generate": {"POST"},
    "recipes/{id}/image/from-source": {"POST"}, "recipes/{id}/image/suggest": {"POST"},
    "recipes/{id}/image/preview-upload": {"POST"}, "recipes/{id}/image/preview-link": {"POST"},
    "recipes/{id}/suggest-update": {"POST"}, "recipes/{id}/reference": {"POST"},
    "mealplans": {"GET", "POST"}, "mealplans/generate": {"POST"},
    "mealplans/{id}": {"GET", "PUT", "DELETE"}, "mealplans/{id}/publish": {"POST"},
    "mealplans/{id}/shopping-list": {"GET", "PUT"}, "mealplans/statistics": {"GET"},
}


async def manage(client, request):
    resource, method = request["resource"], request["method"]
    if method not in COLLECTIONS.get(resource, set()):
        raise ValueError
    path = resource.format(id=str(UUID(request["id"]))) if "{id}" in resource else resource
    params = request.get("params", {})
    if not isinstance(params, dict) or set(params) - {"page", "pageSize", "search", "status", "version", "photoToken", "from", "to", "revision", "tag", "favorite", "standard"}:
        raise ValueError
    if resource == "recipes/{id}/image" and method == "GET":
        photo = await client.image(str(UUID(request["id"])), True)
        return {"thumbnail": base64.b64encode(photo).decode("ascii")}
    if resource == "recipes/{id}/image/preview-upload" or (resource == "recipes/{id}/image" and method == "PUT"):
        raw = base64.b64decode(request["file"], validate=True)
        if not raw or len(raw) > 8 * 1024 * 1024:
            raise ValueError
        form = FormData()
        form.add_field("file", raw, filename="recipe-image", content_type="application/octet-stream")
        return await client.request(method, path, params=params, form=form)
    return await client.request(method, path, params=params, body=request.get("body"), timeout=750 if resource in ("recipes/discover", "recipes/{id}/image/suggest") else 210)

