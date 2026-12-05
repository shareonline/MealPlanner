#!/usr/bin/python3
"""Stand in for model inference while the real container worker processes a test job."""
import json
from pathlib import Path
import sys

assert sys.argv[1] == "exec"
prompt = sys.stdin.read()
assert "Create one dinner recipe" in prompt
recipe = {"name": "Bønnegryde fra containertesten", "baseServings": 2, "cookingMinutes": 20,
          "nutritionPerServing": {"calories": 500, "proteinGrams": 40},
          "ingredients": [{"name": "Bønner", "quantity": 300, "unit": "Gram"}],
          "steps": ["Lad bønnerne simre."]}
Path(sys.argv[sys.argv.index("-o") + 1]).write_text(json.dumps({"recipes": [recipe if "Danish" in prompt else {}]}))
