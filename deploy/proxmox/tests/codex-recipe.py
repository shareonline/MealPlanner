#!/usr/bin/python3
"""Stand in for model inference while the real container worker processes a test job."""
import json
from pathlib import Path
import sys
import time

assert sys.argv[1] == "exec"
prompt = sys.stdin.read()
if "Create one dinner recipe" in prompt or "Create seven different dinner recipes" in prompt:
    schema = json.loads(Path(sys.argv[sys.argv.index("--output-schema") + 1]).read_text())
    assert schema["properties"]["recipes"]["minItems"] == (7 if "Create seven" in prompt else 1)
else:
    assert "--output-schema" not in sys.argv
if "Create one dinner recipe" not in prompt or "--model" in sys.argv:
    assert sys.argv[sys.argv.index("--model") + 1] == "gpt-6.2-sol"
    assert "model_reasoning_effort=low" in sys.argv
recipe = {"name": "Bønnegryde fra containertesten", "baseServings": 2, "cookingMinutes": 20,
          "nutritionPerServing": {"calories": 500, "proteinGrams": 40},
          "ingredients": [{"name": "Bønner", "quantity": 300, "unit": "Gram"}],
          "steps": ["Lad bønnerne simre."]}
if "Create one practical recipe" in prompt:
    result = recipe
elif "Choose one recipe ID" in prompt:
    data = json.loads(prompt.split("\n", 1)[1])
    result = {"ids": [day["choices"][0]["id"] for day in data["menu"]]}
elif "Create seven different dinner recipes" in prompt:
    assert "Generate the requested dinners" not in prompt  # same recipe-job protocol as the connection test
    time.sleep(40)
    result = {"recipes": [dict(recipe, name=f"Testret {i}", ingredients=[
        {"name": f"Bønner {i}", "quantity": 300, "unit": "Gram"}]) for i in range(7)]}
else:
    assert "Create one dinner recipe" in prompt
    result = {"recipes": [recipe if "Danish" in prompt else {}]}
Path(sys.argv[sys.argv.index("-o") + 1]).write_text(json.dumps(result))
