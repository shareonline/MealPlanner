import {html, nothing} from "lit";
import type {TemplateResult} from "lit";
import {prettyDate} from "./model";
import {sourceEditor, type RecipeSourceEditor} from "./source-editor";
import {version} from "../../../custom_components/mealplanner/manifest.json";

export type Translate = (danish:string, english:string) => string;
export interface PlanningAi {source:"provider"|"local"|null;target:"codex"|"worker"|"openai"|"anthropic"|"local"|null;canSelectRecipes:boolean}
export function aiName(target:PlanningAi["target"],tr:Translate){
  switch(target){
    case "codex":return tr("Codex på serveren","Server Codex");
    case "worker":return tr("Tilsluttet agent","Connected worker");
    case "anthropic":return "Claude";
    case "openai":return "OpenAI";
    case "local":return tr("Lokal AI-server","Local AI server");
    default:return tr("Ingen AI tilsluttet","No AI connected");
  }
}
export interface Connection {
  planningAi?:PlanningAi;
  codex?:{model:string|null;effort:string|null};
  provider:string; version:string; model:string; imageModel:string; scheduledAi:boolean; endpoint:string; hasKey:boolean; serverTarget?:string; containerOnline:boolean; containerBusy?:boolean; workerOnline:boolean
}
export interface Member {id:string; name:string; role?:string; hasToken?:boolean}
export interface Membership {users:Member[]; grants:Member[]}
export interface Household {
  version:string; timeZoneId:string; weekStartsOn:string; preferences:string; preferredIngredients:string[];
  avoidedIngredients?:string[]; lessOftenIngredients?:string[]; avoidedRecipes?:string[];
  sameSourcePhotosOnly?:boolean;
  recipeSources?:string[]; disabledRecipeSources?:string[]; builtInRecipeSources?:string[];
  scheduleEnabled:boolean; days:number; servings:number; weekdayMinutes:number; weekendMinutes:number; minCalories:number;
  maxCalories:number; minProtein:number; maxProtein:number; ryeBreadDays:number;
}

function formValues(event:SubmitEvent) {
  event.preventDefault();
  return Object.fromEntries(new FormData(event.currentTarget as HTMLFormElement)) as Record<string,string>;
}

interface ConnectionActions {
  change:(value:string)=>void; save:(body:unknown)=>void; pair:(name:string)=>void;
  edit:()=>void; test:(containerOnly:boolean)=>void; busy:boolean; dirty:boolean;
  testing:"saved"|"container"|undefined; feedback:TemplateResult;
}

