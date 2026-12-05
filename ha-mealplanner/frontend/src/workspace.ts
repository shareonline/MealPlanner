import {LitElement, css, html, nothing} from "lit";
import {html as staticHtml} from "lit/static-html.js";
import {calendarTag, workspaceName} from "./elements";
import {guard} from "lit/directives/guard.js";
import type {PropertyValues} from "lit";
import {addDays, label, number, words} from "./model";
import type {Hass, Week} from "./model";

interface Ingredient {name:string; quantity:number|null; unit:string}
interface FoundRecipe {id:string; name:string; revision:number}
interface LibraryRecipe {name:string; servings:number; ingredients:Ingredient[]; steps:string[]}
type Section = "settings" | "ingredients" | "search";

class MealPlannerWorkspace extends LitElement {
  static properties = {hass:{attribute:false}, entity:{attribute:false}, heading:{attribute:false},
    next:{state:true}, upcoming:{state:true}, section:{state:true}, busy:{state:true},
    message:{state:true}, error:{state:true}, items:{state:true}, weights:{state:true}, source:{state:true}};
  hass!: Hass;
  entity!: string;
  heading?: string;
  private next = false;
  private upcoming?: Week;
  private section?: Section;
  private busy = false;
  private message = "";
  private error = false;
  private items?: Ingredient[];
  private weights?: number[];
  private version = "";
  private source = "library";
  private generating = false;
  private needsKey = false;
  private term = "";
  private results?: FoundRecipe[];
  private recipe?: LibraryRecipe;
  private run = 0;

  static styles = css`
    :host {display:block;color:var(--primary-text-color);font:inherit}
    * {box-sizing:border-box}
    :host {--accent:light-dark(#405d32,#c5dfb1);--on-accent:light-dark(#fff,#203019);
      --paper:var(--card-background-color,Canvas);--line:var(--divider-color,#8886);color-scheme:light}
    :host([dark]) {color-scheme:dark}
    nav,.actions,form,section {display:flex;flex-wrap:wrap;align-items:center;gap:8px}
    nav {display:inline-flex;gap:3px;margin:0 0 12px;padding:3px;border-radius:12px;background:var(--paper);border:1px solid var(--line)}
    nav button {border:0;border-radius:8px;min-height:40px;padding-inline:18px}
    nav button[aria-pressed=true] {background:var(--accent);color:var(--on-accent)}
    button,select,input {font:inherit;color:var(--primary-text-color);background:var(--card-background-color,#fff);
      border:1px solid var(--divider-color,#aaa);border-radius:8px;padding:8px 12px;min-height:42px}
    button,select {cursor:pointer} button:disabled {opacity:.55;cursor:default}
    button.primary {background:var(--accent);color:var(--on-accent);border-color:transparent;font-weight:650}
    .tools button[aria-pressed=true] {background:color-mix(in srgb,var(--accent) 15%,var(--paper));color:var(--accent)}
    button:hover:not(:disabled) {border-color:var(--accent)}
    .controls {margin:0 0 12px;padding:12px;border:1px solid var(--line);border-radius:var(--ha-card-border-radius,16px);background:var(--paper)}
    .generate {display:flex;align-items:end;gap:8px;padding:2px 2px 12px;margin-bottom:8px;border-bottom:1px solid var(--line)}
    .generate label {flex:1;min-width:0;font-size:.84em;color:var(--secondary-text-color);font-weight:550}
    .generate select {width:100%;font-size:1rem}
    .tools {display:flex;flex-wrap:wrap;gap:4px}
    .tools button {flex:1 1 auto;padding:6px;border-color:transparent;display:flex;align-items:center;justify-content:center;gap:5px;font-size:.9em}
    ha-icon {--mdc-icon-size:18px}
    .search-form label {flex:1;min-width:8em}
    input[type=search] {width:100%}
    .settings-form {display:grid;grid-template-columns:repeat(auto-fit,minmax(78px,1fr));gap:10px}
    .settings-form label input {width:100%}
    .total {grid-column:1/-1;color:var(--secondary-text-color)}
    .settings-form button {grid-column:1/-1}
    .results button {width:100%;text-align:start}
    ol li {display:list-item;padding-inline-start:4px}
    a {color:var(--accent)}
    @media(max-width:440px) {.tools button {flex:1 1 0;flex-direction:column;gap:2px} .generate {align-items:stretch;flex-direction:column}}
    .actions {gap:10px} select {max-width:100%} section {display:block;margin-top:14px}
    p {margin:10px 0} label {display:grid;gap:4px} form {align-items:end} input {width:5em;box-sizing:border-box}
    ul {padding:0;list-style:none} li {display:flex;justify-content:space-between;gap:12px;padding:8px 0;border-bottom:1px solid var(--divider-color)}
    [role=alert] {color:var(--error-color)} :focus-visible {outline:2px solid var(--primary-color);outline-offset:2px}
  `;

  private get week() { return this.hass?.states[this.entity]?.attributes as Week | undefined; }
  private get start() { return this.week?.start_date ? addDays(this.week.start_date, this.next ? 7 : 0) : ""; }
  private get t() { return words(this.hass.language); }

  protected willUpdate(changed: PropertyValues) {
    this.toggleAttribute("dark", !!this.hass?.themes?.darkMode);
    const old = changed.get("hass") as Hass | undefined;
    if (old && old.states[this.entity]?.attributes.start_date !== this.week?.start_date) {
      this.run++;
      this.next = false; this.upcoming = undefined; this.section = undefined; this.message = ""; this.busy = false;
    }
  }

