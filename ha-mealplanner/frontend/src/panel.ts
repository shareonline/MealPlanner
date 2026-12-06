import {LitElement, css, html, nothing} from "lit";
import {html as staticHtml} from "lit/static-html.js";
import {panelName, workspaceTag} from "./elements";
import "./workspace";
import {repeat} from "lit/directives/repeat.js";
import {plannerLanguage, weekEntities, words} from "./model";
import type {Hass} from "./model";

class MealPlannerPanel extends LitElement {
  static properties = {hass: {attribute: false}, narrow: {type: Boolean}, language: {state: true}};
  private language?:string;
  hass?: Hass;
  narrow = false;

  static styles = css`
    :host { display: block; height: 100%; overflow: auto; color: var(--primary-text-color); }
    header { display: flex; align-items: center; gap: 12px; min-height: 56px; padding: 0 16px;
      background: var(--app-header-background-color); color: var(--app-header-text-color); font-size: 20px; }
    main {box-sizing:border-box;display:grid;grid-template-columns:minmax(0,1fr);gap:24px;
      width:100%;max-width:2100px;margin:auto;padding:clamp(10px,2.1%,42px)}
    select {margin-inline-start:auto;color:inherit;background:var(--card-background-color);border:1px solid var(--divider-color);
      border-radius:8px;font:inherit;font-size:.85rem;padding:6px}
  `;

  protected render() {
    if (!this.hass) return nothing;
    const entities = weekEntities(this.hass).sort();
    const language = this.language || plannerLanguage(this.hass.states[entities[0]]?.attributes.mealplanner_language);
    const hass: Hass = Object.assign(Object.create(this.hass), {language});
    return html`<header><ha-menu-button .hass=${this.hass} .narrow=${this.narrow}></ha-menu-button>MealPlanner
      <select aria-label=${language === "da" ? "Sprog" : "Language"} @change=${(e:Event) => {
        this.language = (e.target as HTMLSelectElement).value;
        localStorage.setItem("mealplanner-language", this.language);
      }}><option value="da" ?selected=${language === "da"}>Dansk</option><option value="en" ?selected=${language === "en"}>English</option></select></header>
      <main>${entities.length ? repeat(entities, entity => entity, entity => {
        const title = entities.length > 1 ? hass.states[entity].attributes.friendly_name || entity : undefined;
        return staticHtml`<${workspaceTag} .entity=${entity} .heading=${title} .hass=${hass}></${workspaceTag}>`;
      }) : html`<p role="status">${words(hass.language).noWeek}</p>`}</main>`;
  }
}

if (!customElements.get(panelName)) customElements.define(panelName, MealPlannerPanel);
