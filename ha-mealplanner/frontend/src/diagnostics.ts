import {LitElement, css, html, nothing} from "lit";
import {diagnosticsName} from "./elements";
import {version} from "../../../custom_components/mealplanner/manifest.json";

interface TimelineEvent {at:string; code:string; count?:number|null}
export interface Run {id:string; week:string; action:string; source:string; photos:boolean; started:string; status:string;
  requestedCodex?:{model?:string|null;effort?:string|null};
  events:TimelineEvent[]; lastHeartbeat?:string; finished?:string; reason?:string; httpStatus?:number}
interface Report {apiVersion:string; now:string; started:string; runs:Run[];
  agent:{containerRelease?:string;online:boolean;containerOnline:boolean;busy:boolean;pickedUp:boolean;lastContainerSeen?:string}}
type Request = (action:string,body?:unknown)=>Promise<unknown>;

const labels:Record<string,[string,string]> = {
  probe:["Forbindelsestest","Connection test"],test:["Ugeprøve","Week test"],generate:["Ny uge","New week"],week:["Erstat uge","Replace week"],day:["Erstat dag","Replace day"],
  ok:["Gennemført","Completed"],running:["I gang","In progress"],failed:["Fejlet","Failed"],interrupted:["Afbrudt","Interrupted"],
  container:["Codex i containeren","Container Codex"],provider_source:["Gemt AI-forbindelse","Saved AI connection"],
  local:["Lokal agent","Local agent"],auto:["Automatisk valg","Automatic selection"],
  photos:["Finder opskrifter med billeder","Finding illustrated recipes"],foodhero:["Tjekker Food Hero","Checking Food Hero"],
  mummum:["Tjekker Mummum","Checking Mummum"],makebetterfood:["Tjekker Make Better Food","Checking Make Better Food"],photos_ready:["Brugbare opskrifter med fotos","Usable illustrated recipes"],
  candidates_checked:["Kandidater undersøgt hos kilden","Candidates checked at this source"],candidates_total:["Brugbare kandidater i alt","Usable candidates so far"],
  cli_quota:["CLI meldte opbrugt kvote","CLI reported exhausted quota"],cli_login:["CLI afviste login","CLI reported an authentication error"],
  cli_rate_limit:["Udbyderen begrænsede antallet af kald","Provider rate limit reached"],
  cli_model:["Codex afviste modellen eller den valgte grundighed. Prøv Automatisk under AI-forbindelse.","Codex rejected the model or effort. Try Automatic under AI connection."],
  cli_network:["Codex mistede forbindelsen til udbyderen. Prøv igen om lidt.","Codex lost its connection to the provider. Try again shortly."],
  agent_lost:["Agenten stoppede med at sende livstegn. Tjek tjenesten mealplanner-codex.","The worker stopped sending heartbeats. Check the mealplanner-codex service."],
  worker_update:["Opdatér containeragenten for at bruge modelvalg.","Update the container worker to enable model selection."],
  wait_container:["Venter på containerens Codex","Waiting for container Codex"],wait_local:["Venter på en lokal agent","Waiting for a local agent"],
  container_picked_up:["Codex i containeren hentede opgaven","Container Codex picked up the job"],local_picked_up:["En lokal agent hentede opgaven","Local agent picked up the job"],
  reply:["Agenten afleverede et svar","Agent returned a result"],provider:["Kontakter den gemte AI-udbyder","Contacting the saved provider"],
  validate:["Kontrollerer opskrifterne","Validating recipes"],duplicate_retry:["Dublet fundet · forsøger igen","Duplicate found · retrying"],
  store:["Skriver retter til databasen","Writing recipes to the database"],publish:["Udgiver madplanen","Publishing the plan"],
  verify_images:["Læser gemte billeder","Reading saved images"],rolled_back:["Prøvedata rullet tilbage","Test data rolled back"],
  photos_missing:["For få brugbare opskrifter med billeder","Too few usable illustrated recipes"],
  household_limit:["Husstandens grænser overskredet · dag","Household limits exceeded · day"],agent_busy:["Agenten er optaget","Agent is busy"],
  no_pickup:["Ingen agent hentede opgaven","No agent picked up the job"],timeout:["Tidsgrænsen blev nået","Time limit reached"],
  agent_failed:["Agenten kunne ikke levere en opskrift","Agent could not deliver a recipe"],cli_exit:["Codex- eller Claude-processen sluttede med en fejl","Codex or Claude exited with an error"],
  cli_io:["Agenten kunne ikke læse eller skrive resultatet","Worker could not read or write the result"],invalid_json:["CLI-svaret havde forkert format","CLI returned an invalid result"],
  delivery:["API’et afviste agentens aflevering","API rejected the worker’s result"],conflict:["Konflikt med den gemte plan eller en opskrift","Conflict with a saved plan or recipe"],
  household_exclusions:["Ingen passende ret fundet med husstandens fravalg","No suitable recipe matched the household exclusions"],
  requirement_retry:["Retten opfyldte ikke dine krav. Prøver igen…","Dinner did not meet your requirements. Retrying…"],
  dinner_requirement:["Ingen ny ret opfyldte dine krav. Dagen er uændret.","No new dinner met your requirements. The day is unchanged."],
  invalid_recipe:["En opskrift opfyldte ikke kravene","A recipe failed validation"],invalid_reply:["Ufuldstændigt svar fra modellen","Incomplete model response"],
  provider_unavailable:["Udbyderen svarede ikke som forventet","Provider unavailable"],unexpected:["Intern API-fejl","Internal API error"],
  provider_config:["Udfyld model og forbindelse under AI-forbindelse","Set up the model and provider under AI connection"],
  provider_auth:["AI-udbyderen afviste adgangen. Kontrollér API-nøglen.","AI provider denied access. Check the API key."],
  provider_limit:["AI-udbyderens forbrugs- eller kaldgrænse blev nået","AI provider usage or rate limit reached"],
  provider_timeout:["AI-udbyderen nåede ikke at svare","The AI provider timed out"],
  provider_rejected:["AI-udbyderen afviste anmodningen","The AI provider rejected the request"],
  cancelled:["Anmodningen blev afbrudt","Request cancelled"],restart:["API’et genstartede under opgaven","API restarted during this job"]
};

