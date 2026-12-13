import {stageLabel, type Run} from "./diagnostics";
import {keyed} from "lit/directives/keyed.js";
import {LitElement, css, html, nothing} from "lit";
import {html as staticHtml} from "lit/static-html.js";
import {calendarTag, diagnosticsTag, workspaceName} from "./elements";
import {guard} from "lit/directives/guard.js";
import type {PropertyValues} from "lit";
import {addDays, isoWeek, planningWeek, label, number, prettyDate, words} from "./model";
import {aiForm, aiName, householdForm, usersForm} from "./kitchen-forms";
import type {Connection, Household, Member, Membership, PlanningAi} from "./kitchen-forms";
import {managementView} from "./management";
import {RecipeMarkControls, recipeMarkStyles} from "./recipe-marks";
import type {Hass, Meal, RecipeSource, Week} from "./model";
import {photoCredit} from "./photo";

interface Ingredient {name:string; quantity:number|null; unit:string}
interface FoundRecipe {id:string; name:string; revision:number}
interface LibraryRecipe extends RecipeSource {name:string; servings:number; ingredients:Ingredient[]; steps:string[]}
interface TestRecipe {name:string; baseServings:number; ingredients:Ingredient[]; steps:string[]}
type Section = "settings" | "ingredients" | "search" | "connection" | "household" | "members" | "manage";
interface PendingJob {id:string; start:string}
class RequestError extends Error {
  constructor(message:string, readonly status:number, code?:string) {super(message,{cause:code});}
}

function jobId() {
  // getRandomValues is also available on local HTTP Home Assistant installations.
  const bytes=crypto.getRandomValues(new Uint8Array(16));
  bytes[6]=(bytes[6]&15)|64;
  bytes[8]=(bytes[8]&63)|128;
  const hex=Array.from(bytes,b=>b.toString(16).padStart(2,"0")).join("");
  return [hex.slice(0,8),hex.slice(8,12),hex.slice(12,16),hex.slice(16,20),hex.slice(20)].join("-");
}

function slot(m:Meal) {
  return {date:m.date,type:m.type,id:m.id,revision:m.revision,servings:m.servings,leftoverFrom:m.leftover_from};
}

class MealPlannerWorkspace extends LitElement {
  private marks=new RecipeMarkControls(this);
  static properties = {hass:{attribute:false}, entity:{attribute:false}, heading:{attribute:false},
    diagnosticsOpen:{state:true},selectedStart:{state:true}, selectedWeek:{state:true}, pickingWeek:{state:true}, section:{state:true}, busy:{state:true},
    message:{state:true}, error:{state:true}, items:{state:true}, weights:{state:true}, planningAi:{state:true}, aiStatusFailed:{state:true},
    rights:{state:true}, day:{state:true}, dayRequirement:{state:true}, copyChoice:{state:true}, copyDate:{state:true}, provider:{state:true}, connectionDirty:{state:true}};
  hass!: Hass;
  entity!: string;
  heading?: string;
  private selectedStart?: string;
  private selectedWeek?: Week;
  private pickingWeek = false;
  private section?: Section;
  private busy = false;
  private message = "";
  private error = false;
  private items?: Ingredient[];
  private weights?: number[];
  private version = "";
  private planningAi?:PlanningAi;
  private aiStatusFailed=false;
  private aiContext="";
  private aiRequest=0;
  private aiChecked=0;
  private generating = false;
  private trackingKey = "";
  private diagnosticsOpen = false;
  private needsKey = false;
  private photoFallback?: (library:boolean)=>void;
  private term = "";
  private results?: FoundRecipe[];
  private recipe?: LibraryRecipe;
  private run = 0;
  private rights = {plan:false,edit:false};
  private permissionsFor = "";
  private day?:string;
  private dayRequirement="";
  private lastSearch?:{date:string;requirement?:string;instructions?:string};
  private copyChoice?:{meal:Meal;weeks:Week[]};
  private copyDate="";
  private connection?:Connection;
  private statusTimer?: number;
  private refreshingStatus = false;
  private connectionDirty = false;
  private testing?: "saved"|"container";
  private testRecipe?: TestRecipe;
  private household?:Household;
  private membership?:Membership;
  private personalKey = "";
  private workerUrl = "";
  private provider = "";
  private tr = (da:string,en:string) => this.hass.language === "en" ? en : da;