export function aiForm(c:Connection, provider:string, tr:Translate, actions:ConnectionActions) {
  const same = c.provider === provider;
  const server = provider === "environment";
  const codex=server && c.serverTarget==="codex" ? c.codex : undefined;
  const efforts=[["",tr("Automatisk","Automatic")],["low",tr("Lav","Low")],["medium",tr("Mellem","Medium")],["high",tr("Høj","High")]];
  return html`<section class="ai-settings"><h3>${tr("AI-forbindelse","AI connection")}</h3>
    ${c.planningAi?html`<p class="ai-summary"><ha-icon icon="mdi:robot-outline" aria-hidden="true"></ha-icon>
      <strong>${aiName(c.planningAi.target,tr)}</strong><small>${c.planningAi.source?
        tr("Brug AI-knappen ved ugen eller dagen. Biblioteket er standard.","Use the AI button for a week or day. The library is the default."):
        tr("Vælg en udbyder, eller forbind en agent til serveren.","Choose a provider or connect a worker to the server.")}</small></p>`:nothing}
    <details ?open=${!c.planningAi?.source}><summary>${tr("Opsæt eller skift AI-udbyder","Set up or change AI provider")}</summary>
    <form @input=${actions.edit} @change=${actions.edit} @submit=${(e:SubmitEvent) => {
      const fields = formValues(e);
      actions.save({version:c.version, provider, model:fields.model || "", endpoint:fields.endpoint || "",
        codex:codex?{model:fields.codexModel||null,effort:fields.codexEffort||null}:undefined,
        apiKey:fields.key || null, clearKey:fields.clear === "on",imageModel:fields.imageModel || "",scheduledAi:fields.scheduledAi==="on"});
    }}>
    <fieldset class="detail-form" ?disabled=${actions.busy}>
    <label>${tr("Udbyder","Provider")}<select @change=${(e:Event)=>actions.change((e.target as HTMLSelectElement).value)}>
      ${[["environment",tr("Brug serverens AI automatisk","Use server AI automatically")],["openai","OpenAI"],["anthropic","Anthropic (Claude)"],
        ["local",tr("Lokal AI-server (OpenAI-kompatibel)","Local AI server (OpenAI compatible)")]].map(([v,n])=>
        html`<option value=${v} ?selected=${provider===v}>${n}</option>`)}</select></label>
    ${server ? html`<div class="server-status">${c.serverTarget === "codex" ? html`<strong>${tr("Codex i containeren","Codex in the container")}</strong>
        <span>${c.containerOnline && c.containerBusy ? tr("Tilsluttet · arbejder på en opgave","Connected · working on a request") : c.containerOnline ? tr("Agenten er online. Test forbindelsen for at kontrollere login og model.","Worker online. Test the connection to check the login and model.") : tr("Offline · tjek tjenesten mealplanner-codex i containeren","Offline · check the mealplanner-codex service in the container")}</span>` :
        c.serverTarget === "none" ? html`<span>${tr("Forbind Codex ved at køre","Connect Codex by running")} <code>mealplanner codex setup</code> ${tr("i containeren, eller vælg en udbyder ovenfor.","in the container, or choose a provider above.")}</span>` :
        c.serverTarget ? html`<strong>${c.serverTarget === "anthropic" ? "Anthropic (Claude)" : "OpenAI"}</strong><span>${tr("Bruger serverens model og API-nøgle.","Using the server’s model and API key.")}</span>` :
        tr("Opdatér containeren med mealplanner update for at se serverens forbindelse.","Run mealplanner update in the container to see its connection.")}</div>` : html`
      ${provider === "local" ? html`<label>${tr("Serveradresse inkl. /v1","Server URL including /v1")}<input type="url" name="endpoint" required
        placeholder="http://ollama:11434/v1" .value=${same ? c.endpoint : ""}></label>` : nothing}
      <label>Model<input name="model" required maxlength="200" .value=${same ? c.model : ""}></label>
      ${provider!=="anthropic"?html`<label>${tr("Billedmodel (valgfri)","Image model (optional)")}<input name="imageModel" maxlength="200" .value=${same ? c.imageModel||"" : ""}></label>`:nothing}
      <label>API-${tr("nøgle","key")}<input type="password" autocomplete="new-password" name="key" maxlength="8192"
        placeholder=${same && c.hasKey ? tr("Gemt · lad feltet stå tomt for at beholde nøglen","Saved · leave blank to keep the key") : ""}
        ?required=${provider !== "local" && !(same && c.hasKey)}></label>
      ${provider==="local" && same && c.hasKey ? html`<label><input type="checkbox" name="clear">${tr("Fjern gemt nøgle","Remove saved key")}</label>` : nothing}`}
    ${codex?html`<details class="codex-options">
      <summary>${tr("Avanceret · model og forbrug","Advanced · model and usage")}</summary>
      <label>${tr("Codex-model","Codex model")}<select name="codexModel">
        ${[["",tr("Automatisk · Codex vælger","Automatic · Codex default")],
          ["gpt-6-luna",tr("GPT-6 Luna · lavt forbrug","GPT-6 Luna · economical")],
          ["gpt-6.2-sol",tr("GPT-6.2 Sol · balanceret","GPT-6.2 Sol · balanced")],
          ["gpt-6.3-astra",tr("GPT-6.3 Astra · komplekse opgaver","GPT-6.3 Astra · complex tasks")]].map(([id,label])=>
            html`<option value=${id} ?selected=${id===(codex.model??"")}>${label}</option>`)}
      </select></label>
      <label>${tr("Grundighed","Reasoning effort")}<select name="codexEffort">
        ${efforts.map(([id,label])=>html`<option value=${id} ?selected=${id===(codex.effort??"")}>${label}</option>`)}
      </select></label>
      <small>${tr("Lav grundighed kan spare tid og forbrug. Gem og test, om din konto har adgang til modellen.",
        "Low effort can save time and usage. Save and test whether your account has access to the model.")}</small>
      <small>${tr("Regneeksempel med 10.000 inputtokens uden cache og 2.000 outputtokens ved standardhastighed. Luna bruger 0,05 kredit, Sol 1 og Astra 4. Din kvote afhænger af abonnementet.",
        "Example with 10,000 uncached input tokens and 2,000 output tokens at standard speed. Luna uses 0.05 credits, Sol 1 and Astra 4. Included usage depends on your plan.")}
        <a href="https://learn.chatgpt.com/docs/pricing#token-rates" target="_blank" rel="noopener">${tr("Satser pr. 13. dec. 2026","Rates as of Dec 13, 2026")}</a></small>
      <small>${tr("Et fast valg holder opgaverne hos Codex ved forbindelsesfejl. Vælg Automatisk i begge felter for at tillade serverens øvrige udbydere.",
        "Choosing a model or effort keeps requests on Codex if it disconnects. Set both to Automatic to allow other server providers.")}</small>
    </details>`:nothing}
    <label class="check-row"><input type="checkbox" name="scheduledAi" .checked=${c.scheduledAi}><span>${tr("Lad AI vælge retter ved automatisk planlægning","Let AI choose dishes for scheduled plans")}<small>${tr("Tidsplanen kan slås til under Husstand.","Enable the schedule under Household.")}</small></span></label>
    <button class="primary" ?disabled=${!actions.dirty}>${tr("Gem AI-forbindelse","Save AI connection")}</button>
    ${actions.dirty ? html`<small>${tr("Gem ændringerne for at teste dem.","Save your changes to test them.")}</small>` : nothing}</fieldset></form></details>
    <button type="button" ?disabled=${actions.busy || actions.dirty || (c.planningAi?!c.planningAi.source:(server && (!c.serverTarget || c.serverTarget==="none")))} @click=${()=>actions.test(false)}>${actions.testing==="saved" ? tr("Tester forbindelsen…","Testing connection…") : tr("Test den gemte forbindelse","Test saved connection")}</button>
    ${actions.feedback}
    <details class="agent-options"><summary>${tr("Agentopsætning og nøgler","Agent setup and keys")}</summary>
    <p>${c.workerOnline ? tr("MealPlanner har kontakt med en lokal agent.","A local agent has checked in.") : tr("MealPlanner venter på kontakt fra en lokal agent.","Waiting for a local agent to check in.")}</p>
    <p>${tr("Opsæt Codex i containeren med","Set up container Codex with")} <code>mealplanner codex setup</code>.</p>
    ${!server || c.serverTarget!=="codex" ? html`<button type="button" ?disabled=${actions.busy} @click=${()=>actions.test(true)}>${tr("Test Codex i containeren","Test Codex in the container")}</button>` : nothing}
    <p>${tr("Opret en agentnøgle, hvis du vil forbinde Codex eller Claude på en anden computer.","Create a worker key to connect Codex or Claude on another computer.")}</p>
    <form class="member-form" @submit=${(e:SubmitEvent)=>actions.pair(formValues(e).name)}><label>${tr("Agentens navn","Worker name")}
      <input name="name" required maxlength="120" placeholder="Køkken-PC"></label><button ?disabled=${actions.busy}>${tr("Opret agentnøgle","Create worker key")}</button></form>
    <a target="_blank" rel="noopener" href=${`https://github.com/shareonline/MealPlanner/blob/v${version}/agents/README.md`}>${tr("Åbn agentvejledningen","Open worker instructions")}</a></details></section>`;
}

