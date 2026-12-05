import {LitElement, css, html, nothing} from "lit";
import {guard} from "lit/directives/guard.js";
import {repeat} from "lit/directives/repeat.js";
import {weekEntities, words} from "./model";
import type {Hass} from "./model";

class MealPlannerPanel extends LitElement {
  static properties = {hass: {attribute: false}, narrow: {type: Boolean}};
  hass?: Hass;
  narrow = false;

  static styles = css`
    :host { display: block; height: 100%; overflow: auto; color: var(--primary-text-color); }
    header { display: flex; align-items: center; gap: 12px; min-height: 56px; padding: 0 16px;
      background: var(--app-header-background-color); color: var(--app-header-text-color); font-size: 20px; }
    main { display: grid; gap: 16px; max-width: 900px; margin: auto; padding: 16px; }
  `;

  protected render() {
    const hass = this.hass;
    if (!hass) return nothing;
    const entities = weekEntities(hass).sort();
    return html`<header><ha-menu-button .hass=${hass} .narrow=${this.narrow}></ha-menu-button>MealPlanner</header>
      <main>${entities.length ? repeat(entities, entity => entity, entity => {
        const title = entities.length > 1 ? hass.states[entity].attributes.friendly_name || entity : undefined;
        // Keep the card configuration stable so live state updates preserve an open recipe.
        return html`<mealplanner-week-card
          .cardConfig=${guard([entity, title], () => ({type: "custom:mealplanner-week-card", entity, title}))}
          .hass=${hass}></mealplanner-week-card>`;
      }) : html`<p role="status">${words(hass.language).noWeek}</p>`}</main>`;
  }
}

if (!customElements.get("mealplanner-panel")) customElements.define("mealplanner-panel", MealPlannerPanel);