  static styles = [recipeMarkStyles,css`
    :host {display:block;container-type:inline-size;color:var(--primary-text-color);font:inherit}
    * {box-sizing:border-box}
    :host {--accent:light-dark(#405d32,#c5dfb1);--on-accent:light-dark(#fff,#203019);
      --paper:var(--card-background-color,Canvas);--line:var(--divider-color,#8886);color-scheme:light}
    :host([dark]) {color-scheme:dark}
    nav,.actions,form,section {display:flex;flex-wrap:wrap;align-items:center;gap:8px}
    nav {display:inline-flex;max-width:100%;gap:2px;margin:0 0 12px;padding:3px;border-radius:12px;background:var(--paper);border:1px solid var(--line)}
    nav button {border:0;border-radius:8px;min-height:42px;padding-inline:9px}
    nav button[aria-expanded] {background:color-mix(in srgb,var(--accent) 12%,var(--paper));font-weight:600}
    .week-picker {padding:0 4px 12px}
    button,select,input {font:inherit;color:var(--primary-text-color);background:var(--card-background-color,#fff);
      border:1px solid var(--divider-color,#aaa);border-radius:8px;padding:8px 12px;min-height:42px}
    button,select {cursor:pointer} button:disabled {opacity:.55;cursor:default}
    button.primary {background:var(--accent);color:var(--on-accent);border-color:transparent;font-weight:650}
    .tools button[aria-pressed=true] {background:color-mix(in srgb,var(--accent) 15%,var(--paper));color:var(--accent)}
    button:hover:not(:disabled) {border-color:var(--accent)}
    .controls {margin:0 0 12px;padding:12px;border:1px solid var(--line);border-radius:var(--ha-card-border-radius,16px);background:var(--paper)}
    .generate {padding:2px 2px 12px;margin-bottom:8px;border-bottom:1px solid var(--line)}
    .renew-title {margin:0 0 8px;font-size:1rem}.renew-options {display:grid;grid-template-columns:repeat(auto-fit,minmax(min(100%,200px),1fr));gap:8px}
    .renew-options button {display:flex;gap:10px;align-items:center;text-align:start;padding:9px 12px;min-height:52px;line-height:1.3}
    .renew-options strong,.renew-options small {display:block}.renew-options small {font-size:.8rem;font-weight:400;margin-top:3px}
    .renew-options button:not(.primary) ha-icon,.ai-summary ha-icon {color:var(--accent)}
    .renew-note {grid-column:1/-1;min-width:0}
    .renew-note summary {cursor:pointer;padding:7px 0;color:var(--secondary-text-color);font-size:.9rem}
    .renew-note textarea {display:block;width:100%;box-sizing:border-box;resize:vertical;font:inherit;color:inherit;background:var(--paper);border:1px solid var(--line);border-radius:8px;padding:10px}
    .ai-summary small {display:block;color:var(--secondary-text-color)}.ai-summary ha-icon {margin-inline-end:6px}
    .day-renew {width:min(420px,94vw);max-height:92dvh;overflow-wrap:anywhere}
    .day-renew h3 {margin:0}.day-renew .renew-options {grid-template-columns:minmax(0,1fr)}
    .day-renew header {display:flex;align-items:center;justify-content:space-between;gap:8px}
    .day-renew header button {width:auto;border-color:transparent;color:var(--accent)}
    .day-renew .recipe-mark {width:auto;font-size:.85rem;padding:5px 8px}
    .day-renew .recipe-mark small {display:none}
    .day-renew .day-move label {min-width:0}
    .day-rule {display:grid;gap:8px;min-width:0;border-top:1px solid var(--line);margin-top:8px;padding-top:14px}
    .day-rule label {font-weight:600}.day-rule input {width:100%;min-width:0;font-weight:400}
    .day-rule small {color:var(--secondary-text-color);line-height:1.4}
    .day-rule .proteins {display:flex;flex-wrap:wrap;gap:6px}
    .day-rule .proteins button {width:auto;min-height:36px;font-size:.86rem;border-radius:20px;padding:6px 10px}
    .day-rule .proteins button[aria-pressed=true] {color:var(--on-accent);background:var(--accent);border-color:transparent}
    .day-renew .day-move {border-top:1px solid var(--line);margin-top:16px;padding-top:12px}
    .tools {display:flex;flex-wrap:wrap;gap:4px}
    .tools button {flex:1 1 auto;padding:6px;border-color:transparent;display:flex;align-items:center;justify-content:center;gap:5px;font-size:.9em}
    ha-icon {--mdc-icon-size:18px}
    .search-form label {flex:1;min-width:8em}
    input[type=search] {width:100%}
    .settings-form {display:grid;grid-template-columns:repeat(auto-fit,minmax(78px,1fr));gap:10px}
    .settings-form label input {width:100%}
    .total {grid-column:1/-1;color:var(--secondary-text-color)}
    .settings-form button {grid-column:1/-1}
    .detail-form,.member-form {display:grid;grid-template-columns:repeat(auto-fit,minmax(min(100%,190px),1fr));align-items:end;gap:12px}
    .detail-form input:not([type=checkbox]),.detail-form textarea,.member-form input,.member-form select {width:100%;max-width:100%}
    .detail-form textarea {font:inherit;color:inherit;background:var(--paper);min-height:64px}
    .detail-form p,.detail-form button {grid-column:1/-1}
    .suggestion-lists {grid-column:1/-1;min-width:0;display:grid;gap:8px}
    [data-source-editor],.ai-preferences {grid-column:1/-1;min-width:0}
    .source-list {min-width:0;display:grid;gap:10px;border:1px solid var(--divider-color);border-radius:12px;padding:14px}
    .source-list ol {margin:0;padding:0;list-style:none}
    .source-list li {display:flex;align-items:center;gap:6px;border-bottom:1px solid var(--divider-color);padding:4px 0}
    .source-list li label {display:flex;align-items:center;gap:8px;flex:1;min-width:0;overflow-wrap:anywhere}
    .source-list li button {min-width:40px;padding:6px}
    .source-list small,.ai-preferences small {color:var(--secondary-text-color);line-height:1.5}
    .photo-policy {display:flex;align-items:flex-start;gap:10px;grid-column:1/-1}
    .photo-policy input {width:20px;min-height:20px;flex-shrink:0}
    .photo-policy small {display:block;color:var(--secondary-text-color);line-height:1.5}
    .ai-settings fieldset {border:0;padding:0;margin:0;width:100%;min-width:0}
    .ai-settings .detail-form {grid-template-columns:repeat(auto-fit,minmax(min(100%,230px),1fr))}
    .ai-settings .detail-form select {width:100%}
    .ai-settings .codex-options {grid-column:1/-1;min-width:0;margin:0}
    .codex-options label,.codex-options small {min-width:0;margin-top:10px}
    .codex-options small {display:block;line-height:1.45}
    .server-status {display:grid;gap:3px;align-self:center}
    .server-status span,.ai-settings small {color:var(--secondary-text-color)}
    .ai-settings .check-row,.ai-settings label:has(input[type=checkbox]) {display:flex;align-items:center;gap:10px;grid-column:1/-1;min-height:44px}
    .ai-settings input[type=checkbox] {width:18px;height:18px;min-height:0;padding:0;margin:0;accent-color:var(--primary-color)}
    .ai-settings .check-row small {display:block;margin-top:3px}
    .ai-settings .actions,.ai-settings small {grid-column:1/-1}
    .ai-settings details {margin:12px 0;padding:10px 0;border-top:1px solid var(--line);overflow-wrap:anywhere}
    .ai-settings summary {cursor:pointer;font-weight:600;padding:6px 0}
    .member-form {border-top:1px solid var(--line);padding-block:12px}
    dialog {color:inherit;background:var(--paper);border:1px solid var(--line);border-radius:16px;max-width:min(420px,90vw);padding:20px}
    dialog::backdrop {background:#0008} dialog form {display:grid} dialog button,dialog select {width:100%}
    .tools {row-gap:8px} .secret {overflow-wrap:anywhere;user-select:all}
    .results button {width:100%;text-align:start}
    ol li {display:list-item;padding-inline-start:4px}
    a {color:var(--accent)}
    .workspace {display:grid;grid-template-columns:minmax(0,1fr);align-items:start}
    .workspace>* {min-width:0}
    @container (max-width:560px) {
      .tools {display:grid;grid-template-columns:repeat(auto-fit,minmax(100px,1fr))}
      .tools button {min-height:44px;justify-content:start;text-align:start}
    }
    @container (min-width:1160px) {
      .workspace.overview {grid-template-columns:clamp(250px,17%,330px) minmax(0,1fr);gap:clamp(18px,2cqi,38px)}
      .overview .renew-options,.overview .tools {display:grid;grid-template-columns:minmax(0,1fr)}
      .overview .controls {padding:16px}.overview .tools button {justify-content:start;padding-inline:12px}
      .overview .generate {padding-bottom:16px}.overview nav {width:100%;justify-content:space-between}
    }
    .actions {gap:10px} select {max-width:100%} section {display:block;margin-top:14px}
    p {margin:10px 0} label {display:grid;gap:4px} form {align-items:end} input {width:5em;box-sizing:border-box}
    ul {padding:0;list-style:none} li {display:flex;justify-content:space-between;gap:12px;padding:8px 0;border-bottom:1px solid var(--divider-color)}
    [role=alert] {color:var(--error-color)} :focus-visible {outline:2px solid var(--primary-color);outline-offset:2px}
  `];

