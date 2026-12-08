# MealPlanner for Home Assistant

A HACS integration and a bundled Lovelace card for the MealPlanner .NET API. The card features today's dinner, then the rest of the household's planning week. Tap **View recipe** or a meal in the list to see the scheduled recipe revision, photo, ingredients, method, and per-serving nutrition.

## Ugenavigation i sidepanelet

Under **Tilføj ønsker til AI (valgfrit)** kan du skrive en instruktion til den ret eller uge, du er ved at planlægge. Åbn fx en ret, vælg **Vælg en anden aftensmad**, skriv »behold tomatsovsen og brug kylling«, og vælg **Find ny ret med AI**. Ved en ny eller udfyldt uge bruger du feltet sammen med **Planlæg ugen med AI**. Faste madønsker for alle forslag kan du gemme under **Husstand**.

Brug pilene over madplanen til at bladre en uge tilbage eller frem. Klik på **uge og år** for at gå direkte til et ISO-ugenummer, eller vælg **Denne uge** for at komme tilbage. Ugenummeret følger madplanens første dag, også når husstandens uge starter på en anden dag end mandag.

Åbn en ret i en tidligere uge, og vælg **Sæt på madplanen**. Vælg en dag i denne eller næste uge. Hvis måltidet er optaget, viser panelet retten og lader dig vælge **Erstat retten**. Kopien bruger den gemte opskriftsversion og det oprindelige antal portioner uden AI-kald.

**Planlæg fra biblioteket** er standard. Når AI er tilgængelig, kan du vælge robotknappen **Planlæg ugen med AI**. Knappen viser den gemte udbyder, serverens AI eller en tilsluttet agent. Begge knapper beder om bekræftelse, før de erstatter en udfyldt uge. Åbn blyanten på en dag eller **Vælg en anden aftensmad** på retten for at vælge bibliotek eller AI til den enkelte dag. En administrator kan tilslutte, skifte og teste en udbyder under **AI-forbindelse**.

Ved AI-generering med billeder kontrollerer API'et opskriftssider og fotos, før menuen sendes til AI. Under **Husstand → Opskriftskilder** vælger du rækkefølgen. Mummum, Food Hero og Make Better Food er indbyggede kilder. Du kan deaktivere dem, tilføje egne domæner og skrive faste ønsker til AI. På hver opskrift kan du åbne den oprindelige kilde. Containeren gemmer kontrollerede kandidater lokalt i op til syv dage. Hvis der stadig mangler brugbare opskrifter til ugen, kan du fortsætte med AI uden billeder eller bruge biblioteket uden AI. Valget gælder kun den aktuelle handling.

## Install

For Proxmox, use the [MealPlanner LXC installer](../deploy/proxmox/README.md) to deploy the API. Run `mealplanner pair` in the container for the address and read key requested during integration setup.

**From this checkout** — Copy the [integration directory](../custom_components/mealplanner) into your Home Assistant configuration directory under `custom_components/mealplanner`. Restart Home Assistant and follow the setup steps below. The compiled dashboard module and brand icon are included.

