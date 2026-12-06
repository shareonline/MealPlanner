import {LitElement, css, html, nothing} from "lit";
import type {Hass, RecipeSource} from "./model";

export function photoCredit(recipe:RecipeSource, english:boolean, showNotes = true) {
  const credit = recipe.sourceCredit ?? (recipe.sourceSlug && /^[a-z0-9-]+$/.test(recipe.sourceSlug)
    ? {name:"Food Hero",url:"https://foodhero.org/recipes/"+recipe.sourceSlug,license:"",licenseUrl:""} : undefined);
  if (!credit?.url.startsWith("https://")) return nothing;
  return html`<a href=${credit.url} target="_blank" rel="noopener">${english?"Original recipe and photo from":"Originalopskrift og foto fra"} ${credit.name}</a>
    ${credit.licenseUrl?.startsWith("https://") ? html` · <a href=${credit.licenseUrl} target="_blank" rel="noopener license">${credit.license}</a>` : nothing}
    ${showNotes && recipe.adaptationNotes?.trim() ? html`<p><strong>${english?"Adaptations":"Tilpasninger"}</strong> · ${recipe.adaptationNotes}</p>` : nothing}`;
}

export class MealPhoto extends LitElement {
  static properties = {path:{}, version:{}, alt:{}, url:{state:true}};
  declare path: string; declare version: string; declare alt: string;
  hass!: Hass;
  private url = "";
  private controller?: AbortController;
  private current = "";

  static styles = css`
    :host {display:block;position:relative;overflow:hidden;background:var(--mp-wash);color:var(--mp-accent)}
    .placeholder,img {position:absolute;inset:0;width:100%;height:100%}
    .placeholder {display:grid;place-items:center;background:radial-gradient(ellipse at 70% 0%,var(--mp-tint),transparent 75%)}
    ha-icon {--mdc-icon-size:clamp(22px,6cqi,50px);opacity:.7}
    img {object-fit:cover}
  `;

  connectedCallback() { super.connectedCallback(); this.requestUpdate(); }
  disconnectedCallback() { super.disconnectedCallback(); this.clear(); }
  private clear() {
    this.controller?.abort();
    if (this.url) URL.revokeObjectURL(this.url);
    this.url = ""; this.current = "";
  }
  protected updated() {
    const key = this.path + "|" + this.version;
    if (!this.isConnected || key === this.current) return;
    this.clear(); this.current = key;
    if (this.path) void this.load();
  }
  private async load() {
    const controller = this.controller = new AbortController();
    try {
      const response = await this.hass.fetchWithAuth(this.path, {signal:controller.signal});
      if (!response.ok) return;
      const blob = await response.blob();
      if (!controller.signal.aborted && blob.type === "image/webp") {
        this.url = URL.createObjectURL(blob);
        this.requestUpdate();
      }
    } catch { /* Missing and unavailable photos retain the dish placeholder. */ }
  }
  protected render() {
    return html`<span class="placeholder" aria-hidden="true"><ha-icon icon="mdi:silverware-fork-knife"></ha-icon></span>
      ${this.url ? html`<img src=${this.url} alt=${this.alt || ""} @error=${() => { URL.revokeObjectURL(this.url); this.url=""; this.requestUpdate(); }}>` : nothing}`;
  }
}
if (!customElements.get("mealplanner-photo")) customElements.define("mealplanner-photo", MealPhoto);
