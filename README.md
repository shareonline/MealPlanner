# MealPlanner

MealPlanner is a controller-based ASP.NET Core 11 API for a household recipe library, meal calendar and shopping list. Home Assistant and administration clients share the same REST contract. PostgreSQL stores the recipes, their revisions, images, household preferences and meal plans.

## Install on Proxmox VE with local PostgreSQL

Run this in a **root shell on your x86-64 Proxmox VE host**:

```bash
curl -fL --retry 3 https://raw.githubusercontent.com/shareonline/MealPlanner/main/deploy/proxmox/create-lxc.sh -o /root/create-mealplanner-lxc.sh &&
  bash /root/create-mealplanner-lxc.sh
```

At **Installation [1]**, press **Enter** for **Simple**. This installs the API and PostgreSQL together in one unprivileged Debian 13 container using DHCP on `vmbr0`. Note the container ID printed during setup. If you already have a PostgreSQL server or need a different network bridge, choose **Advanced**. [Proxmox setup and maintenance guide](deploy/proxmox/README.md)

## Home Assistant

Once installation finishes, run the following in the **same Proxmox host shell**. Replace `120` with your container ID:

```bash
pct exec 120 -- /usr/local/sbin/mealplanner pair
```

Copy the **API URL** and **Home Assistant read key** from the output. The URL will look like `http://192.168.1.50:5080`.

