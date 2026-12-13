# Brug din agent med MealPlanner

Opdatér først API-containeren med `mealplanner update`. Installér derefter integrationen i Home Assistant og genstart Home Assistant. Brug administratornøglen fra `mealplanner key show admin` til integrationen. Åbn **MealPlanner → AI-forbindelse** for at vælge udbyder eller oprette en nøgle til en lokal agent. Under **Brugeradgang** kan du give andre lov til at planlægge.

## Kør Codex i MealPlanner-containeren

Kør `mealplanner` som root i containeren og vælg **9) Opsæt Codex-agent i containeren**. Du kan også køre `mealplanner codex setup` direkte. Guiden installerer Codex CLI. Åbn linket på din telefon eller computer og godkend enhedskoden med din ChatGPT-konto. Indsæt agentnøglen fra Home Assistant, eller tryk Enter for at lade guiden oprette en. Ved gentagen opsætning genbruges gyldigt login og gemt agentnøgle.

Åbn **AI-forbindelse** og vælg **Serverens opsætning**. Når Codex er installeret i containeren, viser panelet **Codex i containeren** og dens status. Tryk **Test den gemte forbindelse** for at få en prøveopskrift. Fold rettens navn ud for at se ingredienser og trin. Med **Brug forbindelsen til madplanen** vælges **Gemt AI-forbindelse** som opskriftskilde. Agenten starter sammen med containeren.

### Vælg model og styr forbruget

Åbn **AI-forbindelse → Opsæt eller skift AI-udbyder**. Vælg **Brug serverens AI automatisk**. Når serveren viser Codex, kan du åbne **Avanceret · model og forbrug**. Prøv GPT-6 Luna til enkle retter, GPT-6.2 Sol til almindelige madplaner eller GPT-6.3 Astra til mange samtidige krav. Lav grundighed kan reducere tidsforbrug og tokenforbrug. [Se OpenAIs modeloversigt](https://learn.chatgpt.com/docs/models) og [aktuelle kreditsatser](https://learn.chatgpt.com/docs/pricing#token-rates). Modeladgang og inkluderet forbrug afhænger af din konto.

Tryk på **Gem AI-forbindelse** og derefter **Test den gemte forbindelse**. Valget gælder husstandens Codex-opgaver i containeren, herunder ugeplaner, enkeltretter og opskriftsforslag. Hvis du vælger en bestemt model eller grundighed, skifter den automatiske serverforbindelse ikke til en anden udbyder, hvis Codex går offline. Sæt begge felter til **Automatisk** for at gendanne standardadfærden.

**Fejlsøgning** viser seneste kontakt, valgte modelindstillinger og fejltrin. En online agent kan stadig have udløbet login eller opbrugt kvote. Ved en afvist model kan du prøve **Automatisk** og teste igen. Ved loginfejl kan du køre `mealplanner codex setup`. Ved manglende livstegn skal du tjekke `systemctl status mealplanner-codex --no-pager` i containeren. En opgave uden livstegn i 45 sekunder frigiver køen på den opdaterede agent. Mistede HTTP-svar ved afhentning og aflevering kan gentages uden at generere retten igen.

## Kør Codex eller Claude på din egen computer

Hent og udpak [mealplanner-agents.zip](https://github.com/shareonline/MealPlanner/releases/latest/download/mealplanner-agents.zip) på computeren, hvor du bruger Codex eller Claude. Behold filerne i mappen `agents` sammen. Du skal bruge Python 3.11 eller nyere og en lokalt installeret, indlogget Codex CLI eller Claude Code CLI. Agenten kontakter din MealPlanner-server over hjemmenettet og modtager opgaver for én eller syv dage. Den bruger CLI’ens eksisterende login.

Vælg **AI-forbindelse → Agentopsætning og nøgler → Opret agentnøgle**. Indstil `MEALPLANNER_URL` til den viste adresse og `MEALPLANNER_TOKEN_FILE` til en lokal fil, som kun din bruger kan læse, med agentnøglen på én linje. Alternativt kan agentmiljøet stille nøglen til rådighed som `MEALPLANNER_TOKEN`. Kør fra den udpakkede mappe i PowerShell.

```powershell
$env:MEALPLANNER_URL = "http://192.168.1.50:5080"
$env:MEALPLANNER_TOKEN_FILE = "C:\Private\mealplanner-token.txt"
python agents/worker.py codex
```

Bruger du Claude, kør `python agents/worker.py claude`. Lad processen køre, mens du vil bruge den lokale agent. I MealPlanner vælger du **Lokal Codex eller Claude → Generér uge**. Agenten får syv datoer, dine vægtninger og husstandens grænser. Serveren kontrollerer opskrifterne og gemmer dem sammen med planen. Hvis en generering fejler, kan du forsøge igen. Med **Lokal agent, ellers gemt AI-forbindelse** bruges den konfigurerede API-udbyder, hvis der ikke er en aktiv lokal forbindelse, når genereringen starter.

## Generér med en API-nøgle

Vælg **OpenAI** eller **Anthropic** under **AI-forbindelse** i Home Assistant, udfyld modelnavn og API-nøgle, og vælg **Gem AI-forbindelse**. **Test den gemte forbindelse** sender en kort forespørgsel til modellen. Brug **Lokal AI-server** til en OpenAI-kompatibel model på dit eget netværk. Angiv baseadressen, typisk med `/v1`, set fra MealPlanner-containeren.

Hvis du vælger **Serverens opsætning**, kan du også konfigurere udbyderen i containeren.

```sh
mealplanner ai openai
mealplanner ai anthropic
```

Vælg **Gemt AI-forbindelse** i panelet. Ved separat API-hosting kan du sætte `OpenAI__ApiKey` og `OpenAI__TextModel` eller `Anthropic__ApiKey` og `Anthropic__TextModel` i serverens miljø og genstarte API’et. Med **Serverens opsætning** bruges containerens installerede Codex-agent først. På en server uden containeragent bruges Claude, hvis både Claude og OpenAI er konfigureret. Kør `mealplanner ai off` for at slå tekstgenerering fra i containeren. **Opskriftsbibliotek** kan altid bruges uden en udbyder.

## Brug MealPlanner fra en agentchat

Tilføj en lokal MCP-server med stdio i din MCP-klient. Brug `uv` som kommando og `run --script /absolut/sti/til/agents/server.py` som argumenter. På Windows kan stien eksempelvis være `C:\MealPlanner\agents\server.py`. Sæt `MEALPLANNER_URL` og `MEALPLANNER_TOKEN_FILE` i MCP-serverens miljø. Hvis du har installeret Python-pakken `mcp>=1.12,<2` i et virtuelt miljø, kan du også bruge miljøets Python som kommando med scriptets fulde sti som eneste argument.

I Codex, Claude eller en anden MCP-klient kan du nu bede agenten om eksempelvis “Find vores opskrifter med kylling” eller “Lav og udgiv syv aftensmåltider fra lørdag med mine gemte procenter”. Værktøjerne søger i husstandens opskriftsbibliotek, læser ingredienser og trin, henter ugens krav og gemmer komplette opskrifter og ugeplan samlet. En læsenøgle er tilstrækkelig til søgning og læsning. En personlig nøgle med rollen Planlægger eller Redaktør kan udgive en uge. Brug en separat agentnøgle til worker-processen.
