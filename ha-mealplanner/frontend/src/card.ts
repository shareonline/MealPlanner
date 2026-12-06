import {LitElement, html, nothing} from "lit";
import {repeat} from "lit/directives/repeat.js";
import {addDays, apiPath, label, number, plannerLanguage, prettyDate, weekEntities, words} from "./model";
import type {CardConfig, Hass, Meal, RecipeDetail, Week} from "./model";
import {styles} from "./styles";
import {calendarName, panelName} from "./elements";
import {photoCredit} from "./photo";
import {scheduledEditor} from "./management";
import {RecipeMarkControls, recipeMarkStyles} from "./recipe-marks";
import "./editor";
import "./panel";

export class MealPlannerCard extends LitElement {
  static styles = [styles,recipeMarkStyles];
  private marks=new RecipeMarkControls(this);
  private config?: CardConfig;
  private home?: Hass;
  private selected?: Meal;
  private detail?: RecipeDetail;
  private failed = false;
  private editing = false;
  private editingAi = false;
  private removing = false;
  private actionError = "";
  private rights = {plan:false,edit:false};
  private request?: AbortController;

  static getConfigElement() { return document.createElement("mealplanner-week-editor"); }
  static getStubConfig(hass: Hass) { return {entity: weekEntities(hass)[0] || "sensor.mealplanner_week"}; }
  getCardSize() { return 9; }
  getGridOptions() { return {columns:12, rows:"auto", min_columns:4}; }

  set cardConfig(config: CardConfig) { this.setConfig(config); }

  setConfig(config: CardConfig) {
    if (!config.entity?.startsWith("sensor.")) throw new Error("Select the MealPlanner week sensor.");
    if (config.layout && !["table","grid"].includes(config.layout)) throw new Error("Layout must be table or grid.");
    if (config.columns !== undefined && (!Number.isInteger(config.columns) || config.columns < 1 || config.columns > 4))
      throw new Error("Choose 1–4 columns.");
    this.closeDialog();
    this.config = {...config};
    this.requestUpdate();
  }
  set hass(value: Hass) {
    const old = this.home, entity = this.config?.entity || "";
    this.home = value;
    if (old?.states[entity] === value.states[entity] && old?.language === value.language &&
        old?.themes?.darkMode === value.themes?.darkMode && old?.panels === value.panels &&
        old?.user?.id===value.user?.id && old?.user?.is_admin===value.user?.is_admin) return;
    this.toggleAttribute("dark", !!value.themes?.darkMode);
    const state = value.states[entity];
    if(this.selected){
      const current=state?.attributes.meals?.find(m=>this.sameSlot(m,this.selected!) &&
        m.servings===this.selected!.servings && m.cook_servings===this.selected!.cook_servings);
      if(!current || state.state==="unavailable" || old?.user?.id!==value.user?.id || old?.user?.is_admin!==value.user?.is_admin)this.closeDialog();
      else if(current.version!==this.selected.version)this.selected=current;
    }
    this.requestUpdate();
  }
  disconnectedCallback() { this.closeDialog(); super.disconnectedCallback(); }
  private sameSlot(a: Meal, b: Meal) {
    return a.date === b.date && a.type === b.type && a.id === b.id && a.revision === b.revision;
  }
  private get locale() { return plannerLanguage(this.config?.calendar ? this.home?.language : this.home?.states[this.config?.entity || ""]?.attributes.mealplanner_language); }
  private get t() { return words(this.locale); }
  private get dialog() { return this.shadowRoot?.querySelector("dialog"); }

