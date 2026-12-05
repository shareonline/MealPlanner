# Brug din agent med MealPlanner

Opdatér først API-containeren med `mealplanner update`. Brug dernæst **Indstillinger → Opdateringer** i Home Assistant til at installere integrationen og genstart Home Assistant. For at generere uger skal du være administrator i Home Assistant, og MealPlanner-integrationen skal være konfigureret med serverens administratornøgle. Den fås med `mealplanner key show admin` i containeren.

## Generér fra Home Assistant med din lokale agent

Hent og udpak [mealplanner-agents.zip](https://github.com/shareonline/MealPlanner/releases/download/v1.3.0/mealplanner-agents.zip) på computeren, hvor du bruger Codex eller Claude. Behold filerne i mappen `agents` sammen. Du skal bruge Python 3.11 eller nyere og en lokalt installeret, indlogget Codex CLI eller Claude Code CLI. Arbejdsprocessen kontakter din MealPlanner-server over hjemmenettet og modtager kun opgaver, når du starter en generering. Den bruger CLI’ens eksisterende login. En åben Dot-chat eller et browserlogin alene giver ikke denne forbindelse.

Indstil `MEALPLANNER_URL` til din servers adresse og `MEALPLANNER_TOKEN_FILE` til en lokal fil, som kun din bruger kan læse, med MealPlanners administratornøgle på én linje. Alternativt kan agentmiljøet stille nøglen til rådighed som `MEALPLANNER_TOKEN`. Eksempel i PowerShell fra projektets rod:

```powershell
$env:MEALPLANNER_URL = "http://192.168.1.50:5080"
$env:MEALPLANNER_TOKEN_FILE = "C:\Private\mealplanner-token.txt"
python agents/worker.py codex
```

Bruger du Claude, kør `python agents/worker.py claude`. Lad processen køre, mens du vil bruge den lokale agent. I MealPlanner vælger du **Lokal Codex eller Claude → Generér uge**. Agenten får syv datoer, dine vægtninger og husstandens grænser. Serveren kontrollerer opskrifterne og gemmer dem sammen med planen. Hvis en generering fejler, kan du forsøge igen. Med **Lokal agent, ellers API-nøgle** bruges den konfigurerede API-udbyder, hvis der ikke er en aktiv lokal forbindelse, når genereringen starter.

## Generér med en API-nøgle

Kør én af disse kommandoer i MealPlanner-containeren og indtast model-ID og udbyderens API-nøgle. Nøglen indtastes skjult.

```sh
mealplanner ai openai
mealplanner ai anthropic
```

Vælg **Nye opskrifter med API-nøgle** i panelet. Ved separat API-hosting kan du sætte `OpenAI__ApiKey` og `OpenAI__TextModel` eller `Anthropic__ApiKey` og `Anthropic__TextModel` i serverens miljø og genstarte API’et. Claude har prioritet for tekst, hvis begge udbydere har en tekstmodel og nøgle. Kør `mealplanner ai off` for at slå tekstgenerering fra i containeren. **Opskriftsbibliotek** kan altid bruges uden en udbyder.

## Brug MealPlanner fra en agentchat

Tilføj en lokal MCP-server med stdio i din MCP-klient. Brug `uv` som kommando og `run --script /absolut/sti/til/agents/server.py` som argumenter. På Windows kan stien eksempelvis være `C:\MealPlanner\agents\server.py`. Sæt `MEALPLANNER_URL` og `MEALPLANNER_TOKEN_FILE` i MCP-serverens miljø. Hvis du har installeret Python-pakken `mcp>=1.12,<2` i et virtuelt miljø, kan du også bruge miljøets Python som kommando med scriptets fulde sti som eneste argument.

I Codex, Claude eller en anden MCP-klient kan du nu bede agenten om eksempelvis “Find vores opskrifter med kylling” eller “Lav og udgiv syv aftensmåltider fra lørdag med mine gemte procenter”. Værktøjerne søger i husstandens opskriftsbibliotek, læser ingredienser og trin, henter ugens krav og gemmer komplette opskrifter og ugeplan samlet. En læsenøgle er tilstrækkelig til søgning og læsning. Udgivelse og agentopgaver kræver administratornøglen.