  private async api<T>(action: string, body?: unknown, params:Record<string,string> = {}): Promise<T> {
    const query = new URLSearchParams({start:this.start, ...params});
    const path = "/api/mealplanner/" + encodeURIComponent(this.entity) + "/week/" + action + "?" + query;
    const response = await this.hass.fetchWithAuth(path, body === undefined ? undefined : {
      method:"POST", headers:{"Content-Type":"application/json"}, body:JSON.stringify(body)
    });
    const data = await response.json().catch(() => ({}));
    if (!response.ok) {
      this.needsKey = data.code === "manage_key";
      throw new Error(data.code ? label(this.t, data.code) : data.message || this.t.unreachable);
    }
    return data as T;
  }

  private async perform(task:(id:number)=>Promise<void>) {
    const id = ++this.run;
    this.busy = true; this.error = false; this.needsKey = false; this.message = "";
    try { await task(id); }
    catch (e) { if (id === this.run) {this.error = true; this.message = e instanceof Error ? e.message : this.t.unreachable;} }
    finally { if (id === this.run) {this.busy = false; this.generating = false;} }
  }
  private selectWeek(next:boolean) {
    this.next = next; this.section = undefined; this.message = ""; this.upcoming = undefined;
    if (next) void this.perform(async id => {
      const week = await this.api<Week>("calendar");
      if (id === this.run) this.upcoming = week;
    });
  }
  private open(section:Section) {
    if (this.section === section) { this.section = undefined; this.message = ""; return; }
    this.section = section; this.items = undefined; this.weights = undefined;
    if (section === "search") {this.message = ""; return;}
    void this.perform(async id => {
      if (section === "settings") {
        const data = await this.api<{weights:number[];version:string}>("weights");
        if (id === this.run) {this.weights = data.weights; this.version = data.version;}
      } else {
        const items = await this.api<Ingredient[]>("ingredients");
        if (id === this.run) this.items = items;
      }
    });
  }
  private generate() {
    this.generating = true;
    this.section = undefined;
    void this.perform(async id => {
      await this.api("generate", {source:this.source, language:this.hass.language});
      if (id !== this.run) return;
      if (this.next) {
        const week = await this.api<Week>("calendar");
        if (id !== this.run) return;
        this.upcoming = week;
      }
      this.message = this.t.generated;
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
      <h3>${this.recipe.name}</h3><p>${this.recipe.servings} ${this.t.servings}</p>${this.ingredientList(this.recipe.ingredients)}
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
    const data = this.next ? this.upcoming : this.week;
    const home = this.next && data ? Object.assign(Object.create(this.hass), {states:{...this.hass.states,
      [this.entity]:{state:String(data.meals.length),attributes:data}}}) : this.hass;
    const t = this.t, admin = !!this.hass.user?.is_admin;
    return html`<nav>
      <button aria-pressed=${!this.next} ?disabled=${this.busy} @click=${() => this.selectWeek(false)}>${t.current}</button>
      <button aria-pressed=${this.next} ?disabled=${this.busy || !this.start} @click=${() => this.selectWeek(true)}>${t.next}</button></nav>
      ${this.start ? html`<div class="controls">
        ${admin && data && !data.meals?.length ? html`<div class="generate"><label>${t.source}<select .value=${this.source} ?disabled=${this.busy}
          @change=${(e:Event) => this.source = (e.target as HTMLSelectElement).value}>
          <option value="library">${t.library}</option><option value="local">${t.agent}</option><option value="provider">${t.provider}</option><option value="auto">${t.auto}</option>
        </select></label><button class="primary" ?disabled=${this.busy} @click=${this.generate}>${t.generate}</button></div>` : nothing}
        <div class="tools">
        <button ?disabled=${this.busy} aria-pressed=${this.section === "ingredients"} @click=${() => this.open("ingredients")}><ha-icon aria-hidden="true" icon="mdi:basket-outline"></ha-icon>${t.ingredients}</button>
        ${admin ? html`<button ?disabled=${this.busy} aria-pressed=${this.section === "search"} @click=${() => this.open("search")}><ha-icon aria-hidden="true" icon="mdi:magnify"></ha-icon>${t.search}</button>
          <button ?disabled=${this.busy} aria-pressed=${this.section === "settings"} @click=${() => this.open("settings")}><ha-icon aria-hidden="true" icon="mdi:tune-variant"></ha-icon>${t.settings}</button>` : nothing}
      </div>
      ${this.section === "ingredients" && this.items ? html`<section>${this.items.length ? this.ingredientList(this.items) : t.noIngredients}</section>` : nothing}
      ${this.section === "search" ? this.search() : nothing}
      ${this.section === "settings" ? this.preferences() : nothing}
      ${this.busy || this.message ? html`<p role=${this.error ? "alert" : "status"}>
        ${this.busy ? (this.generating ? t.planning : t.working) : this.message}
        ${this.error && this.needsKey ? html`<a href="/config/integrations/integration/mealplanner">${t.integration}</a>` : nothing}</p>` : nothing}</div>` : nothing}
      ${!this.next || data ? staticHtml`<${calendarTag}
        .cardConfig=${guard([this.entity,this.heading], () => ({entity:this.entity,title:this.heading,calendar:true}))}
        .hass=${home}></${calendarTag}>` : nothing}`;
  }
}

if (!customElements.get(workspaceName)) customElements.define(workspaceName, MealPlannerWorkspace);