export function householdForm(s:Household, tr:Translate, locale:string, save:(body:unknown)=>void) {
  const numbers = [
    ["servings","Antal portioner","Servings",1,1000],["days","Dage i en automatisk plan","Days per scheduled plan",1,31],
    ["weekdayMinutes","Minutter på hverdage","Weekday minutes",1,10080],["weekendMinutes","Minutter i weekenden","Weekend minutes",1,10080],
    ["minCalories","Minimum kcal pr. portion","Minimum kcal per serving",0,100000],["maxCalories","Maksimum kcal pr. portion","Maximum kcal per serving",0,100000],
    ["minProtein","Minimum gram protein","Minimum protein grams",0,100000],["maxProtein","Maksimum gram protein","Maximum protein grams",0,100000],
    ["ryeBreadDays","Rugbrødsdage om ugen","Rye bread days per week",0,7]
  ] as const;
  const weekdays = ["Monday","Tuesday","Wednesday","Thursday","Friday","Saturday","Sunday"];
  const lists = [
    ["avoidedIngredients",tr("Undgå ingredienser","Avoid ingredients")],
    ["lessOftenIngredients",tr("Brug ingredienser sjældnere","Use ingredients less often")],
    ["avoidedRecipes",tr("Undgå opskrifter","Avoid recipes")]
  ] as const;
  return html`<section><h3>${tr("Husstand","Household")}</h3><form class="detail-form" @submit=${(e:SubmitEvent)=>{
    const f = formValues(e);
    const sources = (e.currentTarget as HTMLFormElement).querySelector<RecipeSourceEditor>("[data-source-editor]");
    save({...f, ...sources?.selection, ...Object.fromEntries(numbers.map(([k])=>[k, Number(f[k])])), version:s.version,
      sameSourcePhotosOnly:f.sameSourcePhotosOnly==="on",
      ...Object.fromEntries(lists.filter(([key])=>key in f).map(([key])=>[key,f[key].split("\n").map(i=>i.trim()).filter(Boolean)])),
      preferredIngredients:f.preferredIngredients.split(",").map(i=>i.trim()).filter(Boolean),scheduleEnabled:f.scheduleEnabled==="on"});
  }}>
    <label>${tr("Tidszone","Time zone")}<input name="timeZoneId" required .value=${s.timeZoneId}></label>
    <label>${tr("Ugens første dag","First day of week")}<select name="weekStartsOn">${weekdays.map((day,i)=>
      html`<option value=${day} ?selected=${s.weekStartsOn===day}>${prettyDate("2026-12-"+String(7+i).padStart(2,"0"),locale,{weekday:"long"})}</option>`)}</select></label>
    ${numbers.map(([key,da,en,min,max])=>html`<label>${tr(da,en)}<input name=${key} type="number" step="1" required min=${min} max=${max} .value=${String(s[key])}></label>`)}
    ${s.recipeSources ? sourceEditor(s,tr) : nothing}
    <label class="ai-preferences">${tr("Faste ønsker til AI","Household instructions for AI")}<textarea name="preferences" rows="3" maxlength="2000"
      placeholder=${tr("Fx simple hverdagsretter med få ingredienser.","For example, simple weekday dinners with few ingredients.")} .value=${s.preferences}></textarea>
      <small>${tr("Bruges, når AI søger, foreslår eller opdaterer opskrifter.","Used when AI searches for, suggests or updates recipes.")}</small></label>
    <label>${tr("Foretrukne ingredienser (adskilt med komma)","Preferred ingredients (comma-separated)")}<input name="preferredIngredients" .value=${s.preferredIngredients.join(", ")}></label>
    ${s.avoidedRecipes ? html`<fieldset class="suggestion-lists"><legend>${tr("Fravalg","Suggestion exclusions")}</legend>
      <p>${tr("Skriv ét navn pr. linje. Fjern en linje for at få forslag med navnet igen.","Enter one name per line. Remove a line to allow suggestions with that name again.")}</p>
      ${lists.map(([key,title])=>html`<label>${title}<textarea name=${key} rows="3" .value=${(s[key] ?? []).join("\n")}></textarea></label>`)}
    </fieldset>` : nothing}
    <label><input name="scheduleEnabled" type="checkbox" .checked=${s.scheduleEnabled}>${tr("Opret automatisk et ugeudkast","Automatically create a weekly draft")}</label>
    ${s.sameSourcePhotosOnly!==undefined ? html`<label class="photo-policy"><input type="checkbox" name="sameSourcePhotosOnly" .checked=${s.sameSourcePhotosOnly}>
      <span>${tr("Brug kun billeder fra opskriftens kilde","Only use photos from the recipe source")}
      <small>${tr("Når feltet er tomt, kan MealPlanner hente et skarpere foto af samme ret hos en anden opskriftskilde.","When unchecked, MealPlanner can fetch a higher-resolution photo of the same dish from another recipe source.")}</small></span></label>` : nothing}
    <button>${tr("Gem husstand","Save household")}</button></form></section>`;
}

