import {LitElement, html, nothing} from "lit";
import {html as staticHtml, unsafeStatic} from "lit/static-html.js";
import {version} from "../../../custom_components/mealplanner/manifest.json";
import type {Household, Translate} from "./kitchen-forms";

const name = "mealplanner-sources-" + version.replaceAll(".", "-");
const tag = unsafeStatic(name);
const names:Record<string,string> = {"mummum.dk":"Mummum","foodhero.org":"Food Hero","makebetterfood.com":"Make Better Food",
  "arla.dk":"Arla","gourministeriet.dk":"Gourministeriet"};

export class RecipeSourceEditor extends LitElement {
  static properties = {household:{attribute:false},tr:{attribute:false}};
  declare household:Household;
  declare tr:Translate;
  private hosts:string[] = [];
  private disabled = new Set<string>();
  protected createRenderRoot(){return this;}
  protected willUpdate(changed:Map<PropertyKey,unknown>){
    if(changed.has("household")){
      this.hosts = [...this.household.recipeSources ?? []];
      this.disabled = new Set(this.household.disabledRecipeSources);
    }
  }
  get selection(){return {recipeSources:this.hosts,disabledRecipeSources:[...this.disabled]};}
  private move(index:number,offset:number){
    const target=index+offset;
    [this.hosts[index],this.hosts[target]]=[this.hosts[target],this.hosts[index]];
    this.requestUpdate();
    void this.updateComplete.then(()=>this.querySelector<HTMLButtonElement>(`[data-move="${target}:${offset}"]:enabled`)?.focus());
  }
  private add(){
    const input=this.querySelector<HTMLInputElement>("input[type=text]")!;
    const raw=input.value.trim();
    try {
      const url=new URL(raw.includes("://")?raw:"https://"+raw);
      const host=url.hostname.replace(/^www\./,"");
      const recipeIndex=host==="arla.dk" && /^\/opskrifter\/?$/.test(url.pathname);
      if(url.protocol!=="https:" || url.port || url.username || url.password || (url.pathname!=="/" && !recipeIndex) || url.search || url.hash ||
        !/^[a-z0-9.-]+\.[a-z]+$/.test(host) || host.length>200 || this.hosts.includes(host)) throw Error();
      this.hosts.push(host); input.value=""; this.requestUpdate();
    } catch {input.setCustomValidity(this.tr("Indtast et nyt domæne, fx madblog.dk.","Enter a new domain such as foodblog.com."));input.reportValidity();}
  }
  protected render(){
    const tr=this.tr;
    return html`<fieldset class="source-list"><legend>${tr("Opskriftskilder","Recipe sources")}</legend>
      <p>${tr("AI søger fra toppen. Slå en kilde fra for at springe den over.","AI searches from the top. Switch off a source to skip it.")}</p>
      <ol>${this.hosts.map((host,i)=>html`<li><label><input type="checkbox" .checked=${!this.disabled.has(host)} @change=${(e:Event)=>{
        if((e.target as HTMLInputElement).checked)this.disabled.delete(host);else this.disabled.add(host);
        this.requestUpdate();
      }}>${names[host]??host}</label>
        <button type="button" data-move=${i+":-1"} aria-label=${tr("Flyt op","Move up")+" · "+host} ?disabled=${i===0} @click=${()=>this.move(i,-1)}>↑</button>
        <button type="button" data-move=${i+":1"} aria-label=${tr("Flyt ned","Move down")+" · "+host} ?disabled=${i===this.hosts.length-1} @click=${()=>this.move(i,1)}>↓</button>
        ${this.household.builtInRecipeSources?.includes(host)?nothing:html`<button type="button" aria-label=${tr("Fjern","Remove")+" · "+host} @click=${()=>{
          this.hosts.splice(i,1);this.disabled.delete(host);this.requestUpdate();
        }}>${tr("Fjern","Remove")}</button>`}</li>`)}</ol>
      <label>${tr("Ny opskriftskilde","New recipe source")}<input type="text" inputmode="url" placeholder="madblog.dk" @input=${(e:Event)=>(e.target as HTMLInputElement).setCustomValidity("")}
        @keydown=${(e:KeyboardEvent)=>{if(e.key==="Enter"){e.preventDefault();this.add();}}}></label>
      <button type="button" ?disabled=${this.hosts.length>=30} @click=${()=>this.add()}>${tr("Tilføj kilde","Add source")}</button>
      <small>${tr("MealPlanner finder opskrifter via sidens opskriftsliste eller links på forsiden.","MealPlanner finds recipes through the site's recipe index or links on its homepage.")}</small>
    </fieldset>`;
  }
}
customElements.define(name,RecipeSourceEditor);
export const sourceEditor=(s:Household,tr:Translate)=>staticHtml`<${tag} data-source-editor .household=${s} .tr=${tr}></${tag}>`;
