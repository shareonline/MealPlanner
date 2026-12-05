import {html, nothing} from "lit";
import type {TemplateResult} from "lit";
import {prettyDate} from "./model";
import {version} from "../../../custom_components/mealplanner/manifest.json";

export type Translate = (danish:string, english:string) => string;
export interface Connection {
  provider:string; version:string; model:string; imageModel:string; scheduledAi:boolean; endpoint:string; hasKey:boolean; environmentConfigured:boolean; workerOnline:boolean
}
export interface Member {id:string; name:string; role?:string; hasToken?:boolean}
export interface Membership {users:Member[]; grants:Member[]}
export interface Household {
  version:string; timeZoneId:string; weekStartsOn:string; preferences:string; preferredIngredients:string[];
  scheduleEnabled:boolean; days:number; servings:number; weekdayMinutes:number; weekendMinutes:number; minCalories:number;
  maxCalories:number; minProtein:number; maxProtein:number; ryeBreadDays:number;
}

function formValues(event:SubmitEvent) {
  event.preventDefault();
  return Object.fromEntries(new FormData(event.currentTarget as HTMLFormElement)) as Record<string,string>;
}

export function aiForm(c:Connection, provider:string, tr:Translate, change:(value:string)=>void, save:(body:unknown)=>void, pair:(name:string)=>void, test:()=>void, codexTest:TemplateResult) {
  const same = c.provider === provider;
  return html`<section><h3>${tr("AI-forbindelse","AI connection")}</h3>
    <form class="detail-form" @submit=${(e:SubmitEvent) => {
      const fields = formValues(e);
      save({version:c.version, provider, model:fields.model || "", endpoint:fields.endpoint || "",
        apiKey:fields.key || null, clearKey:fields.clear === "on",imageModel:fields.imageModel || "",scheduledAi:fields.scheduledAi==="on"});
    }}>
    <label>${tr("Udbyder","Provider")}<select @change=${(e:Event)=>change((e.target as HTMLSelectElement).value)}>
      ${[["environment",tr("Serverens opsætning","Server configuration")],["openai","OpenAI"],["anthropic","Anthropic (Claude)"],
        ["local",tr("Lokal AI-server (OpenAI-kompatibel)","Local AI server (OpenAI compatible)")]].map(([v,n])=>
        html`<option value=${v} ?selected=${provider===v}>${n}</option>`)}</select></label>
    ${provider === "environment" ? html`<p>${c.environmentConfigured ? tr("Serveren har en udbydernøgle.","A provider key is configured on the server.") :
        tr("Vælg en udbyder ovenfor for at tilføje en API-nøgle eller en lokal model.","Choose a provider above to add an API key or local model.")}</p>` : html`
      ${provider === "local" ? html`<label>${tr("Serveradresse inkl. /v1","Server URL including /v1")}<input type="url" name="endpoint" required
        placeholder="http://ollama:11434/v1" .value=${same ? c.endpoint : ""}></label>` : nothing}
      <label>Model<input name="model" required maxlength="200" .value=${same ? c.model : ""}></label>
      ${provider!=="anthropic"?html`<label>${tr("Billedmodel (valgfri)","Image model (optional)")}<input name="imageModel" maxlength="200" .value=${same ? c.imageModel||"" : ""}></label>`:nothing}
      <label>API-${tr("nøgle","key")}<input type="password" autocomplete="new-password" name="key" maxlength="8192"
        placeholder=${same && c.hasKey ? tr("Gemt · lad feltet stå tomt for at beholde nøglen","Saved · leave blank to keep the key") : ""}
        ?required=${provider !== "local" && !(same && c.hasKey)}></label>
      ${provider==="local" && same && c.hasKey ? html`<label><input type="checkbox" name="clear">${tr("Fjern gemt nøgle","Remove saved key")}</label>` : nothing}`}
    <label><input type="checkbox" name="scheduledAi" .checked=${c.scheduledAi}>${tr("Brug AI til automatisk planlægning","Use AI for scheduled plans")}</label>
    <button>${tr("Gem AI-forbindelse","Save AI connection")}</button>
    <button type="button" @click=${test}>${tr("Test den gemte forbindelse","Test saved connection")}</button></form>
    <h3>${tr("Lokal Codex- eller Claude-agent","Local Codex or Claude agent")}</h3>
    <p>${c.workerOnline ? tr("Agenten er tilsluttet.","The agent is online.") : tr("Ingen agent har meldt sig de seneste 20 sekunder.","No agent has connected in the last 20 seconds.")}</p>
    ${codexTest}
    <p>${tr("Vil du køre Codex i MealPlanner-containeren? Åbn containerens terminal og kør","To run Codex in the MealPlanner container, open its terminal and run")} <code>mealplanner codex setup</code>. ${tr("Vælg derefter Lokal Codex eller Claude som opskriftskilde. Du kan også starte agenten på din egen computer med vejledningen nedenfor.","Then select local Codex or Claude as your recipe source. To run the worker on your own computer, follow the instructions below.")}</p>
    <form class="member-form" @submit=${(e:SubmitEvent)=>pair(formValues(e).name)}><label>${tr("Agentens navn","Worker name")}
      <input name="name" required maxlength="120" placeholder="Køkken-PC"></label><button>${tr("Opret agentnøgle","Create worker key")}</button></form>
    <a target="_blank" rel="noopener" href=${`https://github.com/shareonline/MealPlanner/blob/v${version}/agents/README.md`}>${tr("Åbn agentvejledningen","Open worker instructions")}</a></section>`;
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
  return html`<section><h3>${tr("Husstand","Household")}</h3><form class="detail-form" @submit=${(e:SubmitEvent)=>{
    const f = formValues(e);
    save({...f, ...Object.fromEntries(numbers.map(([k])=>[k, Number(f[k])])), version:s.version,
      preferredIngredients:f.preferredIngredients.split(",").map(i=>i.trim()).filter(Boolean),scheduleEnabled:f.scheduleEnabled==="on"});
  }}>
    <label>${tr("Tidszone","Time zone")}<input name="timeZoneId" required .value=${s.timeZoneId}></label>
    <label>${tr("Ugens første dag","First day of week")}<select name="weekStartsOn">${weekdays.map((day,i)=>
      html`<option value=${day} ?selected=${s.weekStartsOn===day}>${prettyDate("2026-12-"+String(7+i).padStart(2,"0"),locale,{weekday:"long"})}</option>`)}</select></label>
    ${numbers.map(([key,da,en,min,max])=>html`<label>${tr(da,en)}<input name=${key} type="number" step="1" required min=${min} max=${max} .value=${String(s[key])}></label>`)}
    <label>${tr("Madønsker","Dietary preferences")}<textarea name="preferences" maxlength="2000" .value=${s.preferences}></textarea></label>
    <label>${tr("Foretrukne ingredienser (adskilt med komma)","Preferred ingredients (comma-separated)")}<input name="preferredIngredients" .value=${s.preferredIngredients.join(", ")}></label>
    <label><input name="scheduleEnabled" type="checkbox" .checked=${s.scheduleEnabled}>${tr("Opret automatisk et ugeudkast","Automatically create a weekly draft")}</label>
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