  private get week() { return this.hass?.states[this.entity]?.attributes as Week | undefined; }
  private get start() { return this.selectedStart ?? this.week?.start_date ?? ""; }
  private get t() { return words(this.hass.language); }

  connectedCallback() {
    super.connectedCallback();
    this.requestUpdate();
    this.statusTimer = window.setInterval(() => {
      if(!document.hidden && this.aiContext && Date.now()-this.aiChecked>=30000)void this.refreshPlanningAi();
      void this.refreshAgentStatus();
    }, 10000);
  }

  disconnectedCallback() {
    window.clearInterval(this.statusTimer);
    this.aiContext="";this.aiRequest++;
    this.run++;
    this.busy=false; this.generating=false; this.trackingKey="";
    super.disconnectedCallback();
  }

  private async refreshAgentStatus() {
    const current = this.connection;
    if (this.refreshingStatus || document.hidden || !this.hass?.user?.is_admin || this.section !== "connection" || !current) return;
    this.refreshingStatus = true;
    try {
      const status = await this.api<Connection>("connection");
      if (this.connection === current && this.section === "connection" && this.isConnected) {
        this.connection = {...current, planningAi:status.planningAi, containerOnline:status.containerOnline, containerBusy:status.containerBusy,
          workerOnline:status.workerOnline, serverTarget:status.serverTarget};
        this.requestUpdate();
      }
    } catch { /* The next status poll retries independently of any open form. */ }
    finally { this.refreshingStatus = false; }
  }

  private async refreshPlanningAi(){
    const request=++this.aiRequest;
    this.aiStatusFailed=false;
    this.aiChecked=Date.now();
    try{
      const status=await this.api<PlanningAi>("planning-ai");
      if(request!==this.aiRequest)return;
      if(!status || ![null,"local","provider"].includes(status.source))throw new Error();
      this.planningAi=status;
    }catch{if(request===this.aiRequest){this.planningAi=undefined;this.aiStatusFailed=true;}}
  }

  protected willUpdate(changed: PropertyValues) {
    this.toggleAttribute("dark", !!this.hass?.themes?.darkMode);
    const old = changed.get("hass") as Hass | undefined;
    if (changed.has("entity") || (old && (old.states[this.entity]?.attributes.start_date !== this.week?.start_date ||
        old.user?.id!==this.hass.user?.id || old.user?.is_admin!==this.hass.user?.is_admin))) {
      this.run++; this.trackingKey="";
      this.testing = undefined; this.testRecipe = undefined; this.generating = false;
      this.selectedStart = undefined; this.selectedWeek = undefined; this.pickingWeek = false;
      this.day = undefined; this.lastSearch=undefined; this.section = undefined; this.message = ""; this.busy = false;
      this.copyChoice = undefined;this.connection=undefined;this.personalKey="";this.diagnosticsOpen=false;
    }
    if (this.start && !this.hass.user?.is_admin) {
      const key = this.entity + this.start + (this.hass.user?.id || "");
      if (key !== this.permissionsFor) {
        this.permissionsFor = key;
        this.rights = {plan:false,edit:false};
        void this.api<typeof this.rights>("permissions").then(result => {
          if (this.permissionsFor === key) this.rights = result;
        }).catch(()=>{});
      }
    } else this.permissionsFor = "";
    const key=this.start && (this.hass.user?.is_admin || this.rights.plan)?this.entity+"|"+(this.hass.user?.id||"admin"):"";
    if(key!==this.aiContext){
      this.aiContext=key;this.aiRequest++;this.planningAi=undefined;this.aiStatusFailed=false;
      if(key)void this.refreshPlanningAi();
    }
  }

  private async api<T>(action: string, body?: unknown, params:Record<string,string> = {}): Promise<T> {
    const query = new URLSearchParams({start:this.start, ...params});
    const path = "/api/mealplanner/" + encodeURIComponent(this.entity) + "/week/" + action + "?" + query;
    const options:RequestInit = body === undefined ? {} : {
      method:"POST", headers:{"Content-Type":"application/json"}, body:JSON.stringify(body)};
    if (action.startsWith("job-")) options.signal=AbortSignal.timeout(20000);
    const response = await this.hass.fetchWithAuth(path, options);
    const data = await response.json().catch(() => ({}));
    if (!response.ok) {
      this.needsKey = data.code === "manage_key";
      if (data.code === "codex_offline" && this.connection) this.connection = {...this.connection,containerOnline:false};
      const code=data.code;
      const message=code?.startsWith("cli_") || code==="worker_update" ? stageLabel(code,this.hass.language) :
        code ? label(this.t,code) : data.message || this.t.unreachable;
      throw new RequestError(message,response.status,code);
    }
    return data as T;
  }