  private photo(m: Meal, full = false) {
    if (this.config?.show_images === false) return nothing;
    const path = m.image ? apiPath(this.config!.entity,m,full ? "image" : "thumbnail") : "";
    return html`<mealplanner-photo .hass=${this.home} .path=${path} .version=${m.version} .alt=${m.name}></mealplanner-photo>`;
  }
  private metrics(m: Meal) {
    const t = this.t, cfg = this.config!;
    return html`<span class="metrics">
      ${cfg.show_calories !== false ? html`<span>${number(m.nutrition.calories,this.locale)} kcal</span>` : nothing}
      ${cfg.show_protein !== false ? html`<span>${number(m.nutrition.proteinGrams,this.locale)} g ${t.protein}</span>` : nothing}
      ${cfg.show_cooking_time !== false ? html`<span>${m.minutes} ${t.time}</span>` : nothing}
    </span>`;
  }
  private hero(m: Meal) {
    return html`<section class="hero ${m.image && this.config!.show_images !== false ? "has-photo" : ""}">
      ${m.image ? this.photo(m,true) : nothing}<div class="hero-copy"><div class="eyebrow">${this.t.tonight}</div>
      <h2 class="dish-title">${m.name}</h2><p class="description">${m.description}</p>${this.metrics(m)}
      ${this.config!.show_recipe_dialog !== false ? html`<button class="action" @click=${() => this.openMeal(m)}>${this.t.details} ↗</button>` : nothing}
      </div></section>`;
  }
  private row(m: Meal) {
    const cls = "row" + (this.config!.show_images === false ? " no-photo" : "");
    const content = html`${this.photo(m)}<span><span class="row-label">${prettyDate(m.date,this.locale,{weekday:"short",day:"numeric",month:"short"})}
      · ${label(this.t,m.type)}</span><span class="row-title">${m.name}</span>${this.metrics(m)}</span>`;
    return this.config!.show_recipe_dialog === false ? html`<div class=${cls}>${content}</div>` :
      html`<button class=${cls} @click=${() => this.openMeal(m)}>${content}<span class="arrow" aria-hidden="true">›</span></button>`;
  }
  private calendar(data: Week) {
    return html`<table class="week-table" aria-label=${this.t.week}><tbody>
      ${Array.from({length: 7}, (_, i) => {
        const date = addDays(data.start_date, i);
        const meals = data.meals.filter(m => m.date === date);
        return html`<tr aria-current=${date === data.today ? "date" : nothing}>
          <th scope="row"><span class="weekday">${prettyDate(date, this.locale, {weekday:"long"})}</span>
            <small>${prettyDate(date, this.locale, {day:"numeric",month:"short"})}</small></th>
          <td>${meals.length ? meals.map(m => html`<button class="calendar-meal" @click=${() => this.openMeal(m)}>
            ${m.image ? this.photo(m) : nothing}<span>${m.name}<small>${label(this.t, m.type)}</small></span></button>
            ${this.config?.edit_recipes || this.home?.user?.is_admin?this.dishMarks(m,true):nothing}`) : html`<span class="muted">${this.t.unplanned}</span>`}</td>
          ${this.config?.edit_days ? html`<td class="day-action"><button
            aria-label=${this.t.editDay + " " + prettyDate(date, this.locale, {weekday:"long",day:"numeric",month:"long"})}
            @click=${() => this.dispatchEvent(new CustomEvent("edit-day", {detail:date,bubbles:true,composed:true}))}>
            <ha-icon icon="mdi:pencil-outline" aria-hidden="true"></ha-icon></button></td>` : nothing}</tr>`;
      })}</tbody></table>`;
  }
  private week(data: Week) {
    const cfg = this.config!, t = this.t;
    const planner = !cfg.calendar && !data.meals.length && Object.keys(this.home?.panels ?? {}).find(
      path => this.home?.panels?.[path].config?._panel_custom?.name === panelName);
    const hero = cfg.highlight_today === false ? undefined : data.meals.find(m => m.date === data.today && m.type === "Dinner");
    const others = data.meals.filter(m => m !== hero);
    const avg = (key: "calories" | "proteinGrams") => number(data.meals.reduce((sum,m) => sum + m.nutrition[key],0)/data.meals.length,this.locale);
    return html`<header><h1>${cfg.title || t.title}</h1><span class="range">${prettyDate(data.start_date,this.locale,{day:"numeric",month:"short"})}
      – ${prettyDate(data.end_date,this.locale,{day:"numeric",month:"short",year:"numeric"})}</span></header>
      <div class="body ${cfg.calendar && hero ? "featured-week" : ""} ${cfg.calendar && !hero ? "calendar-only" : ""}">
        ${planner ? html`<p><a href=${"/" + encodeURIComponent(planner)}>${t.openPlanner}</a></p>` : nothing}
        ${hero ? this.hero(hero) : cfg.highlight_today !== false && data.today >= data.start_date && data.today <= data.end_date && data.meals.length ? html`<p class="empty">${t.none}</p>` : nothing}
        ${cfg.calendar || !data.meals.length ? this.calendar(data) : others.length ? html`<h2 class="section-title">${t.week}</h2>
          <div class="rows ${cfg.layout === "grid" ? "grid" : ""}" style=${"--mp-cols:" + (cfg.columns ?? 2)}>
          ${repeat(others,m => m.date + m.type,m => this.row(m))}</div>` : nothing}
        ${data.meals.length && (cfg.show_calories !== false || cfg.show_protein !== false) ? html`<footer class="summary">
          <span>${t.average}</span>${cfg.show_calories !== false ? html`<strong>${avg("calories")} kcal</strong>` : nothing}
          ${cfg.show_protein !== false ? html`<strong>${avg("proteinGrams")} g ${t.protein}</strong>` : nothing}</footer>` : nothing}
      </div>`;
  }
  private async openMeal(meal: Meal) {
    this.request?.abort();
    const controller = this.request = new AbortController();
    this.selected = meal; this.detail = undefined; this.failed = false; this.requestUpdate();
    this.editing=false; this.removing=false; this.actionError="";
    const admin=!!this.home?.user?.is_admin;
    this.rights={plan:admin || !!this.config?.edit_days,edit:admin || !!this.config?.edit_recipes};
    if(!this.config?.calendar && !admin && this.home?.user){
      void this.weekAction<typeof this.rights>(meal,"permissions").then(rights=>{
        if(!controller.signal.aborted){this.rights=rights;this.requestUpdate();}
      }).catch(()=>{});
    }
    await this.updateComplete;
    if (controller.signal.aborted || !this.isConnected) return;
    if (this.dialog && !this.dialog.open) this.dialog.showModal();
    try {
      const response = await this.home!.fetchWithAuth(apiPath(this.config!.entity,meal,"recipe"), {signal:controller.signal});
      if (!response.ok) throw new Error("Recipe unavailable");
      const detail = await response.json() as RecipeDetail;
      if (!controller.signal.aborted) this.detail = detail;
    } catch { if (!controller.signal.aborted) this.failed = true; }
    if (!controller.signal.aborted) this.requestUpdate();
  }
  private closeDialog() {
    this.request?.abort();
    this.dialog?.close();
    if (this.selected) { this.selected = undefined; this.detail = undefined; this.requestUpdate(); }
  }
  private async weekAction<T>(m:Meal,action:string,body?:unknown):Promise<T>{
    const start=m.week_start||this.home!.states[this.config!.entity].attributes.start_date!;
    const url="/api/mealplanner/"+encodeURIComponent(this.config!.entity)+"/week/"+action+"?start="+encodeURIComponent(start);
    const response=await this.home!.fetchWithAuth(url,body===undefined?{}:{method:"POST",headers:{"Content-Type":"application/json"},body:JSON.stringify(body)});
    const value=await response.json().catch(()=>({}));
    if(!response.ok)throw Error(value.message || (value.code && label(this.t,value.code)) || this.t.unreachable);
    return value;
  }
  private changedMeal(m:Meal){
    if(this.selected && this.sameSlot(this.selected,m))this.closeDialog();
    this.dispatchEvent(new CustomEvent("meal-changed",{bubbles:true,composed:true,detail:m}));
  }
  private async editRecipe(ai:boolean){
    this.editing=true;this.editingAi=ai;this.requestUpdate();await this.updateComplete;
    this.dialog?.querySelector<HTMLButtonElement>(".back")?.focus();
  }
  private dishMarks(m:Meal,compact=false){
    return this.marks.render(m,this.locale,body=>this.weekAction(m,"manage",body),compact);
  }
  private mealSlot(m:Meal){return {date:m.date,type:m.type,id:m.id,revision:m.revision,servings:m.servings,leftoverFrom:m.leftover_from};}
  private async removeMeal(m:Meal){
    const day=prettyDate(m.date,this.locale,{weekday:"long",day:"numeric",month:"long"});
    if(this.removing || !confirm(this.locale==="en" ? `Remove ${m.name} from ${day}?` : `Fjern ${m.name} fra ${day}?`))return;
    this.removing=true;this.actionError="";this.requestUpdate();
    try {await this.weekAction(m,"meal-remove",this.mealSlot(m));this.changedMeal(m);}
    catch(e){if(this.selected===m)this.actionError=e instanceof Error?e.message:this.t.unreachable;}
    finally{this.removing=false;this.requestUpdate();}
  }
  private introduction(m: Meal, d: RecipeDetail) {
    const t = this.t, r = d.recipe;
    return html`<p class="description">${r.description}</p>
      ${photoCredit(r,this.locale.startsWith("en"))}
      <p class="meta">${t.serves} · ${m.servings}
        ${m.cook_servings > m.servings ? html` · ${t.cookFor} ${m.cook_servings}` : nothing}
        · ${t.prep} ${r.preparationMinutes} ${t.time} · ${t.cook} ${r.cookingMinutes} ${t.time} · ${label(t,r.difficulty)}</p>
      ${m.leftover_from ? html`<p>${t.leftover} ${prettyDate(m.leftover_from,this.locale,{weekday:"long",month:"short",day:"numeric"})}</p>` : nothing}`;
  }
  private details(m: Meal, d: RecipeDetail) {
    const t = this.t, r = d.recipe, portions = m.cook_servings || m.servings, n = r.nutritionPerServing;
    return html`<div class="recipe-columns"><section><h3>${t.ingredients} · ${portions} ${t.servings}</h3>
      <ul class="ingredients">${d.ingredients.map(i => html`<li><span>${i.name}${i.note ? html` <small class="muted">(${i.note})</small>` : nothing}</span>
        <span class="amount">${i.quantity === null ? "" : number(i.quantity * portions / r.baseServings,this.locale,3)} ${label(t,i.unit)}</span></li>`)}</ul>
      </section><section><h3>${t.method}</h3><ol>${d.steps.map(step => html`<li>${step}</li>`)}</ol></section></div>
      <h3>${t.nutrition}</h3><div class="nutrients"><span>${t.calories} · ${number(n.calories,this.locale)} kcal</span>
      <span>${t.show_protein} · ${number(n.proteinGrams,this.locale)} g</span>
      <span>${t.carbs} · ${number(n.carbohydrateGrams,this.locale)} g</span><span>${t.fat} · ${number(n.fatGrams,this.locale)} g</span></div>`;
  }
  private modal(m: Meal) {
    const t = this.t;
    return html`<dialog aria-labelledby="recipe-title" class=${!m.image || this.config!.show_images === false ? "no-photo" : ""}
      @cancel=${() => this.closeDialog()} @click=${(e: MouseEvent) => {if (e.target === this.dialog) {
        const rect = this.dialog!.getBoundingClientRect();
        if (e.clientX < rect.left || e.clientX > rect.right || e.clientY < rect.top || e.clientY > rect.bottom) this.closeDialog();
      }}}>
      <div class="modal-head"><button class="close" autofocus aria-label=${t.close} @click=${this.closeDialog}>×</button></div>
      <div class="recipe-intro">${m.image ? this.photo(m,true) : nothing}<div class="dialog-copy"><div class="eyebrow">${prettyDate(m.date,this.locale,{weekday:"long",month:"short",day:"numeric"})}</div>
      <h2 id="recipe-title">${m.name}</h2>
      ${this.rights.edit && !this.editing?this.dishMarks(m):nothing}
      ${!this.editing && (this.rights.edit || this.rights.plan)?html`<div class="recipe-actions">
        ${this.config?.calendar && this.rights.plan && m.type==="Dinner"?html`<button ?disabled=${this.removing} @click=${()=>{
          this.closeDialog();this.dispatchEvent(new CustomEvent("edit-day",{detail:m.date,bubbles:true,composed:true}));
        }}>${this.locale==="en"?"Choose another dinner":"Vælg en anden aftensmad"}</button>`:nothing}
        ${this.rights.edit?html`<button ?disabled=${this.removing} @click=${()=>this.editRecipe(true)}>
          <ha-icon aria-hidden="true" icon="mdi:robot-outline"></ha-icon> ${this.locale==="en"?"Update with AI":"Opdatér med AI"}</button>
        <button ?disabled=${this.removing} @click=${()=>this.editRecipe(false)}>${this.locale==="en"?"Edit or update recipe":"Redigér eller opdatér opskrift"}</button>`:nothing}
        ${this.rights.plan?html`<button ?disabled=${this.removing} @click=${()=>void this.removeMeal(m)}>${this.locale==="en"?"Remove from this day":"Fjern fra denne dag"}</button>`:nothing}
      </div>`:nothing}${this.actionError?html`<p role="alert">${this.actionError}</p>`:nothing}
      ${this.config?.copy_meals ? html`<button class="action" @click=${()=>{
        this.closeDialog();
        this.dispatchEvent(new CustomEvent("copy-meal",{detail:m,bubbles:true,composed:true}));
      }}>${this.locale==="en"?"Add to meal plan":"Sæt på madplanen"}</button>` : nothing}
      ${this.detail ? this.introduction(m,this.detail) : nothing}</div></div>
      <div class="recipe-body">${this.editing ? html`<button class="back" @click=${()=>{this.editing=false;this.requestUpdate();}}>${this.locale==="en"?"Back to recipe":"Tilbage til opskriften"}</button>
        ${scheduledEditor(this.locale,b=>this.weekAction(m,"manage",b),{id:m.id,revision:m.revision,ai:this.editingAi,save:async(version,recipe,photoToken)=>{
          await this.weekAction(m,"meal-update",{slot:this.mealSlot(m),version,recipe,photoToken});
          this.changedMeal(m);
        }})}` : this.detail ? this.details(m,this.detail) : this.failed ? html`<p role="alert">${t.failed}</p><button class="action" @click=${() => this.openMeal(m)}>${t.retry}</button>`
        : html`<p role="status">${t.loading}</p>`}</div></dialog>`;
  }
  protected render() {
    if (!this.config || !this.home) return nothing;
    const state = this.home.states[this.config.entity], t = this.t;
    const message = !state ? t.missing : state.state === "unavailable" ? t.offline :
      !state.attributes.mealplanner_week ? t.missing : !Array.isArray(state.attributes.meals) ? t.preparing : "";
    return html`<ha-card>${message ? html`<header><h1>${this.config.title || t.title}</h1></header><div class="body" role="status">${message}</div>` :
      this.week(state.attributes as Week)}</ha-card>${this.selected ? this.modal(this.selected) : nothing}`;
  }
}
if (!customElements.get("mealplanner-week-card")) customElements.define("mealplanner-week-card", MealPlannerCard);
if (!customElements.get(calendarName)) customElements.define(calendarName, class extends MealPlannerCard {});
const catalog = (window as Window & {customCards?: {type:string;name:string;description:string;preview:boolean}[]});
catalog.customCards ??= [];
if (!catalog.customCards.some(card => card.type === "mealplanner-week-card"))
  catalog.customCards.push({type:"mealplanner-week-card",name:"MealPlanner",description:"Today's dinner, the weekly menu and recipes.",preview:true});