export function usersForm(data:Membership, tr:Translate, save:(member:Member)=>void, revoke:(member:Member)=>void, issue:(member:Member)=>void) {
  const users = new Map(data.users.map(u=>[u.id,u]));
  for (const grant of data.grants) users.set(grant.id,grant);
  return html`<section><h3>${tr("Brugeradgang","User access")}</h3>
    <p>${tr("Læsere ser madplanen. Planlæggere kan ændre måltider. Redaktører kan også redigere opskrifter og husstandens indstillinger. Home Assistant-administratorer styrer AI og adgang.","Readers can view the calendar. Planners can change meals. Editors can also edit recipes and household settings. Home Assistant administrators control AI and access.")}</p>
    ${users.size ? [...users.values()].map(u=>html`<form class="member-form" @submit=${(e:SubmitEvent)=>save({...u,role:formValues(e).role})}>
      <label>${u.name}<select name="role">${[["Reader",tr("Læser","Reader")],["Planner",tr("Planlægger","Planner")],["Editor",tr("Redaktør","Editor")],["Worker",tr("Agent","Worker")]].map(([v,n])=>
        html`<option value=${v} ?selected=${(u.role || "Reader")===v}>${n}</option>`)}</select></label><button>${tr("Gem rolle","Save role")}</button>
      ${u.role ? html`<button type="button" @click=${()=>issue(u)}>${tr("Ny personlig API-nøgle","New personal API key")}</button>
        <button type="button" @click=${()=>revoke(u)}>${tr("Fjern tildeling","Revoke grant")}</button>` : nothing}</form>`)
      : html`<p>${tr("Der er ingen almindelige Home Assistant-brugere endnu.","There are no regular Home Assistant users yet.")}</p>`}
    <form class="member-form" @submit=${(e:SubmitEvent)=>{const f=formValues(e); const bytes=crypto.getRandomValues(new Uint8Array(16));
      save({id:Array.from(bytes,b=>b.toString(16).padStart(2,"0")).join(""),name:f.name,role:"Reader"});}}>
      <label>${tr("Ny bruger kun til API’et","New API-only user")}<input name="name" required maxlength="120"></label><button>${tr("Opret bruger","Create user")}</button></form></section>`;
}

