import {css, html, LitElement, nothing} from "lit";

export interface RecipeMarks {
  id:string; version:string; favorite?:boolean; isStandard?:boolean; rating?:number|null; name?:string;
}
type Mark = "favorite"|"isStandard";
type Write = (request:unknown)=>Promise<unknown>;
export interface MarksChange {previous:string; recipe:RecipeMarks}

// Keep repeated appearances of a dish in sync while HA refreshes the week sensor.
export class RecipeMarkControls {
  private saved=new Map<string,{versions:Set<string>;value:RecipeMarks}>();
  private pending=new Set<string>();
  private errors=new Map<string,string>();

  constructor(private host:LitElement){
    host.addEventListener("recipe-marks-changed",event=>{
      const {previous,recipe}= (event as CustomEvent<MarksChange>).detail;
      const last=this.saved.get(recipe.id);
      const versions=last?.value.version===previous?last.versions:new Set<string>();
      versions.add(previous);
      this.saved.set(recipe.id,{versions,value:recipe});
      this.errors.delete(recipe.id);
      host.requestUpdate();
    });
  }
  current<T extends RecipeMarks>(recipe:T):T{
    const saved=this.saved.get(recipe.id);
    return saved?.versions.has(recipe.version)?{...recipe,...saved.value}:recipe;
  }
  async save(recipe:RecipeMarks,change:Partial<Pick<RecipeMarks,Mark|"rating">>,write:Write){
    if(this.pending.has(recipe.id))return;
    this.pending.add(recipe.id);this.errors.delete(recipe.id);this.host.requestUpdate();
    try{
      const body={favorite:!!recipe.favorite,isStandard:!!recipe.isStandard,rating:recipe.rating??null,...change};
      const response=await write({method:"PUT",resource:"recipes/{id}/feedback",id:recipe.id,params:{version:recipe.version},body}) as {recipe:RecipeMarks};
      const {id,version,favorite,isStandard,rating}=response.recipe;
      this.host.dispatchEvent(new CustomEvent<MarksChange>("recipe-marks-changed",{
        detail:{previous:recipe.version,recipe:{id,version,favorite,isStandard,rating}},bubbles:true,composed:true}));
    }catch(e){this.errors.set(recipe.id,e instanceof Error?e.message:String(e));}
    finally{this.pending.delete(recipe.id);this.host.requestUpdate();}
  }
  render(raw:RecipeMarks,language:string,write:Write,compact=false){
    const recipe=this.current(raw), en=language.startsWith("en"),error=this.errors.get(recipe.id);
    if(typeof recipe.favorite!=="boolean" || typeof recipe.isStandard!=="boolean")return nothing;
    const button=(field:Mark,label:string,title:string,on:string,off:string)=>html`
      <button type="button" class="recipe-mark" aria-pressed=${!!recipe[field]} title=${title}
        aria-label=${compact?label+" · "+recipe.name:label} ?disabled=${this.pending.has(recipe.id)}
        @click=${()=>this.save(recipe,{[field]:!recipe[field]},write)}>
        <ha-icon aria-hidden="true" icon=${recipe[field]?on:off}></ha-icon>${compact?nothing:html`<span>${label}
          ${field==="isStandard"?html`<small>${en?"Suggest more often":"Foreslå oftere"}</small>`:nothing}</span>`}</button>`;
    return html`<span class="recipe-marks">
      ${button("favorite",en?"Favorite":"Favorit",en?"Save as a favorite":"Markér som favorit","mdi:star","mdi:star-outline")}
      ${button("isStandard",en?"Standard dish":"Standardret",en?"Suggest more often in library plans":"Foreslå oftere i biblioteksuger","mdi:repeat-variant","mdi:repeat")}
      ${error?html`<small role="alert">${error}</small>`:nothing}</span>`;
  }
}
export const recipeMarkStyles=css`
  .recipe-marks{display:inline-flex;align-items:center;gap:4px;flex-wrap:wrap;margin:3px 0}
  .recipe-marks button.recipe-mark{display:inline-flex;align-items:center;justify-content:center;gap:6px;min-width:42px;min-height:42px;
    padding:5px 9px;border:1px solid var(--divider-color,#8886);border-radius:8px;font:inherit;font-size:.875rem;cursor:pointer;background:transparent;color:inherit}
  .recipe-marks button.recipe-mark[aria-pressed=true]{color:var(--mp-accent,var(--accent,var(--primary-color)));font-weight:650;
    background:var(--mp-wash,var(--secondary-background-color));border-color:currentColor}
  .recipe-marks ha-icon{--mdc-icon-size:20px}.recipe-mark span{text-align:start;line-height:1.2}
  .recipe-mark small{display:block;font-weight:400;font-size:.75rem}.recipe-marks small[role=alert]{flex-basis:100%}
`;
