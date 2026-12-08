# /// script
# requires-python = ">=3.11"
# dependencies = ["mcp>=1.12,<2"]
# ///
"""MealPlanner tools for a local MCP client such as Codex or Claude."""
from datetime import date
from urllib.parse import urlencode
from uuid import UUID

from mcp.server.fastmcp import FastMCP
from mealplanner_client import MealPlanner

mcp = FastMCP("MealPlanner")
api = MealPlanner()


@mcp.tool()
def search_recipes(search: str = "", tag: str = "", page: int = 1) -> dict:
    """Search the household recipe library by name or tag."""
    return api.call("GET", "recipes?" + urlencode({"search": search, "tag": tag, "page": page}))


@mcp.tool()
def read_recipe(recipe_id: UUID) -> dict:
    """Read ingredients, quantities and cooking instructions."""
    return api.call("GET", f"recipes/{recipe_id}")


@mcp.tool()
def week_brief(start: date, language: str = "da", instructions: str = "") -> dict:
    """Get the seven daily targets, household preferences and required recipe format."""
    params = {"language": language}
    if instructions.strip():
        params["instructions"] = instructions.strip()
    return api.call("GET", f"weeks/{start}/prompt?" + urlencode(params))


@mcp.tool()
def publish_week(start: date, recipes: list[dict]) -> dict:
    """Save seven complete recipes and publish their meals in an empty week."""
    return api.call("POST", f"weeks/{start}/recipes", {"recipes": recipes})


@mcp.tool()
def week_ingredients(start: date) -> list:
    """Get the scaled, combined ingredients for seven days."""
    return api.call("GET", f"weeks/{start}/ingredients")


if __name__ == "__main__":
    mcp.run(transport="stdio")