1. [Open MealPlanner in the Home Assistant Marketplace](https://my.home-assistant.io/redirect/hacs_repository/?owner=shareonline&repository=MealPlanner&category=integration), install the integration, and restart Home Assistant. This link also opens HACS on older versions.
2. Go to **Settings → Devices & services → Add integration → MealPlanner**. Enter the API URL. For planning, use the key printed by `mealplanner key show admin` inside the container. The pairing read key also works for viewing meals and ingredients.
3. Open **MealPlanner** in the Home Assistant sidebar. Setup adds the menu entry and selects your weekly plan automatically.

The sidebar opens in Danish. Choose **English** at the top to switch languages. Choose **Planlæg fra biblioteket** for saved recipes or the robot button to use the available AI. The same choice is available for a single dinner. Replacing a populated week asks for confirmation with the selected source. Select a weekday to move or swap meals.

Administrators use **AI-forbindelse** for OpenAI, Anthropic, a local OpenAI-compatible endpoint, or pairing a local Codex/Claude worker. **Brugeradgang** grants planning or editing rights to household users and issues personal API keys. **Husstand** configures portions, nutrition, time limits, week boundaries and scheduling. **Opskrifter og planer** manages the library, photos, drafts, published plans and shopping checklists.

For an existing installation, run `mealplanner update` in the API container, update the integration under **Settings → Updates**, and restart Home Assistant. If you originally paired a read key, use **Reconfigure** on the MealPlanner integration to enter its admin key once. [Dashboard options and manual installation](ha-mealplanner/README.md)

For new AI recipes choose a locally signed-in Codex or Claude worker, a server-side provider key, or local generation with a provider fallback. A local MCP connection also lets an agent search recipes and publish a week from your chat. [Connect your agent](agents/README.md)

### Redigér dagens ret

Med **Find et foto af retten på nettet** bruger MealPlanner husstandens tilsluttede tekst-AI. Hvis opskriftskilderne mangler et passende foto, laver AI'en søgeord til Wikimedia Commons og vælger ud fra filernes titler og beskrivelser. Du får et billedforslag med fotograf, kilde og licens. Under **Husstand** kan du begrænse søgningen til opskriftens egen kilde.

Vælg **Redigér opskrift** på retten, og åbn **Opdatér fra nettet eller AI** for at forbedre den eksisterende opskrift. Mangler retten et billede, foreslår **Lav AI-forslag** både tekst og et foto af samme ret fra billedkilderne. Du kan også vælge en tilsluttet billedmodel, uploade dit eget foto eller beholde billedet og kun ændre teksten. Gennemgå forhåndsvisningen og tryk **Gem forslag på retten**. Det gemmer en ny version af samme biblioteksopskrift og bruger den på den valgte dag. Billedet deles af alle forekomster af opskriften.

Åbn måltidet og vælg **Redigér opskrift**. Du redigerer den nyeste biblioteksversion og kan gemme den på den valgte dag. Under **Opdatér fra nettet eller AI** kan du se kildens ingredienser, bruge kildens fremgangsmåde eller få et redigerbart forslag fra husstandens AI. For retter uden en registreret kilde kan du indsætte et opskriftslink fra en af husstandens aktive kilder. **Fjern fra denne dag** frigør pladsen i kalenderen. En opskrift kan slettes fra biblioteket, når den ikke længere bruges i en plan.

### Find en anden ret til en dag

Åbn dagen og skriv fx **lasagne med oksekød** under **Fast krav**. Du kan også skrive **lasagne** og trykke på **Oksekød**. Vælg derefter biblioteket eller AI. Kravet gælder kun for den valgte dag. Retten skal passe til navnet, og ingredienslisten skal indeholde det ønskede kød. Hvis det ikke lykkes, beholder du din plan. Brug **Tilføj ønsker til AI** til blødere ønsker, fx en mild smag.

Tryk på **Find en anden ret** efter en udskiftning for at genbruge eller ændre kravene. Husstanden deler en historik på op til 12 opskrifter pr. dato. Biblioteket prioriterer uprøvede retter, og AI får navn og op til fem ingredienser fra hver tidligere ret med i næste søgning. Historikken gemmer kun opskrifts-id’er. Procentfordelingen for kød og fisk er vejledende, også ved 0 %.

### Fravalg i madforslag

Under **Husstand → Fravalg** kan du skrive ét navn pr. linje og vælge **Gem husstand**. **Undgå ingredienser** og **Undgå opskrifter** filtrerer fremtidige forslag fra biblioteket og AI. Under **Brug ingredienser sjældnere** kan du angive ingredienser, som stadig gerne må indgå, når udvalget er lille. I biblioteket kan du åbne en opskrift og vælge **Fravælg denne ret i forslag**. Fjern navnet fra listen og gem for at tillade retten igen.

### Opskrifter med billeder

På brede skærme vises ingredienser og fremgangsmåde side om side. Fotoet bruger den største brugbare billedvariant, op til 2560 pixels på den længste led. Når begge udbydere har en ret med samme navn, kan MealPlanner vælge den andens foto, hvis det har højere opløsning. Under **Husstand** kan du slå **Brug kun billeder fra opskriftens kilde** til. Indstillingen er som standard slået fra. Åbn en gemt opskrift i biblioteket og vælg **Hent foto fra opskriftskilder** for at erstatte dens foto med det valgte kildebillede.

Åbn **Opskrifter og planer → Bibliotek**, beskriv retten, og vælg **Find og gem opskrift med billede**. MealPlanner gemmer ingredienser, fremgangsmåde, portioner, tid, næringsestimat, kilde og foto i din database. AI-genererede uger og udskiftning af en enkelt dag bruger også opskrifter med billeder. MealPlanner prøver de aktive kilder i husstandens rækkefølge. Mummum står først som standard, efterfulgt af Food Hero og Make Better Food. Åbn en ret for at se originalopskriften og billedets kilde. [Food Hero](https://foodhero.org/) · [Make Better Food](https://www.makebetterfood.com/recipes/entrees/) · [Vilkår for opskrifter og fotos fra Make Better Food](https://www.makebetterfood.com/about/license.html)

Under **Husstand → Opskriftskilder** kan du flytte kilder op og ned, slå dem fra og tilføje egne domæner. Mummum leverer opskriftslinks gennem sit offentlige WordPress-API. Ingredienser, trin og foto læses fra sidens strukturerede opskriftsdata. Food Hero bruger et sitemap, og Make Better Food bruger sit aftensmadsindeks. For egne domæner prøver MealPlanner WordPress og derefter links på forsiden. Opskrifterne skal have læsbare Recipe-data og et brugbart billede fra samme domæne for at kunne indgå i en illustreret plan. [Mummums aftensmadsindeks](https://mummum.dk/wp-json/wp/v2/posts?categories=12&per_page=5&_fields=link) · [Eksempel på en opskrift](https://mummum.dk/pulled-chicken-pita/)

Skriv husstandens ønsker under **Faste ønsker til AI**, fx »simple retter på hverdage«. Feltet er tomt som udgangspunkt. Eksisterende madønsker følger med.

Når AI tilpasser en opskrift fra en kilde, kan du læse ændringerne under **Tilpasninger** ved kildelinket. I biblioteket kan du redigere noten eller tilføje en til en ældre opskrift. Angiv gerne både originalens og din opskrifts mængder, for eksempel »Kyllingebrystet er øget fra 1 pund (ca. 454 g) til 850 g«. [Food Heros originale kyllingechili](https://foodhero.org/recipes/white-chicken-chili)

Tryk på stjernen **Favorit** for at kunne filtrere retten frem i biblioteket. Vælg **Standardret** for at få den foreslået oftere, når du planlægger fra biblioteket. Almindelige retter indgår også i rotationen, og husstandens fravalg gælder stadig. Du kan ændre begge markeringer i kalenderen, i dagsmenuen, på den åbne opskrift og i biblioteket. Valget gemmes straks for hele husstanden. Nye AI-opskrifter starter uden markeringer, og manuelt oprettede opskrifter starter som standardretter.

## Run locally

Install the .NET 11 SDK and provide a PostgreSQL database. The commands below use PowerShell and Docker to start a fresh PostgreSQL 18 instance with a named data volume. If you have PostgreSQL already, set the connection string for that database and skip the Docker command.

```powershell
$dbPassword = [Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
docker run --name mealplanner-postgres -d -p 127.0.0.1:5432:5432 -v mealplanner-data:/var/lib/postgresql -e POSTGRES_DB=mealplanner -e POSTGRES_USER=mealplanner -e "POSTGRES_PASSWORD=$dbPassword" postgres:18
$env:ConnectionStrings__MealPlanner = "Host=127.0.0.1;Database=mealplanner;Username=mealplanner;Password=$dbPassword"
$env:Authentication__AdminToken = [Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
$env:Authentication__ReadToken = [Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
$env:ASPNETCORE_ENVIRONMENT = 'Development'
dotnet run --project MealPlanner.WebApi -- --import-example
dotnet run --project MealPlanner.WebApi --urls http://localhost:5080
```

The optional import creates the six Danish dinners from 5–10 December 2026 in one transaction. Repeating the import returns the existing plan. Its ingredient quantities are for two people and its nutrition values are estimates per portion. Recipe images can be uploaded or generated after import.

Open [Swagger UI](http://localhost:5080/swagger) in development and enter the admin token under **Authorize**. In the same PowerShell environment, this reads the plan and its shopping list.

```powershell
$headers = @{ Authorization = "Bearer $env:Authentication__ReadToken" }
$plan = Invoke-RestMethod 'http://localhost:5080/api/mealplans/current?date=2026-12-05' -Headers $headers
$plan.meals | Select-Object date, servings, @{n='Dinner';e={$_.recipe.name}}
Invoke-RestMethod "http://localhost:5080/api/mealplans/$($plan.id)/shopping-list" -Headers $headers
```

For a hosted instance, keep the connection string and tokens in the service's secret configuration and expose the API over HTTPS. The admin token is required. The optional read token allows Home Assistant to fetch data and images. Each configured token must be distinct and at least 32 characters long. Home Assistant should fetch protected images server-side and serve them to its dashboard through its own authenticated proxy.

## API

The OpenAPI document at `/openapi/v1.json` describes request and response types. It requires a bearer token in production. All application endpoints require authentication. Mutations and AI requests require the admin token.

| Resource | Operations |
| --- | --- |
| `/api/recipes` | Create or browse recipes. Combine `search`, `tag`, `favorite` and `standard` with `page` (one-based) and `pageSize` (1–100, default 25). The response contains `items`, `pageNumber`, `pageSize`, filtered `totalCount`, `totalPages`, `hasPreviousPage` and `hasNextPage`. An empty result has zero pages. A request past the last page returns an empty list. |
| `/api/recipes/{id}` | Read details, save a new revision or delete an unused recipe. Use `?revision=N` for historical ingredients and steps. |
| `/api/recipes/{id}/feedback` | Set a household favorite and an optional 1–5 rating. |
| `/api/recipes/{id}/image` | Upload a JPEG, PNG or WebP as multipart form field `file`, retrieve the WebP, or delete it. Use `?thumbnail=true` for the small version and `If-None-Match` for conditional reads. |
| `/api/mealplans`, `/api/mealplans/{id}` | Create, list, read, replace and delete plans. Filter the list by `status` for drafts or published history. |
| `/api/mealplans/{id}/meals/{date}/{mealType}` | Replace one scheduled dish or its serving count. Linked leftover meals follow a replacement dish. |
| `/api/mealplans/current`, `today`, `tomorrow`, `upcoming` | Fetch the published plan, a day's dinner, or calendar entries. Current accepts `date`. Today and tomorrow accept `mealType`. Upcoming accepts `from`, `days` and `mealType`. Empty individual lookups return 404. |
| `/api/mealplans/{id}/shopping-list` | Get combined quantities or PUT an item's checked state using its `ingredientKey` and `unit`. Changes to quantities reopen affected items. |
| `/api/mealplans/generate`, `/api/mealplans/{id}/publish` | Create a draft from the library and publish it after review. |
| `/api/mealplans/statistics?from=YYYY-MM-DD&to=YYYY-MM-DD` | Read published servings, cooking sessions, leftovers, recipe frequency, weighted nutrition and estimated cost for a date range. |
| `/api/settings` | Read or change household time zone, serving count, planning week, food preferences, time and nutrition targets, and scheduled draft generation. |
| `/api/recipes/suggest`, `/api/recipes/{id}/image/generate` | Request an editable AI recipe suggestion or generate and store a recipe image. POST the reviewed suggestion to `/api/recipes` to save it. |
| `POST /api/recipes/discover` | Send a `description` to discover and save a new illustrated recipe. Returns the saved recipe, its image URL and source slug. |
| `GET /api/recipes?standard=true`, `GET /api/recipes?favorite=true` | Filter the library. Set the independent `isStandard` and `favorite` flags through recipe feedback. |

For changes to existing resources, send `?version=<guid>` using the version returned by the latest read. Recipe details hold it under `recipe.version`. Grocery check-offs use the plan version. A 409 indicates a stale version, a conflicting published period, or a recipe still referenced by a plan. The API returns Problem Details for validation and conflict responses.

## Planning behavior

Household defaults are Europe/Copenhagen, Saturday start, six dinners, two portions, 450–600 kcal and 35–50 g protein per portion. The weekday limit is 35 minutes and the weekend limit is 90. Calendar dates follow the household time zone, including daylight saving transitions.

For example, POST the following to `/api/mealplans/generate` after populating the library.

```json
{
  "startDate": "2026-12-12",
  "days": 6,
  "servings": 2,
  "reuseLeftovers": true,
  "preferSeasonal": true,
  "favorSharedIngredients": true
}
```

The generator filters by nutrition and cooking time, then ranks recipes using recent plans, shared ingredients between proposed dishes, favorite ingredients, seasonal months, ratings and favorites. The `RyeBread` tag supports the household's weekly rye-bread preference. With leftovers enabled, it pairs a cooking day with the next day's dinner. The cooking day exposes `cookServings` for both meals. Shopping totals count each served portion once.

An optional `budgetDkk` requires eligible recipes to have an `estimatedCostDkkPerServing`. The generator reserves each cooking day's lowest eligible cost and spreads the remaining budget across cooking days. A 422 explains when the library cannot satisfy the hard limits. Missing prices produce a null cost estimate in reports. Plan averages are per scheduled meal. Date-range nutrition statistics weight each meal by servings.

Enable `scheduleEnabled` in settings to create a draft the day before the configured week starts. The hosted service checks on startup and every 30 minutes while running. A database uniqueness constraint prevents duplicate scheduled drafts. Manual publication makes the plan visible on calendar endpoints.

### Optional AI

Set `OpenAI__ApiKey` and `OpenAI__TextModel` to enable recipe suggestions and `"useAi": true` in a plan-generation request. Select a model supporting Chat Completions JSON mode. The server validates suggestions and verifies every selected recipe against that day's eligible library. Set `OpenAI__ImageModel` to a GPT Image model supporting WebP output to enable image generation. Set `OpenAI__UseForScheduledPlans=true` to use AI for scheduled drafts. Leaving these settings unset runs the library planner locally. [Chat Completions](https://developers.openai.com/api/reference/resources/chat/subresources/completions/methods/create) · [Image generation](https://developers.openai.com/api/reference/resources/images/methods/generate)

## Persistence and extension

- **MealPlanner.Domain** defines the recipe, revision, ingredient, meal plan and household entities.
- **MealPlanner.Application** defines the HTTP-independent contracts, validation and dinner-selection rules.
- **MealPlanner.Infrastructure** contains the Npgsql DbContext, EF entity configurations, migrations, queries, image processing and generation provider.
- **MealPlanner.WebApi** hosts MVC controllers, authentication, OpenAPI, Problem Details and the scheduled worker.
- **MealPlanner.Tests** exercises the HTTP contract with the real PostgreSQL provider and migrations.

Each scheduled meal references a specific recipe revision by composite foreign key. Its ingredients, instructions, nutrition and serving yield stay reproducible after library edits. Feedback and images belong to the reusable recipe. The ingredient catalog gives each ingredient a common identity. Measured quantities retain their units and precision. The shopping query scales quantities by recipe yield and merges compatible metric units.

Published plans have a PostgreSQL date-range exclusion constraint. Drafts may overlap. The database enforces unique slots per date and meal type, references for leftover batches, and restricted deletion of scheduled recipes. EF concurrency tokens protect household settings, recipes and plans. Image bytes and thumbnails live in a separate table so catalog and calendar reads avoid transferring them. Database backups include both images and recipe history.

Startup applies migrations by default. To run migrations separately, set `Database__ApplyMigrationsOnStartup=false` and run the pinned EF tool with the same connection string.

```powershell
dotnet tool restore
dotnet ef database update --project MealPlanner.Infrastructure --startup-project MealPlanner.WebApi
dotnet ef migrations has-pending-model-changes --project MealPlanner.Infrastructure --startup-project MealPlanner.WebApi
```

## Verification

```powershell
dotnet build MealPlanner.slnx -c Release
dotnet test --solution MealPlanner.slnx -c Release
```

Tests start PostgreSQL 18 through Testcontainers when Docker is available. To use an existing test server, set `MEALPLANNER_TEST_POSTGRES` to a maintenance-database connection string whose role can create databases. The suite creates and removes its own uniquely named database. AI contract tests use local responses.