**Through Marketplace or HACS** — [Open MealPlanner in your Home Assistant](https://my.home-assistant.io/redirect/hacs_repository/?owner=shareonline&repository=MealPlanner&category=integration), install it, then restart Home Assistant. On Home Assistant 2026.11 and later, you can also open **Settings → Marketplace → Add from link** and enter `shareonline/MealPlanner`. The download includes the Lovelace card. The MealPlanner API and PostgreSQL run separately.

1. Under **Settings → Devices & services → Add integration**, select **MealPlanner**.
2. Enter the MealPlanner server's base URL, such as `https://meals.example.org`, and the admin key for planning or the read key for viewing. Include any deployment path prefix. The integration appends `/api`.
3. Open **MealPlanner** in the sidebar. Setup registers the page automatically, including when an existing installation starts after an update. The page shows one weekly plan for each MealPlanner week sensor your account can access.
4. To change the polling interval or the first day of the week, use the integration's **Configure** action. **Reconfigure** updates the server address and credentials while keeping entity identities.

The server must be reachable from Home Assistant. HTTPS deployments use normal certificate verification. The frontend fetches protected photos and recipes through authenticated Home Assistant routes. The MealPlanner token stays in the server-side config entry.

## Plan a week

The sidebar defaults to Danish. The language selector also offers English. Open a weekday to choose a library dinner, ask the connected AI for a new dinner, or swap days. Moving to an empty date moves all of the original day's meals. Replacing a populated week requires confirmation. Manual edits also work across published plan boundaries.

Install version 1.4.0 or later of the API and integration. Pair the server's admin key once using **Reconfigure**. Administrators can then grant individual Home Assistant users access under **Brugeradgang**. Readers can view the week, planners can generate or move meals, and editors can additionally change recipes and household settings. User keys for direct API access have the same roles. Revoking a grant invalidates its key. Agent keys are available under **AI-forbindelse**. [Connect a local agent or API provider](../agents/README.md)

**Husstand** edits the server's preferences. **Indstillinger** controls protein percentages. **Opskrifter og planer** lets you create recipes, upload photos, record feedback, create or publish drafts and check off shopping items. **AI-forbindelse** stores a provider key on the server and can send a short test request to the selected model. Choose **Lokal AI-server** and enter its base URL (including the API prefix) and model name for an OpenAI-compatible service.

Planners can read the active AI source, target and library selection capability at `GET /api/kitchen/planning-ai`. Direct clients use `GET/PUT /api/kitchen/connection`, `POST /api/kitchen/connection/test`, `GET /api/kitchen/permissions`, `GET /api/kitchen/members`, `PUT/DELETE /api/kitchen/members/{id}`, `POST /api/kitchen/members/{id}/token` and `POST /api/kitchen/workers`. A week change posts `day`, `week` or `swap` to `/api/weeks/{start}/edit` with the displayed slots as `expected`. The authenticated OpenAPI document at `/openapi/v1.json` contains the request schemas.

## Dashboard

To show the same plan on another dashboard, choose **Edit dashboard → Add card → MealPlanner** and select the week sensor, or use this YAML.

```yaml
type: custom:mealplanner-week-card
entity: sensor.mealplanner_week
title: Madplan
layout: table
```

The picker selects the actual week sensor. The entity ID can differ across languages, multiple servers, or renamed entities. The card follows Home Assistant's language and light/dark theme. English and Danish are included.

| Setting | Default | Effect |
| --- | --- | --- |
| `layout` | `table` | Compact weekly list or `grid` for a wall tablet |
| `columns` | `2` | One to four grid columns, adapted to narrow screens |
| `highlight_today` | `true` | Feature today's dinner above the remaining weekly meals |
| `show_images` | `true` | Show a full dinner photo and weekly thumbnails |
| `show_calories`, `show_protein`, `show_cooking_time` | `true` | Choose which metrics appear in the overview |
| `show_recipe_dialog` | `true` | Open meal details with a click or the keyboard |
| `title` | Localized “Meal plan” | Customize the heading |

The week uses the API household's time zone and first day of the week. It includes every published meal type in those seven calendar days, even when two published plans meet midweek. A missing dinner and an unreachable API have separate states. The weekly nutrition summary averages scheduled meals per serving.

Recipe ingredient quantities scale from the stored recipe yield to the number of portions being cooked. For batch meals the dialog shows both servings and cooking portions. Leftover meals identify the original cooking date. Missing photos use a dish icon. To populate them, upload or generate recipe photos in the MealPlanner API. The December example import provides recipes and a plan.

## Entities

Each API connection creates a MealPlanner device with these entities.

| Entity | Use |
| --- | --- |
| Week sensor | Meal count and bounded weekly card data |
| Today and tomorrow sensors | Dinner names for announcements and automations |
| Today's calories, protein and cooking time | kcal, grams and total preparation plus cooking minutes |
| Weekly average calories and protein | Per-meal averages |
| Today and tomorrow image entities | Meal photos for other Home Assistant dashboards |
| Meal calendar | All-day events for published meals, with date-range queries |

Polling defaults to 15 minutes. A valid empty week reports zero meals. Connection failures mark entities unavailable and are retried. A rejected token opens Home Assistant's reauthentication flow. Recipe instructions and photos load on demand, and the proxy enforces the requesting user's access to the selected week sensor.

## Development

The integration runs entirely from `custom_components/mealplanner`. The TypeScript/Lit source and browser tests live in `frontend`. Commit the rebuilt module alongside card changes so HACS installations can use it directly.

```sh
cd ha-mealplanner/frontend
pnpm install --frozen-lockfile
pnpm run build
pnpm exec playwright install chromium
pnpm test
```

Use Node 24 and pnpm 11. Set `CHROMIUM_PATH` to test against an existing Chromium-based browser. From the MealPlanner repository root, a Home Assistant Core container can run the Python client tests and boot a temporary integration against a local API fixture.

```sh
docker run --rm -v "$PWD:/src:ro" -w /src --entrypoint python ghcr.io/home-assistant/home-assistant:2026.12.0 -m unittest discover -s ha-mealplanner/tests
docker run --rm -v "$PWD:/src:ro" -w /src --entrypoint python ghcr.io/home-assistant/home-assistant:2026.12.0 ha-mealplanner/tests/smoke_core.py
```

The smoke test also accepts `MEALPLANNER_TEST_URL` and `MEALPLANNER_TEST_TOKEN_FILE` for a running MealPlanner API with a published meal and photo in the current week. It checks Home Assistant setup, entities, calendar events, authenticated media, entity permissions, options and reload.

### Fejlsøgning af en AI-uge

Når du vælger **Generér uge med AI** eller bruger AI til at udskifte en ret, får opgaven et id i containerens API. Panelet viser det aktuelle trin og henter status med korte kald. Du kan lukke panelet undervejs. Åbn det igen i samme browser med samme Home Assistant-bruger for at følge opgaven. Ved en afbrudt forbindelse fortsætter panelet med at spørge efter samme id.

Hvis selve API’et genstarter under arbejdet, kan du finde opgaven som **Afbrudt** i fejlsøgningen. Tjek den viste uge, før du prøver igen. De seneste 20 forløb gemmes i containeren.


Åbn **AI-forbindelse → Åbn fejlsøgning** som administrator. Her vises API-version, seneste kontakt fra containeragenten og en tidslinje for AI-generering og udskiftning af retter. Vælg en tidligere opgave for at se, om den nåede billedkilderne, agenten, kontrollen af opskrifterne og databasen.

**Start ugeprøve** bruger den rigtige Codex-agent i containeren til syv retter for den viste uge. Prøven bruger din Codex-kvote og ruller prøvens databaseændringer tilbage. Slå billeder fra for at afgrænse en fejl til billedkilderne. Du kan lukke panelet og åbne historikken igen, mens prøven kører. **Hent diagnoserapport** eksporterer status og den valgte opgaves hændelser som JSON. På den administrerede container bevares de seneste 20 rapporter i API'ets datamappe over genstart. Diagnoserne indeholder fejlkoder og tidspunkter frem for API-nøgler, prompts eller rå CLI-output.