export function stageLabel(code:string, language:string) {
  const pair=labels[code];
  return pair ? pair[language.startsWith("en") ? 1 : 0] : code;
}

class MealDiagnostics extends LitElement {
  static properties = {language:{},week:{},request:{attribute:false},report:{state:true},selected:{state:true},error:{state:true},
    submitting:{state:true},photos:{state:true},note:{state:true}};
  language="da"; week=""; request!:Request;
  private report?:Report; private selected=""; private error=""; private note=""; private photos=true; private submitting=false;
  private timer?:number; private fetching=false;
  private tr(da:string,en:string) {return this.language.startsWith("en") ? en : da;}
  private label(code:string){const pair=labels[code];return pair?this.tr(...pair):code;}
  private stamp(value?:string) {return value?new Date(value).toLocaleString(this.language,{month:"short",day:"numeric",hour:"2-digit",minute:"2-digit",second:"2-digit"}):"—";}
  private elapsed(a:string,b:string) {return Math.max(0,Math.round((Date.parse(b)-Date.parse(a))/1000))+" s";}
  connectedCallback(){super.connectedCallback();void this.updateComplete.then(()=>this.refresh());
    this.timer=window.setInterval(()=>{if(!document.hidden)void this.refresh();},4000);}
  disconnectedCallback(){window.clearInterval(this.timer);super.disconnectedCallback();}
  private async refresh(){
    if(this.fetching||!this.isConnected||!this.request)return;
    this.fetching=true;
    try {
      const report=await this.request("diagnostics") as Report;
      if(!Array.isArray(report?.runs)||!report.agent)throw Error(this.tr("Opdatér containerens API med mealplanner update.","Update the container API with mealplanner update."));
      this.report=report;this.error="";
    } catch(e){this.error=e instanceof Error?e.message:String(e);}
    finally{this.fetching=false;}
  }
  private async start(){
    if(this.submitting||this.report?.runs.some(r=>r.action==="test"&&r.status==="running"))return;
    this.submitting=true;this.note="";
    try {
      const result=await this.request("diagnostic-week",{withPhotos:this.photos,language:this.language}) as {id:string};
      this.selected=result.id;this.note=this.tr("Ugeprøven er startet.","Week test started.");await this.refresh();
    } catch(e){this.note=e instanceof Error?e.message:String(e);}
    finally{this.submitting=false;}
  }
  private download(run?:Run){
    if(!this.report)return;
    const {runs,...snapshot}=this.report;
    const data={integrationVersion:version,...snapshot,runs:run?[run]:[]};
    const url=URL.createObjectURL(new Blob([JSON.stringify(data,null,2)],{type:"application/json"}));
    const a=document.createElement("a");a.href=url;a.download="mealplanner-diagnose-"+(run?.id||"status")+".json";a.click();
    window.setTimeout(()=>URL.revokeObjectURL(url),2000);
  }
  private advice(r:Run){
    const last=r.events[r.events.length-1]?.code;
    if(last==="cli_login")return this.tr("Kontrollér Codex-login med mealplanner codex setup i containeren.","Check the Codex login with mealplanner codex setup in the container.");
    if(last==="cli_quota"||last==="cli_rate_limit")return this.tr("Tjek forbrugsgrænsen hos din AI-udbyder, før du prøver igen.","Check your AI provider’s usage limits before retrying.");
    if(r.reason==="photos_missing")return this.tr("Prøv samme ugeprøve uden billeder for at isolere fejlen til billedkilderne.","Repeat the test without photos to isolate the image sources.");
    if(r.reason==="no_pickup")return this.tr("Se seneste kontakt ovenfor. Hvis kontakten er stoppet, tjek tjenesten mealplanner-codex i containeren.","Check the last contact above. If it has stopped, check the mealplanner-codex service in the container.");
    if(r.reason==="timeout")return this.tr("Sammenhold seneste livstegn med tidspunktet for fejlen. Prøv forbindelsestesten med én opskrift.","Compare the last heartbeat with the failure time. Try the single-recipe connection test.");
    if(r.reason==="agent_busy")return this.tr("Vent på den igangværende opgave, og prøv igen.","Wait for the current job to finish and try again.");
    return "";
  }
  protected render(){
    const d=this.report;
    const r=d?.runs.find(x=>x.id===this.selected)??d?.runs[0];
    const active=d?.runs.some(x=>x.status==="running");
    return html`<section aria-label=${this.tr("Fejlsøgning","Diagnostics")}><h3>${this.tr("Fejlsøgning","Diagnostics")}</h3>
      ${this.error?html`<p role="alert">${this.error} ${d?this.tr("Viser senest hentede status.","Showing the last received status."):""}</p>`:nothing}
      ${d?html`<dl><dt>${this.tr("Containerens Codex","Container Codex")}</dt><dd>${d.agent.containerOnline?this.tr("Tilsluttet","Connected"):this.tr("Ingen nylig kontakt","No recent contact")}</dd>
        <dt>${this.tr("Seneste kontakt fra containeren","Last container contact")}</dt><dd>${this.stamp(d.agent.lastContainerSeen)}</dd>
        <dt>${this.tr("Agentkø","Agent queue")}</dt><dd>${d.agent.busy?(d.agent.pickedUp?this.tr("Opgave hentet","Job picked up"):this.tr("Venter på afhentning","Waiting for pickup")):this.tr("Ledig","Idle")}</dd>
        <dt>API / HACS / ${this.tr("agent","worker")}</dt><dd>${d.apiVersion} / ${version} / ${d.agent.containerRelease||"—"}</dd><dt>${this.tr("API startet","API started")}</dt><dd>${this.stamp(d.started)}</dd>
        <dt>${this.tr("Status hentet","Status received")}</dt><dd>${this.stamp(d.now)}</dd></dl>`:nothing}
      <button @click=${()=>this.refresh()}>${this.tr("Hent status nu","Refresh status")}</button>
      ${d?html`<h4>${this.tr("Prøv en hel uge med Codex","Test a full week with Codex")}</h4>
        <p><strong>${this.week}</strong> · ${this.tr("Containerens Codex laver syv retter med dine husstandsindstillinger. Det bruger din Codex-kvote. Prøvens databaseændringer rulles tilbage.","Container Codex generates seven dinners using your household settings and Codex quota. Test database changes are rolled back.")}</p>
        <label><input type="checkbox" .checked=${this.photos} @change=${(e:Event)=>this.photos=(e.target as HTMLInputElement).checked}> ${this.tr("Med opskriftskilder og billeder","Include recipe sources and photos")}</label>
        <button class="primary" ?disabled=${!!active||this.submitting||!!this.error} @click=${()=>this.start()}>${this.tr("Start ugeprøve","Start week test")}</button>
        ${this.note?html`<p role="status">${this.note}</p>`:nothing}
        <h4>${this.tr("Seneste ugeopgaver","Recent week jobs")}</h4>
        ${r?html`<select aria-label=${this.tr("Vælg opgave","Select job")} @change=${(e:Event)=>this.selected=(e.target as HTMLSelectElement).value}>
        ${d.runs.map(x=>html`<option value=${x.id} ?selected=${x.id===r.id}>${this.stamp(x.started)} · ${this.label(x.action)} · ${this.label(x.status)}</option>`)}</select>
        <p><strong>${this.label(r.status)}</strong> · ${r.week} · ${this.label(r.source==="provider"?"provider_source":r.source)} · ${r.photos?this.tr("Med billeder","With photos"):this.tr("Uden billeder","Without photos")} · ${this.elapsed(r.started,r.finished||d.now)}</p>
        ${r.requestedCodex?html`<p>${this.tr("Valgt Codex-model","Requested Codex model")} · ${r.requestedCodex.model||this.tr("Automatisk","Automatic")}
          · ${this.tr("Grundighed","Reasoning effort")} · ${r.requestedCodex.effort||this.tr("Automatisk","Automatic")}</p>`:nothing}
        <ol>${r.events.map(e=>html`<li><time>+${this.elapsed(r.started,e.at)}</time> ${this.label(e.code)} ${e.count??""}</li>`)}</ol>
        ${r.lastHeartbeat?html`<p>${this.tr("Seneste livstegn for opgaven","Last job heartbeat")} · ${this.stamp(r.lastHeartbeat)}</p>`:nothing}
        ${r.reason?html`<p class="failure"><strong>${this.label(r.reason)}</strong> ${r.httpStatus?"(HTTP "+r.httpStatus+")":""}<br>${this.advice(r)}</p>`:nothing}`:
        html`<p>${this.tr("Der er endnu ingen registrerede ugeopgaver.","No week jobs have been recorded yet.")}</p>`}
        <button @click=${()=>this.download(r)}>${this.tr("Hent diagnoserapport","Download diagnostic report")}</button>`:nothing}
    </section>`;
  }
  static styles=css`
    :host{display:block;color:var(--primary-text-color);font:inherit}section{border-top:1px solid var(--divider-color,#8886);margin-top:14px}
    dl{display:grid;grid-template-columns:repeat(2,minmax(0,1fr));gap:7px 12px}dt,time{color:var(--secondary-text-color)}dd{margin:0}
    p{line-height:1.45}h4{margin:1.2em 0 .4em}label{display:block;margin:10px 0}input{width:1.1em;height:1.1em;vertical-align:middle}
    button,select{font:inherit;color:inherit;background:var(--card-background-color);border:1px solid var(--divider-color,#8888);padding:8px 12px;border-radius:8px;min-height:42px;max-width:100%}
    button{cursor:pointer}button:disabled{opacity:.55;cursor:default}.primary{background:var(--accent);color:var(--on-accent)}ol{padding-left:22px}
    li{padding:3px 0}time{font-variant-numeric:tabular-nums;margin-right:6px}.failure,[role=alert]{color:var(--error-color)}
  `;
}
if(!customElements.get(diagnosticsName))customElements.define(diagnosticsName,MealDiagnostics);
