import {LitElement, css, html, nothing} from "lit";
import type {CardConfig, Hass} from "./model";
import {plannerLanguage, weekEntities, words} from "./model";

class WeekEditor extends LitElement {
  static properties = {hass:{attribute:false}, config:{state:true}};
  declare hass: Hass;
  private config?: CardConfig;
  setConfig(value: CardConfig) { this.config = {...value}; }
  private change(key: keyof CardConfig, value: string | number | boolean) {
    this.config = {...this.config!, [key]:value};
    this.dispatchEvent(new CustomEvent("config-changed",{detail:{config:this.config},bubbles:true,composed:true}));
  }
  static styles = css`
    :host {display:grid;gap:12px;padding:8px 0;color:var(--primary-text-color)}
    label {display:grid;gap:4px}select,input {font:inherit;color:inherit;background:var(--card-background-color);border:1px solid var(--divider-color);
      border-radius:6px;padding:6px}.toggles {display:grid;grid-template-columns:repeat(2,minmax(0,1fr));gap:8px}
    .toggles label {display:flex;align-items:center;gap:6px}
  `;
  protected render() {
    if (!this.config || !this.hass) return nothing;
    const cfg = this.config, t = words(plannerLanguage());
    const keys = ["show_images","show_calories","show_protein","show_cooking_time","show_recipe_dialog","highlight_today"] as const;
    const entities = new Set([cfg.entity,...weekEntities(this.hass)].filter(Boolean));
    return html`<label>${t.entity}<select @change=${(e:Event) => this.change("entity",(e.target as HTMLSelectElement).value)}>
      ${[...entities].map(id => html`<option value=${id} ?selected=${id === cfg.entity}>${this.hass.states[id]?.attributes.friendly_name || id} · ${id}</option>`)}</select></label>
      <label>${t.heading}<input .value=${cfg.title || ""} placeholder=${t.title} @input=${(e:Event) => this.change("title",(e.target as HTMLInputElement).value)}></label>
      <label>${t.layout}<select @change=${(e:Event) => this.change("layout",(e.target as HTMLSelectElement).value)}>
        <option value="table" ?selected=${cfg.layout !== "grid"}>${t.table}</option><option value="grid" ?selected=${cfg.layout === "grid"}>${t.grid}</option></select></label>
      ${cfg.layout === "grid" ? html`<label>${t.columns}<select @change=${(e:Event) => this.change("columns",Number((e.target as HTMLSelectElement).value))}>
        ${[1,2,3,4].map(n => html`<option ?selected=${(cfg.columns ?? 2) === n}>${n}</option>`)}</select></label>` : nothing}
      <div class="toggles">${keys.map(k => html`<label><input type="checkbox" .checked=${cfg[k] !== false}
        @change=${(e:Event) => this.change(k,(e.target as HTMLInputElement).checked)}>${t[k]}</label>`)}</div>`;
  }
}
if (!customElements.get("mealplanner-week-editor")) customElements.define("mealplanner-week-editor",WeekEditor);