  private async perform(task:(id:number)=>Promise<void>) {
    if (this.busy) return;
    const id = ++this.run;
    this.busy = true; this.error = false; this.needsKey = false; this.message = ""; this.photoFallback = undefined;
    this.lastSearch=undefined;
    try { await task(id); }
    catch (e) { if (id === this.run) {this.error = true; this.message = e instanceof Error ? e.message : this.t.unreachable;} }
    finally { if (id === this.run) {this.busy = false; this.generating = false;} }
  }
  private async loadCalendar() {
    const week = await this.api<Week>("calendar");
    return {...week, meals:week.meals.map(meal=>({...meal,week_start:week.start_date}))};
  }
  private selectWeek(start:string) {
    if (this.busy) return;
    this.selectedStart = start===this.week?.start_date ? undefined : start;
    this.section = undefined; this.day = undefined; this.lastSearch=undefined; this.personalKey = ""; this.message = ""; this.selectedWeek = undefined;
    this.pickingWeek = false;
    if (this.selectedStart) void this.perform(async id => {
      const week = await this.loadCalendar();
      if (id === this.run) this.selectedWeek = week;
    });
  }
  private navigation() {
    if (!this.start) return nothing;
    const {week,year}=isoWeek(this.start);
    const tr=this.tr;
    return html`<nav aria-label=${tr("Ugevalg","Week navigation")}>
      <button aria-label=${tr("Forrige uge","Previous week")} title=${tr("Forrige uge","Previous week")}
        ?disabled=${this.busy || this.start<"0001-01-08"} @click=${()=>this.selectWeek(addDays(this.start,-7))}>◀</button>
      <button aria-expanded=${this.pickingWeek} title=${tr("Vælg ugenummer og år","Choose week number and year")} ?disabled=${this.busy}
        @click=${()=>{this.pickingWeek=!this.pickingWeek;}}>${this.t.weekly} ${week} · ${year} ▾</button>
      <button aria-label=${this.t.next} title=${this.t.next} ?disabled=${this.busy || this.start>"9999-12-18"}
        @click=${()=>this.selectWeek(addDays(this.start,7))}>▶</button>
      <button ?disabled=${this.busy || !this.selectedStart} @click=${()=>this.selectWeek(this.week!.start_date)}>${this.t.current}</button>
    </nav>
    ${this.pickingWeek ? html`<form class="week-picker" @submit=${(e:SubmitEvent)=>{
      e.preventDefault();
      const form=e.currentTarget as HTMLFormElement;
      const w=form.elements.namedItem("week") as HTMLInputElement;
      const y=form.elements.namedItem("year") as HTMLInputElement;
      const start=planningWeek(y.valueAsNumber,w.valueAsNumber,this.week!.start_date);
      if (start) this.selectWeek(start);
      else {w.setCustomValidity(tr("Vælg en uge, der findes i det valgte år.","Choose a week that exists in the selected year."));w.reportValidity();}
    }} @input=${(e:Event)=>{((e.currentTarget as HTMLFormElement).elements.namedItem("week") as HTMLInputElement).setCustomValidity("");}}>
      <label>${tr("Ugenummer","Week number")}<input name="week" type="number" min="1" max="53" required .value=${String(week)}></label>
      <label>${tr("År","Year")}<input name="year" type="number" min="1" max="9999" required .value=${String(year)}></label>
      <button class="primary">${tr("Gå til uge","Go to week")}</button></form>`:nothing}`;
  }
  private open(section:Section) {
    if (this.section === section) { this.section = undefined; this.message = ""; return; }
    this.section = section; this.items = undefined; this.weights = undefined; this.personalKey = "";
    this.household = undefined; this.connection = undefined; this.membership = undefined;
    this.testRecipe = undefined;
    this.connectionDirty = false;
    if (section === "search" || section === "manage") {this.message = ""; return;}
    void this.perform(async id => {
      if (section === "settings") {
        const data = await this.api<{weights:number[];version:string}>("weights");
        if (id === this.run) {this.weights = data.weights; this.version = data.version;}
      } else if (section === "household") {
        const data = await this.api<Household>(section); if (id === this.run) this.household = data;
      } else if (section === "connection") {
        const data = await this.api<Connection>(section); if (id === this.run) {this.connection=data; this.provider=data.provider;this.applyConnectionStatus(data);}
      } else if (section === "members") {
        const data = await this.api<Membership>(section); if (id === this.run) this.membership=data;
      } else {
        const items = await this.api<Ingredient[]>("ingredients");
        if (id === this.run) this.items = items;
      }
    });
  }
  private generate(source:string, instructions?:string) {
    const data = this.selectedStart ? this.selectedWeek : this.week;
    if (data?.meals?.length) {
      const origin=source==="library"?this.tr("biblioteket","the library"):aiName(this.planningAi?.target??null,this.tr);
      if (!window.confirm(this.tr(`Erstat ugens aftensmåltider med retter fra ${origin}?`,`Replace this week’s dinners with dishes from ${origin}?`))) return false;
      this.editWeek("week",undefined,source,instructions);
      return true;
    }
    this.generating = true;
    this.section = undefined;
    this.submitPlan("generate", {source,language:this.hass.language,expected:[],instructions});
    return true;
  }
  private get jobKey() {
    return "mealplanner-job-"+this.entity+"-"+(this.hass?.user?.id || "");
  }
  protected updated() {
    if (!this.isConnected || !this.hass?.user || !this.start || this.trackingKey===this.jobKey) return;
    this.trackingKey=this.jobKey;
    let pending:PendingJob|null=null;
    try {pending=JSON.parse(localStorage.getItem(this.jobKey) || "null");} catch {return;}
    if (!pending || !/^[0-9a-f-]{36}$/i.test(pending.id) || !/^\d{4}-\d{2}-\d{2}$/.test(pending.start)) return;
    this.selectedStart=pending.start===this.week?.start_date ? undefined : pending.start;
    this.submitPlan("generate",{},pending);
  }

  private async followJob(job:PendingJob, body:Record<string,unknown>|undefined, run:number) {
    const key=this.jobKey;
    const clear=()=>{
      if (localStorage.getItem(key)===JSON.stringify(job)) localStorage.removeItem(key);
    };
    const same=()=>this.isConnected && this.run===run && this.jobKey===key;
    const params={start:job.start,id:job.id};
    let delay=0, report:Run|undefined, submit=!!body, acknowledged=false, retried=false;
    const started=Date.now();
    while (same()) {
      if (delay) await new Promise(resolve=>window.setTimeout(resolve,delay));
      if (!same()) return;
      try {
        const action=submit ? "job-start" : "job-status";
        submit=false;
        report=await this.api<Run>(action,action==="job-start" ? body : undefined,params);
        acknowledged=true;
      } catch (e) {
        if (!same()) return;
        if (e instanceof RequestError && e.status<500 && e.status!==429 && e.status!==408
            && (e.status!==404 || e.cause==="update_api" || (!acknowledged && body))) {
          if (e.cause==="job_gone" && body && !acknowledged && !retried && Date.now()-started<60000) {
            retried=true; submit=true; continue;
          }
          clear();
          if (e.status===404) throw Error(this.t.update_api);
          throw e;
        }
        this.message=this.tr("Kontakten er afbrudt. Henter status igen for samme opgave…","Connection interrupted. Checking the same job again…");
        delay=Math.min(10000,Math.max(1500,delay*2));
        continue;
      }
      if (!same()) return;
      if (report?.id!==job.id || !["running","ok","failed","interrupted"].includes(report.status)) {
        clear();
        throw Error(this.t.update_api);
      }
      const last=report.events.at(-1);
      if (report.status==="running") {
        const stage=last ? stageLabel(last.code,this.hass.language) : this.t.planning;
        this.message=stage+" · "+Math.max(0,Math.floor((Date.now()-Date.parse(report.started))/1000))+" s";
        delay=2000;
        continue;
      }
      clear();
      if (report.status==="ok") return;
      if (report.reason==="photos_missing") throw Error(this.t.photo_source,{cause:"photo_source"});
      const cause=last && (["cli_login","cli_quota","cli_io","cli_exit","cli_rate_limit","cli_model","cli_network","agent_lost","worker_update","invalid_json","invalid_recipe","delivery","household_limit"].includes(last.code)) ? last : undefined;
      const reason=stageLabel(cause?.code || report.reason || "unexpected",this.hass.language);
      throw Error(reason+(cause?.count ? " "+cause.count : "")+" · "+job.id.slice(0,8));
    }
  }
  private editWeek(action:"swap"|"day"|"week", target?:string, source="library", instructions?:string, requirement?:string) {
    const data = this.selectedStart ? this.selectedWeek : this.week;
    if (!data) return;
    const date = this.day;
    const expected = data.meals.map(slot);
    this.day = undefined; this.section = undefined;
    this.submitPlan("edit", {action,date,target,expected,source,language:this.hass.language,instructions,requirement});
  }
  private submitPlan(route:"edit"|"generate", body:Record<string,unknown>, resume?:PendingJob) {
    const start=this.start;
    void this.perform(async id => {
      this.lastSearch=body.action==="day" && typeof body.date==="string" ?
        {date:body.date,instructions:body.instructions as string|undefined,requirement:body.requirement as string|undefined}:undefined;
      const background=!!resume || (body.source!=="library" && (route==="generate" || body.action==="day" || body.action==="week"));
      try {
        if (background) {
          if (!resume && localStorage.getItem(this.jobKey)) {
            this.trackingKey="";
            throw Error(this.t.active_job);
          }
          const job=resume ?? {id:jobId(),start};
          localStorage.setItem(this.jobKey,JSON.stringify(job));
          this.generating=true;
          await this.followJob(job,resume ? undefined : {...body,action:body.action || "generate"},id);
        } else await this.api(route,body,{start});
      }
      catch (e) {
        if (!resume && id===this.run && e instanceof Error && e.cause==="photo_source" && body.source!=="library" && body.withPhotos!==false) {
          this.photoFallback=library=>{
            if (start===this.start) this.submitPlan(route,{...body,source:library?"library":body.source,instructions:library?undefined:body.instructions,withPhotos:false});
          };
        }
        throw e;
      }
      if (id !== this.run) return;
      if (this.selectedStart) {
        let week:Week;
        try {week=await this.loadCalendar();}
        catch (e) {
          if (!background) throw e;
          this.message=this.tr("Planen er gemt. Åbn ugen igen for at hente den opdaterede kalender.","Plan saved. Reopen the week to load the updated calendar.");
          return;
        }
        if (id !== this.run) return;
        this.selectedWeek = week;
      }
      this.message = route==="generate"?this.t.generated:this.tr("Ugeplanen er opdateret.","Week updated.");
    });
  }
  private chooseCopyDate(e:CustomEvent<Meal>) {
    const current=this.week;
    if (!current || this.busy) return;
    this.section=undefined;
    void this.perform(async id=>{
      const weeks=await Promise.all([current.start_date,addDays(current.start_date,7)].map(start=>this.api<Week>("calendar",undefined,{start})));
      if (id!==this.run) return;
      this.copyDate=current.today;
      this.copyChoice={meal:e.detail,weeks};
      await this.updateComplete;
      this.shadowRoot?.querySelector<HTMLDialogElement>(".copy-dialog")?.showModal();
    });
  }
  private copyMenu() {
    if (!this.copyChoice) return nothing;
    const {weeks,meal}=this.copyChoice;
    const date=this.copyDate;
    const target=weeks.find(w=>date>=w.start_date && date<=w.end_date);
    const existing=target?.meals.find(m=>m.date===date && m.type===meal.type);
    const name=(d:string)=>prettyDate(d,this.hass.language,{weekday:"long",day:"numeric",month:"short"});
    return html`<dialog class="copy-dialog" aria-labelledby="copy-title" @close=${()=>{this.copyChoice=undefined;}}>
      <h3 id="copy-title">${meal.name}</h3>
      <p>${label(this.t,meal.type)} · ${meal.servings} ${this.t.servings}</p>
      <form @submit=${(e:SubmitEvent)=>{
        e.preventDefault();
        if (!target || this.busy) return;
        this.copyChoice=undefined;
        void this.perform(async id=>{
          await this.api("edit",{action:"copy",date,fromMeal:slot(meal),expected:target.meals.map(slot)},{start:target.start_date});
          if (id===this.run) this.message=this.tr("På madplanen","Added to meal plan")+" · "+name(date)+" · "+meal.name;
        });
      }}>
        <label>${this.tr("Vælg dag","Choose day")}<select @change=${(e:Event)=>{this.copyDate=(e.target as HTMLSelectElement).value;}}>
          ${weeks.map((w,index)=>html`<optgroup label=${index===0?this.t.current:this.t.next}>
            ${Array.from({length:7},(_,i)=>addDays(w.start_date,i)).map(d=>html`<option value=${d} ?selected=${d===date}>${name(d)}</option>`)}
          </optgroup>`)}
        </select></label>
        ${existing?html`<p>${this.tr("Planlagt på dagen","Currently planned")} · ${existing.name}</p>`:nothing}
        <button class="primary" ?disabled=${!target}>${existing?this.tr("Erstat retten","Replace meal"):this.tr("Tilføj retten","Add meal")}</button>
        <button type="button" @click=${()=>{this.copyChoice=undefined;}}>${this.tr("Annuller","Cancel")}</button>
      </form></dialog>`;
  }
  private openDay(e: CustomEvent<string>) {return this.showDay(e.detail);}
  private async showDay(date:string, repeat=false) {
    if (this.busy) return;
    this.day = date;
    const search=repeat && this.lastSearch?.date===date ? this.lastSearch : undefined;
    this.dayRequirement=search?.requirement ?? "";
    await this.updateComplete;
    const dialog=this.shadowRoot?.querySelector<HTMLDialogElement>(".day-renew");
    const note=dialog?.querySelector("textarea");
    if(note && search?.instructions){
      note.value=search.instructions;
      note.closest("details")!.open=true;
    }
    dialog?.showModal();
  }
  private dayRule(){
    const tr=this.tr;
    const meats=[tr("Oksekød","Beef"),tr("Kylling","Chicken"),tr("Svinekød","Pork"),tr("Fisk","Fish")];
    const join=tr(" med "," with ");
    const suffix=new RegExp("(^|"+join+")("+meats.join("|")+")$","i");
    const value=this.dayRequirement.trim(), base=value.replace(suffix,"").replace(/\s+(med|with)$/i,"").trim();
    const selected=value.match(suffix)?.[2].toLowerCase();
    const choice=(meat:string)=>selected===meat.toLowerCase() ? base : base ? base+join+meat.toLowerCase() : meat;
    return html`<div class="day-rule">
      <label>${tr("Fast krav (valgfrit)","Required dish or ingredient (optional)")}
        <input name="requirement" maxlength="160" placeholder=${tr("Fx lasagne med oksekød","E.g. lasagna with beef")}
          .value=${this.dayRequirement} @input=${(e:Event)=>{this.dayRequirement=(e.target as HTMLInputElement).value;}}></label>
      <div class="proteins">${meats.map(meat=>html`<button type="button" aria-pressed=${String(selected===meat.toLowerCase())}
        ?disabled=${choice(meat).length>160} @click=${()=>{this.dayRequirement=choice(meat);}}>${meat}</button>`)}</div>
      <small>${value ? tr("Både AI og biblioteket skal opfylde kravet. Ellers beholder du din plan.","Both AI and the library must meet this requirement or your plan stays unchanged."):
        tr("Skriv en ret, vælg kød eller lad feltet stå tomt. Vi tager højde for tidligere forslag til dagen.","Name a dish, choose a protein or leave blank. We consider past suggestions for this day.")}</small>
    </div>`;
  }
  private renewalActions(scope:"day"|"week"){
    const tr=this.tr, day=scope==="day", ai=this.planningAi;
    const source=ai?.source;
    const renew=(choice:string,event:Event)=>{
      const box=(event.currentTarget as HTMLElement).closest(".renew-options")?.querySelector("textarea");
      const instructions=choice!=="library" ? box?.value.trim() || undefined : undefined;
      if(day)this.editWeek("day",undefined,choice,instructions,this.dayRequirement.trim() || undefined);
      else if(!this.generate(choice,instructions))return;
      if(box)box.value="";
    };
    return html`<div class="renew-options">
      ${day?this.dayRule():nothing}
      <button type="button" class=${day && source?"":"primary"} ?disabled=${this.busy} @click=${(e:Event)=>renew("library",e)}>
        <ha-icon aria-hidden="true" icon="mdi:book-open-page-variant-outline"></ha-icon>
        <span><strong>${day?tr("Vælg ret fra biblioteket","Pick dinner from library"):tr("Planlæg fra biblioteket","Plan from library")}</strong>
        <small>${day?tr("Brug en gemt opskrift","Use a saved recipe"):tr("Standard · gemte opskrifter","Default · saved recipes")}</small></span></button>
      ${source?html`<button type="button" class=${day?"primary":""} ?disabled=${this.busy} @click=${(e:Event)=>renew(source,e)}>
        <ha-icon aria-hidden="true" icon="mdi:robot-outline"></ha-icon><span><strong>${day?tr("Find ny ret med AI","Find dinner with AI"):tr("Planlæg ugen med AI","Plan week with AI")}</strong>
        <small>${aiName(ai.target,tr)}</small></span></button>`:!ai?(this.aiStatusFailed?html`
          <button type="button" @click=${()=>this.refreshPlanningAi()}>${tr("Tjek AI-forbindelsen igen","Check AI connection again")}</button>`:
          html`<small role="status">${tr("Tjekker AI-forbindelsen…","Checking AI connection…")}</small>`):this.hass.user?.is_admin?html`
        <button type="button" ?disabled=${this.busy} @click=${()=>{this.day=undefined;if(this.section!=="connection")this.open("connection");}}>
          <ha-icon aria-hidden="true" icon="mdi:robot-outline"></ha-icon><span>${tr("Opsæt AI","Set up AI")}</span></button>`:
        html`<small>${tr("En administrator kan tilslutte AI.","An administrator can connect AI.")}</small>`}
      ${source?keyed([this.entity,this.hass.user?.id,this.start,day?this.day:"week"].join("|"),html`<details class="renew-note">
        <summary>${tr("Tilføj ønsker til AI (valgfrit)","Add AI instructions (optional)")}</summary>
        <textarea rows="2" maxlength="2000" ?disabled=${this.busy}
          aria-label=${day?tr("AI-ønsker til denne ret","AI instructions for this dinner"):tr("AI-ønsker til denne uge","AI instructions for this week")}
          placeholder=${day?tr("Fx gerne lidt stærkt og med få gryder.","For example, a little spicy and easy to clean up."):
            tr("Fx to fiskeretter og nem aftensmad på fredag.","For example, two fish dinners and an easy meal on Friday.")}></textarea>
      </details>`):nothing}
    </div>`;
  }
  private dayMenu(data:Week) {
    const day = this.day!;
    const name = (d:string)=>prettyDate(d,this.hass.language,{weekday:"long",day:"numeric",month:"short"});
    return html`<dialog class="day-renew" aria-labelledby="selected-day" @close=${()=>{this.day=undefined;}}>
      <header><h3 id="selected-day">${name(day)}</h3>
        <button type="button" @click=${()=>{this.day=undefined;}}>${this.t.close}</button></header>
      ${data.meals.some(m=>m.date===day)?data.meals.filter(m=>m.date===day).map(m=>html`<div><p>${m.name}</p>
        ${this.hass.user?.is_admin || this.rights.edit?this.marks.render(m,this.hass.language,b=>this.api("manage",b)):nothing}</div>`):html`<p>${this.t.unplanned}</p>`}
      ${this.renewalActions("day")}
      ${data.meals.some(m=>m.date===day) ? html`<form class="day-move" @submit=${(e:SubmitEvent)=>{e.preventDefault();this.editWeek("swap",String(new FormData(e.target as HTMLFormElement).get("target")));}}>
        <label>${this.tr("Flyt eller byt med","Move or swap with")}
        <select name="target">${Array.from({length:7},(_,i)=>addDays(this.start,i)).filter(d=>d!==day).map(d=>
          html`<option value=${d}>${name(d)} · ${data.meals.find(m=>m.date===d && m.type==="Dinner")?.name || this.t.unplanned}</option>`)}</select></label>
        <button>${this.tr("Byt dage","Swap days")}</button></form>` : nothing}
    </dialog>`;
  }
  private applyConnectionStatus(connection:Connection){
    if(connection.planningAi){this.aiRequest++;this.planningAi=connection.planningAi;this.aiChecked=Date.now();}
    else void this.refreshPlanningAi();
  }
  private configure(section:"household"|"connection", body:unknown) {
    void this.perform(async id=>{
      if (section==="household") {const value=await this.api<Household>(section,body); if(id===this.run)this.household=value;}
      else {const value=await this.api<Connection>(section,body); if(id===this.run){this.connection=value;this.provider=value.provider;
        this.connectionDirty=false; this.testRecipe=undefined; this.applyConnectionStatus(value);
        const field=this.shadowRoot?.querySelector<HTMLInputElement>("input[name=key]"); if(field)field.value="";}}
      if(id===this.run)this.message=this.tr("Indstillingerne er gemt.","Settings saved.");
    });
  }
  private member(action:"save"|"revoke"|"issue",member:Member) {
    if (action!=="save" && !window.confirm(this.tr("Ændr adgangen for ","Change access for ")+member.name+"?")) return;
    void this.perform(async id=>{
      this.personalKey="";
      if(action==="issue") {const value=await this.api<{token:string}>("member-token",{id:member.id});if(id===this.run)this.personalKey=value.token;}
      else await this.api("members",{...member,revoke:action==="revoke"});
      const value=await this.api<Membership>("members"); if(id===this.run){this.membership=value;this.message=this.tr("Adgangen er opdateret.","Access updated.");}
    });
  }
  private save(event:Event) {
    event.preventDefault();
    void this.perform(async id => {
      const result = await this.api<{version:string}>("weights", {weights:this.weights, version:this.version});
      if (id === this.run) {this.version = result.version; this.message = this.t.saved;}
    });
  }
  private search() {
    if (this.recipe) return html`<section>
      <button @click=${() => {this.recipe = undefined; this.requestUpdate();}}>‹ ${this.t.backResults}</button>
        <h3>${this.recipe.name}</h3>${photoCredit(this.recipe,this.hass.language.startsWith("en"))}
        <p>${this.recipe.servings} ${this.t.servings}</p>${this.ingredientList(this.recipe.ingredients)}
      <ol>${this.recipe.steps.map(step => html`<li>${step}</li>`)}</ol></section>`;
    return html`<section><form class="search-form" @submit=${(event:Event) => {
      event.preventDefault();
      void this.perform(async id => {
        const results = await this.api<FoundRecipe[]>("search", undefined, {q:this.term.trim()});
        if (id === this.run) {this.results = results; this.recipe = undefined;}
      });
    }}><label>${this.t.recipeName}<input type="search" required maxlength="200" .value=${this.term}
      @input=${(e:Event) => this.term = (e.target as HTMLInputElement).value}></label>
      <button ?disabled=${this.busy}>${this.t.search}</button></form>
      ${this.results ? this.results.length ? html`<ul class="results">${this.results.map(r => html`<li><button ?disabled=${this.busy}
        @click=${() => this.perform(async id => {
          const recipe = await this.api<LibraryRecipe>("recipe", undefined, {id:r.id,revision:String(r.revision)});
          if (id === this.run) this.recipe = recipe;
        })}>${r.name}</button></li>`)}</ul>` : this.t.noResults : nothing}
    </section>`;
  }
  private testConnection(containerOnly:boolean) {
    void this.perform(async id => {
      this.testRecipe = undefined;
      this.testing = containerOnly ? "container" : "saved";
      try {
        const body = {language:this.hass.language};
        const result = containerOnly ? {ok:true,target:"codex",recipe:await this.api<TestRecipe>("codex-test",body)} :
          await this.api<{ok:boolean;target?:string;recipe?:TestRecipe}>("connection-test",body);
        if (id !== this.run) return;
        const recipe = result.recipe;
        if (result.ok!==true || ((result.target==="codex" || result.target==="worker") && (!recipe?.name || !recipe.ingredients?.length || !recipe.steps?.length)))
          throw new Error(this.tr("Forbindelsen returnerede et ufuldstændigt testsvar.","The connection returned an incomplete test response."));
        if (recipe && result.target==="codex" && this.connection) this.connection = {...this.connection,containerOnline:true,containerBusy:false};
        this.testRecipe = recipe;
        void this.refreshPlanningAi();
        this.message = recipe ? this.tr("Agenten genererede en prøveopskrift.", "The worker generated a test recipe.") :
          this.tr("Modellen svarede. Forbindelsen virker.","The model responded. Connection verified.");
      } finally { if (id === this.run) this.testing = undefined; }
    });
  }
  private connectionFeedback() {
    const recipe = this.testRecipe;
    return html`${this.feedback()}
    ${recipe ? html`<details><summary>${recipe.name} · ${recipe.baseServings} ${this.t.servings}</summary>
      <h4>${this.t.ingredients}</h4>${this.ingredientList(recipe.ingredients)}
      <h4>${this.t.method}</h4><ol>${recipe.steps.map(step => html`<li>${step}</li>`)}</ol></details>` : nothing}`;
  }
  private feedback() {
    return this.busy || this.message ? html`<p role=${this.error ? "alert" : "status"}>
      ${this.busy ? (this.testing ? this.tr("Venter på svar fra forbindelsen…","Waiting for the connection to respond…") : this.generating ? this.message || this.t.planning : this.t.working) : this.message}
      ${this.error && this.needsKey ? html`<a href="/config/integrations/integration/mealplanner">${this.t.integration}</a>` : nothing}</p>
      ${!this.busy && this.lastSearch ? html`<button @click=${()=>this.showDay(this.lastSearch!.date,true)}>
        ${this.error?this.tr("Tilpas og prøv igen","Adjust and retry"):this.tr("Find en anden ret","Find another dinner")} · ${prettyDate(this.lastSearch.date,this.hass.language,{weekday:"long"})}</button>`:nothing}
      ${this.error && this.photoFallback ? html`<div class="actions">
        <button @click=${()=>this.photoFallback?.(true)}>${this.tr("Brug biblioteket uden AI","Use library without AI")}</button>
        <button @click=${()=>this.photoFallback?.(false)}>${this.tr("Fortsæt med AI uden billeder","Continue with AI without photos")}</button></div>`:nothing}` : nothing;
  }
  private ingredientList(items:Ingredient[]) {
    return html`<ul>${items.map(i => html`<li><span>${i.name}</span><span>${i.quantity === null ? "" : number(i.quantity,this.hass.language,2)} ${label(this.t,i.unit)}</span></li>`)}</ul>`;
  }
  private preferences() {
    if (!this.weights) return nothing;
    const total = this.weights.reduce((a,b) => a+b, 0);
    return html`<section><p>${this.t.weightHint}</p><form class="settings-form" @submit=${this.save}>
      ${this.weights.map((value,i) => html`<label>${this.t.groups[i]} %
        <input type="number" step="1" min="0" max="100" required .value=${Number.isFinite(value) ? String(value) : ""}
          @input=${(e:Event) => {const copy = [...this.weights!]; copy[i] = (e.target as HTMLInputElement).valueAsNumber; this.weights = copy;}}>
      </label>`)}
      <span class="total" aria-live="polite">${this.t.total} ${Number.isFinite(total) ? total : "–"}%
        ${Number.isFinite(total) && total !== 100 ? html` · ${Math.abs(100-total)}% ${total < 100 ? this.t.more : this.t.over}` : nothing}</span>
      <button ?disabled=${total !== 100 || this.busy}>${this.t.save}</button></form></section>`;
  }
  protected render() {
    if (!this.hass) return nothing;
    const data = this.selectedStart ? this.selectedWeek : this.week;
    const meals=data?.meals?.map(m=>this.marks.current(m));
    const home = data && meals && (this.selectedStart || meals.some((m,i)=>m!==data.meals[i])) ? Object.assign(Object.create(this.hass), {states:{...this.hass.states,
      [this.entity]:{state:String(meals.length),attributes:{...data,meals}}}}) : this.hass;
    const t = this.t, admin = !!this.hass.user?.is_admin, plan=admin || this.rights.plan, edit=admin || this.rights.edit;
    const copyMeals=plan && !!this.week?.start_date && this.start<this.week.start_date;
    return html`<div class="workspace ${!this.section && !this.diagnosticsOpen ? "overview" : ""}"><div>${this.navigation()}
      ${this.start ? html`<div class="controls">
        ${plan && data ? html`<div class="generate"><h3 class="renew-title">${data.meals?.length?this.tr("Forny ugens aftensmad","Renew this week’s dinners"):this.tr("Planlæg ugens aftensmad","Plan this week’s dinners")}</h3>
          ${this.renewalActions("week")}</div>` : nothing}
        <div class="tools">
        <button ?disabled=${this.busy} aria-pressed=${this.section === "ingredients"} @click=${() => this.open("ingredients")}><ha-icon aria-hidden="true" icon="mdi:basket-outline"></ha-icon>${t.ingredients}</button>
        ${plan ? html`<button ?disabled=${this.busy} aria-pressed=${this.section === "search"} @click=${() => this.open("search")}><ha-icon aria-hidden="true" icon="mdi:magnify"></ha-icon>${t.search}</button>` : nothing}
        ${edit ? html`
          <button ?disabled=${this.busy} aria-pressed=${this.section === "settings"} @click=${() => this.open("settings")}><ha-icon aria-hidden="true" icon="mdi:tune-variant"></ha-icon>${t.settings}</button>` : nothing}
        ${([["household",this.tr("Husstand","Household"),edit],["connection",this.tr("AI-forbindelse","AI connection"),admin],
          ["members",this.tr("Brugeradgang","User access"),admin],["manage",this.tr("Opskrifter og planer","Recipes and plans"),plan]] as const).map(([s,name,show])=>
          show ? html`<button aria-pressed=${this.section===s} ?disabled=${this.busy} @click=${()=>this.open(s)}>${name}</button>` : nothing)}
      </div>
      ${this.section==="connection" && this.connection ? aiForm(this.connection,this.provider,this.tr,{
        busy:this.busy, dirty:this.connectionDirty, testing:this.testing, feedback:this.connectionFeedback(),
        edit:()=>{this.connectionDirty=true;this.testRecipe=undefined;this.message="";},
        change:v=>{this.provider=v;const key=this.shadowRoot?.querySelector<HTMLInputElement>("input[name=key]"); if(key)key.value="";},save:b=>this.configure("connection",b),pair:name=>
        void this.perform(async id=>{const pair=await this.api<{url:string;token:string}>("worker",{name});if(id===this.run){this.personalKey=pair.token;this.workerUrl=pair.url;}}),
        test:containerOnly=>this.testConnection(containerOnly)}) : nothing}
      ${admin && (this.section==="connection" || this.generating || this.error || this.diagnosticsOpen) ? html`
        <button type="button" aria-expanded=${this.diagnosticsOpen} @click=${()=>{this.diagnosticsOpen=!this.diagnosticsOpen;}}>
          ${this.diagnosticsOpen?this.tr("Luk fejlsøgning","Close diagnostics"):this.tr("Åbn fejlsøgning","Open diagnostics")}</button>
        ${this.diagnosticsOpen?keyed(this.entity,staticHtml`<${diagnosticsTag} .week=${this.start} .language=${this.hass.language}
          .request=${(action:string,body?:unknown)=>this.api(action,body)}></${diagnosticsTag}>`):nothing}`:nothing}
      ${this.section==="connection" && this.personalKey ? html`<p class="secret">${this.tr("Kopiér til agentens miljø","Copy to your worker environment")}<br>
        MEALPLANNER_URL = <code>${this.workerUrl}</code><br>MEALPLANNER_TOKEN = <code>${this.personalKey}</code></p>` : nothing}
      ${this.section==="household" && this.household ? householdForm(this.household,this.tr,this.hass.language,b=>this.configure("household",b)) : nothing}
      ${this.section==="members" && this.membership ? usersForm(this.membership,this.tr,m=>this.member("save",m),m=>this.member("revoke",m),m=>this.member("issue",m)) : nothing}
      ${this.section==="members" && this.personalKey ? html`<p class="secret">${this.tr("Kopiér nøglen nu","Copy the key now")} · <code>${this.personalKey}</code></p>` : nothing}
        ${this.section==="manage" ? managementView(this.hass.language,edit,this.planningAi?.canSelectRecipes===true,b=>this.api("manage",b),async name=>{
          const settings=await this.api<Household>("household");
          if (!settings.avoidedRecipes) throw Error(this.t.update_api);
          if (!settings.avoidedRecipes.some(n=>n.toLowerCase()===name.toLowerCase()))
            await this.api("household",{...settings,avoidedRecipes:[...settings.avoidedRecipes,name]});
        }) : nothing}
      ${this.section === "ingredients" && this.items ? html`<section>${this.items.length ? this.ingredientList(this.items) : t.noIngredients}</section>` : nothing}
      ${this.section === "search" ? this.search() : nothing}
      ${this.section === "settings" ? this.preferences() : nothing}
      ${this.section==="connection" && this.connection ? nothing : this.feedback()}
      ${this.selectedStart && !data && !this.busy ? html`<button @click=${()=>this.selectWeek(this.start)}>${t.retry}</button>`:nothing}</div>` : nothing}
      </div>${!this.selectedStart || data ? staticHtml`<${calendarTag}
        @meal-changed=${async(e:CustomEvent<Meal>)=>{
          const start=this.selectedStart;
          if(start===e.detail.week_start && start)await this.perform(async id=>{const week=await this.loadCalendar();if(id===this.run && this.selectedStart===start)this.selectedWeek=week;});
        }}
        @edit-day=${this.openDay} @copy-meal=${this.chooseCopyDate} .cardConfig=${guard([this.entity,this.heading,plan,edit,copyMeals], () => ({entity:this.entity,title:this.heading,calendar:true,edit_days:plan,edit_recipes:edit,copy_meals:copyMeals}))}
        .hass=${home}></${calendarTag}>` : nothing}
      </div>${this.day && data ? this.dayMenu(data) : nothing}${this.copyMenu()}`;
  }
}

if (!customElements.get(workspaceName)) customElements.define(workspaceName, MealPlannerWorkspace);
