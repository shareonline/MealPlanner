import {LitElement, css, html, nothing} from "lit";
import {photoCredit} from "./photo";
import {RecipeMarkControls, recipeMarkStyles, type MarksChange} from "./recipe-marks";
import {keyed} from "lit/directives/keyed.js";
import {live} from "lit/directives/live.js";
import {html as staticHtml} from "lit/static-html.js";
import {managementName,managementTag} from "./elements";
import {addDays, label, words, type Credit, type RecipeSource} from "./model";

type Api = (request:unknown)=>Promise<unknown>;
interface Reference {name:string;url:string;ingredients:string[];method:string}
interface ScheduledEditor {id:string;revision:number;save:(version:string,body:unknown,photoToken?:string)=>Promise<void>}
interface PhotoPreview {token:string;thumbnail:string;credit:Credit|null;photoKeys?:string[];manual?:boolean}
interface Item {id:string; name?:string; startDate?:string; endDate?:string; status?:string; version:string; favorite?:boolean; isStandard?:boolean}
interface Page {items:Item[]; totalCount:number; pageNumber:number; pageSize:number; totalPages?:number; hasNextPage?:boolean; hasPreviousPage?:boolean}
interface Ingredient {name:string; quantity:number|null; unit:string; note?:string}
interface Recipe extends Item, RecipeSource {revision?:number;description:string; baseServings:number; preparationMinutes:number; cookingMinutes:number;
  difficulty:string; nutritionPerServing:Record<string,number>; estimatedCostDkkPerServing?:number|null; seasonMonths:number[];tags:string[];favorite:boolean;rating?:number;imageUrl?:string}
interface Detail {recipe:Recipe; ingredients:Ingredient[]; steps:string[]}
interface Slot {date:string; mealType:string; recipeId:string; revision?:number; servings:number; leftoverFrom?:string|null}
interface Menu extends Item {meals:Slot[]}
interface Check {name:string; ingredientKey:string; unit:string; quantity:number|null; checked:boolean}
const units=["Gram","Kilogram","Millilitre","Litre","Piece","Teaspoon","Tablespoon","Pinch","ToTaste"];
const kinds=["Breakfast","Lunch","Dinner","Snack"];
const blankRecipe=():Detail=>({recipe:{id:"",version:"",name:"",description:"",baseServings:2,preparationMinutes:10,
  cookingMinutes:15,difficulty:"Easy",nutritionPerServing:{calories:500,proteinGrams:40,carbohydrateGrams:0,fatGrams:0},seasonMonths:[],tags:[],favorite:false},
  ingredients:[{name:"",quantity:1,unit:"Piece"}],steps:[""]});

class Management extends LitElement {
  private marks=new RecipeMarkControls(this);
  constructor(){
    super();
    this.addEventListener("recipe-marks-changed",event=>{
      const {previous,recipe}=(event as CustomEvent<MarksChange>).detail;
      for(const row of [this.detail?.recipe,this.beforeProposal?.recipe,this.list?.items.find(i=>i.id===recipe.id)]){
        if(row?.id===recipe.id && row.version===previous)Object.assign(row,recipe);
      }
      this.message=this.tr("Dine valg er gemt.","Preferences saved.");
      if(!this.scheduled && ((this.filter==="favorite" && !recipe.favorite) || (this.filter==="standard" && !recipe.isStandard))){
        void this.run(()=>this.load());
      }
    });
  }
  static properties = {language:{attribute:false}, edit:{type:Boolean}, draftAi:{type:Boolean}, call:{attribute:false}, group:{state:true},
    page:{state:true}, list:{state:true}, detail:{state:true}, menu:{state:true}, busy:{state:true}, message:{state:true}, checks:{state:true},stats:{state:true}};
  language="da"; edit=false; call!:Api;
  draftAi=false;
  scheduled?:ScheduledEditor;
  private reference?:Reference;
  private beforeProposal?:Detail;
  private updateToolsOpen=false;
  private photoProposal?:PhotoPreview;
  private seenPhotoKeys=new Set<string>();
  private retryMessage="";
  private photoMode="match";
  avoidRecipe!:(name:string)=>Promise<void>;
  private group:"recipes"|"mealplans"="recipes"; private page=1; private pageSize=15; private term="";
  private filter=""; private thumbnail="";
  private list?:Page; private detail?:Detail; private menu?:Menu; private choices:Item[]=[]; private checks?:Check[];
  private stats?:Record<string,number>; private busy=false; private message=""; private failed=false;
  static styles=[recipeMarkStyles,css`:host{display:block;margin-top:1rem} *{box-sizing:border-box} form,.fields,.toolbar{display:flex;flex-wrap:wrap;gap:.65rem;align-items:end}
    label{display:grid;gap:.3rem;flex:1 1 10rem} input,select,button,textarea{font:inherit;color:inherit;background:var(--card-background-color,Canvas);
    padding:.5rem;border:1px solid var(--divider-color,#aaa);border-radius:8px;max-width:100%;min-height:40px} button{cursor:pointer}
    button[aria-pressed=true]{font-weight:bold;text-decoration:underline} textarea{min-height:5rem} fieldset{margin:.75rem 0;border:1px solid var(--divider-color,#aaa);border-radius:8px;min-width:0}
    .wide,.line{flex-basis:100%}.line{display:flex;gap:.4rem;flex-wrap:wrap;align-items:end;margin:.45rem 0}.line input{min-width:3rem}
    .results{display:grid;gap:.3rem;margin:.75rem 0}.results button{text-align:start}.primary{background:var(--accent);color:var(--on-accent)}
    .photo{max-height:210px;max-width:100%;border-radius:8px}.flags label{display:flex;align-items:center;gap:.45rem}.flags input[type=checkbox]{width:18px;min-height:18px}.results small{color:var(--secondary-text-color);display:block}
    .result{display:flex;flex-wrap:wrap;gap:6px}.result>button:first-child{flex:1;min-width:min(100%,8rem);min-height:44px;overflow-wrap:anywhere}
    .update-tools{margin:1rem 0}.update-tools summary{cursor:pointer;font-weight:600;padding:8px 0}
    .pagination{container-type:inline-size;border-top:1px solid var(--divider-color,#aaa);padding-top:.75rem}
    .page-meta,.page-links,.jump{display:flex;align-items:center;gap:.45rem;flex-wrap:wrap}
    .page-meta{justify-content:space-between;font-size:.9rem}.page-meta label{display:flex;align-items:center;gap:.5rem;flex:none}
    .page-links{margin-top:.65rem}.page-links button{min-width:42px;min-height:44px}
    .page-links [aria-current=page]{background:var(--accent);color:var(--on-accent);font-weight:700}
    .jump{margin-inline-start:auto}.jump label{display:flex;align-items:center;gap:.35rem;flex:none}.jump input{width:5em;min-height:44px}
    .wide-page{display:contents}.compact-jump{display:none}.results:focus-visible,button:focus-visible,input:focus-visible,select:focus-visible{outline:2px solid var(--accent);outline-offset:2px}
    @container(max-width:620px){.wide-page{display:none}.compact-jump{display:flex}.jump{margin:0;order:1}.page-links>button:last-of-type{order:2}.page-links{justify-content:center}.page-links button{min-width:38px}}
    [role=alert]{color:var(--error-color)}h3{margin-block:1rem .5rem}`];
  private tr(da:string,en:string){return this.language==="en"?en:da;}
  private async run(task:()=>Promise<void>){
    if(this.busy)return;this.busy=true;this.message="";this.failed=false;
    try{await task();}catch(e){this.failed=true;this.message=e instanceof Error?e.message:String(e);}finally{this.busy=false;}
  }
  private api<T>(method:string,resource:string,extra:Record<string,unknown>={}){
    return this.call({method,resource,...extra}) as Promise<T>;
  }
  protected firstUpdated(){void this.run(()=>this.scheduled ? this.openRecipe(this.scheduled.id) : this.load());}
  private async load({page=this.page,pageSize=this.pageSize,term=this.term,filter=this.filter}={}){
    const filters=this.group==="recipes"?{...(term?{search:term}:{}),...(filter?{[filter]:"true"}:{})}:{};
    for(;;){
      const result=await this.api<Page>("GET",this.group,{params:{...filters,page,pageSize}});
      const last=result.totalPages??Math.ceil(result.totalCount/pageSize);
      // Deleting the last result on a page can move the end of the library.
      if(page>Math.max(1,last)){page=Math.max(1,last);continue;}
      this.page=result.pageNumber??page;this.pageSize=result.pageSize??pageSize;
      this.term=term;this.filter=filter;this.list=result;return;
    }
  }
  private changePage(page:number,pageSize=this.pageSize){
    void this.run(async()=>{
      await this.load({page,pageSize});await this.updateComplete;
      const results=this.shadowRoot?.querySelector<HTMLElement>(".results");
      results?.focus({preventScroll:true});results?.scrollIntoView({block:"start"});
    });
  }
  private pagination(list:Page){
    const tr=this.tr.bind(this),current=this.page,size=this.pageSize,total=list.totalPages??Math.ceil(list.totalCount/size);
    if(!list.totalCount)return nothing;
    const first=(current-1)*size+1,last=first+list.items.length-1;
    const visible=new Set([1,total,current-1,current,current+1]);
    if(current<=3){visible.add(2);visible.add(3);visible.add(4);}
    if(current>=total-2){visible.add(total-1);visible.add(total-2);visible.add(total-3);}
    const pages=total<=7?Array.from({length:total},(_,i)=>i+1):[...visible].filter(p=>p>=1&&p<=total).sort((a,b)=>a-b);
    const pageWord=tr("Side","Page"), of=tr("af","of");
    const format=new Intl.NumberFormat(this.language);
    const range=first===last?format.format(first):format.format(first)+"–"+format.format(last);
    const noun=this.group==="recipes"?(list.totalCount===1?tr("opskrift","recipe"):tr("opskrifter","recipes")):
      (list.totalCount===1?tr("plan","plan"):tr("planer","plans"));
    const arrow=(direction:number,disabled:boolean)=>html`<button type="button" aria-label=${direction<0?tr("Forrige side","Previous page"):tr("Næste side","Next page")}
      ?disabled=${disabled} @click=${()=>this.changePage(current+direction)}>${direction<0?"‹":"›"}</button>`;
    return html`<nav class="pagination" aria-label=${tr("Sidevalg","Pagination")}>
      <div class="page-meta"><span role="status">${range} ${of} ${format.format(list.totalCount)} ${noun}</span>
        <label>${tr("Pr. side","Per page")}<select .value=${live(String(size))} @change=${(e:Event)=>this.changePage(1,Number((e.target as HTMLSelectElement).value))}>
          ${[15,30,60,100].map(n=>html`<option value=${n} ?selected=${n===size}>${n}</option>`)}</select></label></div>
      ${total>1?html`<div class="page-links">${arrow(-1,!(list.hasPreviousPage??current>1))}
        <span class="wide-page">${pages.map((p,i)=>html`${i>0&&p-pages[i-1]>1?html`<span aria-hidden="true">…</span>`:nothing}
          <button type="button" aria-label=${pageWord+" "+p} aria-current=${p===current?"page":nothing}
            @click=${()=>{if(p!==current)this.changePage(p);}}>${p}</button>`)}
        </span>${arrow(1,!(list.hasNextPage??current<total))}
        <form class=${"jump"+(total<=7?" compact-jump":"")} @submit=${(e:SubmitEvent)=>{e.preventDefault();
          const value=Number(new FormData(e.target as HTMLFormElement).get("page"));if(value!==current)this.changePage(value);}}>
          <label>${pageWord} ${keyed(current,html`<input type="number" inputmode="numeric" name="page" min="1" max=${total} required .value=${String(current)}>`)} ${of} ${total}</label>
          <button>${tr("Gå","Go")}</button></form></div>`:nothing}</nav>`;
  }
  private reset(){this.detail=undefined;this.thumbnail="";this.menu=undefined;this.checks=undefined;this.stats=undefined;this.reference=undefined;this.beforeProposal=undefined;this.photoProposal=undefined;}
  private async openRecipe(id:string){await this.showRecipe(await this.api<Detail>("GET","recipes/{id}",{id}));}
  private async showRecipe(detail:Detail){
    this.detail=detail;this.thumbnail="";
    this.updateToolsOpen=false;
    this.seenPhotoKeys.clear();this.retryMessage="";
    this.photoProposal=undefined;this.photoMode=detail.recipe.imageUrl?"":"match";
    if(!this.scheduled && detail.recipe.imageUrl) this.thumbnail=(await this.api<{thumbnail:string}>("GET","recipes/{id}/image",{id:detail.recipe.id})).thumbnail;
  }
  private async recipeChoices(){
    this.choices=[];
    let page=1;
    for(;;){const result=await this.api<Page>("GET","recipes",{params:{page,pageSize:100}});
      this.choices.push(...result.items);if(this.choices.length>=result.totalCount || !result.items.length)break;page++;}
  }
  private async open(item:Item){
    this.reset();
    if(this.group==="recipes"){await this.openRecipe(item.id);return;}
    const p=await this.api<Omit<Menu,"meals"> & {meals:(Slot & {recipe:{id:string;revision:number}})[]}>("GET","mealplans/{id}",{id:item.id});
    this.menu={...p,meals:p.meals.map(m=>({...m,recipeId:m.recipe.id,revision:m.recipe.revision}))};
    await this.recipeChoices();
  }
  private async removeRecord(item:Item){
    if(!window.confirm(this.tr("Slet permanent","Delete permanently")+" · "+(item.name || item.startDate)+"?"))return;
    await this.api("DELETE",this.group+"/{id}",{id:item.id,params:{version:item.version}});this.reset();await this.load();
  }
  private field(title:string,value:string|number,onInput:(v:string)=>void,type="text",required=false,min?:number){
    return html`<label>${title}<input type=${type} .value=${String(value)} ?required=${required}
      min=${min??nothing} step=${type==="number"?"any":nothing} @input=${(e:Event)=>onInput((e.target as HTMLInputElement).value)}></label>`;
  }
  private select(title:string,value:string,values:string[],onInput:(v:string)=>void,names?:string[]){
    return html`<label>${title}<select aria-label=${title} .value=${live(value)} @change=${(e:Event)=>onInput((e.target as HTMLSelectElement).value)}>
      ${values.map((v,i)=>html`<option value=${v} ?selected=${v===value}>${names?.[i]??label(words(this.language),v)}</option>`)}</select></label>`;
  }
  private async suggestPhoto(d:Detail){
    const r=d.recipe;
    this.retryMessage="";
    const preview=await this.api<PhotoPreview>("POST","recipes/{id}/image/suggest",{id:r.id,
      body:{version:r.version,draft:{...r,ingredients:d.ingredients,steps:d.steps},generate:this.photoMode==="generate",
        excludedPhotoKeys:[...this.seenPhotoKeys]}});
    this.rememberPhoto(preview);
  }
  private rememberPhoto(preview:PhotoPreview){
    for (const key of preview.photoKeys??[]) this.seenPhotoKeys.add(key);
    this.photoProposal=preview;this.retryMessage="";
  }
  private async uploadPreview(r:Recipe,file:File){
    const bitmap=await createImageBitmap(file);
    const canvas=document.createElement("canvas");
    try{
      const ratio=Math.min(1,2560/Math.max(bitmap.width,bitmap.height));
      canvas.width=Math.max(1,Math.round(bitmap.width*ratio));canvas.height=Math.max(1,Math.round(bitmap.height*ratio));
      canvas.getContext("2d")!.drawImage(bitmap,0,0,canvas.width,canvas.height);
    }finally{bitmap.close();}
    // Keep the JSON upload within Home Assistant's HTTP request limit.
    let data=canvas.toDataURL("image/jpeg",.9);
    while(data.length>900000){
      const smaller=document.createElement("canvas");smaller.width=Math.max(1,Math.floor(canvas.width*.8));smaller.height=Math.max(1,Math.floor(canvas.height*.8));
      smaller.getContext("2d")!.drawImage(canvas,0,0,smaller.width,smaller.height);
      canvas.width=smaller.width;canvas.height=smaller.height;canvas.getContext("2d")!.drawImage(smaller,0,0);
      data=canvas.toDataURL("image/jpeg",.9);
    }
    const preview=await this.api<PhotoPreview>("POST","recipes/{id}/image/preview-upload",{
      id:r.id,params:{version:r.version},file:data.split(",")[1]});
    this.rememberPhoto({...preview,manual:true});
  }
  private updateTools(d:Detail){
    const tr=this.tr.bind(this), r=d.recipe;
    return html`<details class="update-tools" ?open=${this.updateToolsOpen} @toggle=${(event:Event)=>{
      const tools=event.currentTarget as HTMLDetailsElement;
      if(tools.isConnected)this.updateToolsOpen=tools.open;
    }}><summary><ha-icon aria-hidden="true" icon="mdi:robot-outline"></ha-icon> ${tr("Opdatér fra nettet eller AI","Update from the web or AI")}</summary>
      <form @submit=${(e:SubmitEvent)=>{e.preventDefault();const form=new FormData(e.target as HTMLFormElement);
        const url=String(form.get("url")||"").trim()||null, action=(e.submitter as HTMLButtonElement)?.value;
        void this.run(async()=>{
          if(action==="photo"){
            if(!this.photoMode)this.photoMode="match";
            await this.suggestPhoto(d);return;
          }
          if(action==="source"){
            this.reference=await this.api<Reference>("POST","recipes/{id}/reference",{id:r.id,body:{url}});
            return;
          }
          const draft={...r,ingredients:d.ingredients,steps:d.steps};
          const suggested=await this.api<Recipe & Pick<Detail,"ingredients"|"steps">>("POST","recipes/{id}/suggest-update",{
            id:r.id,body:{draft,version:r.version,description:form.get("wish"),url,language:this.language}});
          this.beforeProposal=structuredClone(d);
          const notes=suggested.adaptationNotes??r.adaptationNotes??"";
          const sourceNote=url?tr("Kilde til AI-opdatering","Source for AI update")+" · "+url:"";
          this.detail={recipe:{...r,name:suggested.name,description:suggested.description,baseServings:suggested.baseServings,
            preparationMinutes:suggested.preparationMinutes,cookingMinutes:suggested.cookingMinutes,difficulty:suggested.difficulty,
            nutritionPerServing:suggested.nutritionPerServing,tags:suggested.tags,
            estimatedCostDkkPerServing:suggested.estimatedCostDkkPerServing??r.estimatedCostDkkPerServing,
            seasonMonths:suggested.seasonMonths??r.seasonMonths,
            adaptationNotes:url && !notes.includes(url)?[notes,sourceNote].filter(Boolean).join("\n"):notes},
            ingredients:suggested.ingredients,steps:suggested.steps};
          this.message=tr("AI-forslaget er klar. Gennemgå felterne og gem dine ændringer.","Review the suggested changes and save when ready.");
          if(this.photoMode && !this.photoProposal){
            try{await this.suggestPhoto(this.detail);}
            catch(e){throw Error(tr("Tekstforslaget er klar. ","The recipe draft is ready. ")+(e instanceof Error?e.message:String(e)));}
          }
        });}}>
        <label class="wide">${tr("Hvad skal AI opdatere?","What should AI update?")}<input name="wish" maxlength="2000"
          placeholder=${tr("Fx mere præcise trin og næring pr. portion","E.g. clearer steps and nutrition per serving")}></label>
        ${this.select(tr("Billede til opskriften","Recipe photo"),this.photoMode,["","match","generate"],v=>{
          this.photoMode=v;this.photoProposal=undefined;this.requestUpdate();
        },[tr("Kun tekst","Text only"),tr("Find et foto af retten på nettet","Find a photo of the dish online"),tr("Generér med billedmodel","Generate with image model")])}
        <button class="primary" value="ai">${tr("Lav AI-forslag","Suggest changes with AI")}</button>
        ${this.photoMode || r.imageUrl?html`<button value="photo">${this.photoMode?tr("Lav kun billedforslag","Suggest photo only"):
          tr("Find et andet foto","Find another photo")}</button>`:nothing}
        <label class="wide">${tr("Upload eget billede","Upload your own photo")}<input type="file" accept="image/*"
          @change=${(e:Event)=>{const el=e.target as HTMLInputElement,file=el.files?.[0];el.value="";
            if(file)void this.run(()=>this.uploadPreview(r,file));}}></label>
        <label class="wide">${tr("Opskriftslink fra en aktiv kilde","Recipe link from an enabled source")}
          <input name="url" type="url" maxlength="1000" .value=${this.reference?.url||r.sourceCredit?.url||""}></label>
        <button value="source">${tr("Hent oplysninger fra nettet","Fetch recipe information")}</button>
      </form>
      <form @submit=${(event:SubmitEvent)=>{
        event.preventDefault();
        const url=String(new FormData(event.currentTarget as HTMLFormElement).get("photoUrl")).trim();
        void this.run(async()=>{
          const preview=await this.api<PhotoPreview>("POST","recipes/{id}/image/preview-link",{id:r.id,body:{version:r.version,url}});
          this.rememberPhoto({...preview,manual:true});
        });
      }}>
        <label>${tr("Direkte billedlink","Direct photo link")}${keyed(r.id,html`<input name="photoUrl" type="url" required
          maxlength="4096" placeholder="https://…">`)}</label>
        <button>${tr("Hent billede fra link","Preview photo from link")}</button>
      </form>${this.reference?html`<section><h4><a href=${this.reference.url} target="_blank" rel="noopener">${this.reference.name}</a></h4>
        <ul>${this.reference.ingredients.map(i=>html`<li>${i}</li>`)}</ul><p style="white-space:pre-line">${this.reference.method}</p>
        <button type="button" @click=${()=>{const source=this.reference!;
          const note=tr("Fremgangsmåde hentet fra","Instructions from")+" "+source.url;
          this.beforeProposal=structuredClone(d);
          const notes=r.adaptationNotes||"";
          this.detail={...d,recipe:{...r,adaptationNotes:notes.includes(note)?notes:[notes,note].filter(Boolean).join("\n")},steps:source.method.split(/\n+/).filter(Boolean)};
          this.message=tr("Kildens trin er indsat. Gennemgå opskriften og gem.","Review the steps from the source and save.");}}>${tr("Brug kildens fremgangsmåde","Use the source instructions")}</button></section>`:nothing}</details>
      ${this.photoProposal?html`<figure><img class="photo" src=${"data:image/webp;base64,"+this.photoProposal.thumbnail}
        alt=${tr("Billedforslag til ","Proposed photo for ")+r.name}><figcaption>${this.photoProposal.credit
          ?photoCredit({imageCredit:this.photoProposal.credit},this.language==="en"):this.photoProposal.manual?tr("Dit billede","Your photo"):tr("AI-genereret billede","AI-generated image")}</figcaption>
        ${!this.photoProposal.manual && this.photoProposal.photoKeys?html`<button type="button" @click=${()=>void this.run(async()=>{
          try{await this.suggestPhoto(d);}catch(e){this.retryMessage=e instanceof Error?e.message:String(e);}
        })}>${tr("Prøv igen","Try again")}</button>`:nothing}
        ${this.retryMessage?html`<p role="alert">${this.retryMessage}</p>`:nothing}</figure>
        <button type="button" @click=${()=>{this.photoProposal=undefined;this.requestUpdate();}}>${tr("Fjern billedforslag","Discard proposed photo")}</button>`:nothing}
      ${this.photoProposal || this.beforeProposal?html`<button type="submit" class="primary" form="recipe-fields">${tr("Gem forslag på retten","Save proposal to recipe")}</button>`:nothing}
      ${this.beforeProposal?html`<button @click=${()=>{this.detail=this.beforeProposal;this.beforeProposal=undefined;this.photoProposal=undefined;this.message="";}}>${tr("Fortryd forslag","Undo suggestion")}</button>`:nothing}`;
  }
  private recipeEditor(d:Detail){
    const r=d.recipe, t=words(this.language), tr=this.tr.bind(this);
    if(!this.edit)return html`<h3>${r.name}</h3><p>${r.description}</p><ul>${d.ingredients.map(i=>html`<li>${i.name} · ${i.quantity} ${label(t,i.unit)}</li>`)}</ul><ol>${d.steps.map(s=>html`<li>${s}</li>`)}</ol>`;
    const save=async()=>{
      const body={...r,ingredients:d.ingredients,steps:d.steps};
      const photoToken=this.photoProposal?.token;
      if(this.scheduled){await this.scheduled.save(r.version,body,photoToken);return;}
      const saved=await this.api<Detail>(r.id?"PUT":"POST",r.id?"recipes/{id}":"recipes",{id:r.id,params:r.id?{version:r.version,...(photoToken?{photoToken}:{})}:{},body});
      this.beforeProposal=undefined;
      await this.showRecipe(saved);await this.load();this.message=tr("Opskriften er gemt.","Recipe saved.");
    };
    return html`<h3>${r.id?tr("Redigér opskrift","Edit recipe"):tr("Ny opskrift","New recipe")}</h3>
      ${this.scheduled?html`<p>${tr("Gemmer en ny version i biblioteket og bruger den på denne dag.","Saves a new library revision and uses it on this day.")}
        ${this.scheduled.revision!==r.revision?tr("Du redigerer den nyeste biblioteksversion. Dagen bruger en ældre version.","You are editing the latest library revision. This day uses an older revision."):nothing}</p>`:nothing}
      ${r.id?this.updateTools(d):nothing}
      ${r.id?html`<fieldset><legend>${tr("Brug i biblioteket","Library preferences")}</legend>
        ${this.marks.render(r,this.language,this.call)}
        <form class="flags" @submit=${(e:SubmitEvent)=>{e.preventDefault();const f=new FormData(e.target as HTMLFormElement);void this.run(async()=>{
          await this.marks.save(r,{rating:Number(f.get("rating"))||null},this.call);});}}>
          <label>${tr("Stjerner","Stars")}<select name="rating">${[0,1,2,3,4,5].map(i=>html`<option value=${i} ?selected=${(r.rating||0)===i}>${i||"–"}</option>`)}</select></label>
          <button>${tr("Gem bedømmelse","Save rating")}</button></form>
        ${!this.scheduled?html`<button type="button" @click=${()=>void this.run(async()=>{
          const saved=await this.api<Detail>("GET","recipes/{id}",{id:r.id});
          await this.avoidRecipe(saved.recipe.name!);
          this.message=tr("Opskriften står nu under Husstand → Fravalg.","The recipe is now listed under Household → Suggestion exclusions.");
        })}>${tr("Fravælg denne ret i forslag","Exclude this dish from suggestions")}</button>`:nothing}
      </fieldset>`:nothing}
      <form id="recipe-fields" @submit=${(e:Event)=>{e.preventDefault();void this.run(save);}}>
      ${this.field(t.recipeName,r.name||"",v=>r.name=v,"text",true)}
      <label class="wide">${tr("Beskrivelse","Description")}<textarea .value=${r.description} @input=${(e:Event)=>r.description=(e.target as HTMLTextAreaElement).value}></textarea></label>
      ${r.id || r.sourceSlug ? html`<label class="wide">${tr("Tilpasninger fra originalopskriften","Changes from the original recipe")}
        <textarea maxlength="2000" .value=${r.adaptationNotes ?? ""} @input=${(e:Event)=>r.adaptationNotes=(e.target as HTMLTextAreaElement).value}></textarea></label>` : nothing}
      ${this.field(t.servings,r.baseServings,v=>r.baseServings=Number(v),"number",true,1)}
      ${this.field(t.prep+" (min)",r.preparationMinutes,v=>r.preparationMinutes=Number(v),"number",true,0)}
      ${this.field(t.cook+" (min)",r.cookingMinutes,v=>r.cookingMinutes=Number(v),"number",true,0)}
      ${this.select(tr("Sværhedsgrad","Difficulty"),r.difficulty,["Easy","Medium","Advanced"],v=>r.difficulty=v)}
      ${(["calories","proteinGrams","carbohydrateGrams","fatGrams"] as const).map((k,i)=>this.field(
        [t.calories+" (kcal)",t.protein+" (g)",t.carbs+" (g)",t.fat+" (g)"][i],r.nutritionPerServing[k]||0,v=>r.nutritionPerServing[k]=Number(v),"number",true,0))}
      ${this.field(tr("Pris pr. portion (kr.)","Cost per serving (DKK)"),r.estimatedCostDkkPerServing??"",v=>r.estimatedCostDkkPerServing=v?Number(v):null,"number",false,0)}
      ${this.field(tr("Mærkater, adskilt med komma","Comma-separated tags"),r.tags.join(", "),v=>r.tags=v.split(",").map(x=>x.trim()).filter(Boolean))}
      ${this.field(tr("Sæsonmåneder (1–12, adskilt med komma)","Season months (1–12, comma-separated)"),r.seasonMonths.join(", "),v=>r.seasonMonths=v.split(",").filter(x=>x.trim()).map(Number))}
      <fieldset class="wide"><legend>${t.ingredients}</legend>${d.ingredients.map((i,n)=>html`<div class="line">
        ${this.field(tr("Ingrediens","Ingredient"),i.name,v=>i.name=v,"text",true)}
        ${this.field(tr("Mængde","Quantity"),i.quantity??"",v=>i.quantity=v?Number(v):null,"number",i.unit!=="ToTaste",0.0001)}
        ${this.select(tr("Enhed","Unit"),i.unit,units,v=>{i.unit=v;if(v==="ToTaste")i.quantity=null;this.requestUpdate();})}
        ${this.field(tr("Note","Note"),i.note||"",v=>i.note=v)}
        <button type="button" ?disabled=${d.ingredients.length===1} @click=${()=>{d.ingredients.splice(n,1);this.requestUpdate();}}>${tr("Fjern","Remove")}</button></div>`)}
        <button type="button" @click=${()=>{d.ingredients.push({name:"",unit:"Piece",quantity:1});this.requestUpdate();}}>${tr("Tilføj ingrediens","Add ingredient")}</button></fieldset>
      <label class="wide">${tr("Fremgangsmåde · ét trin pr. linje","Method · one step per line")}<textarea required .value=${d.steps.join("\n")}
        @input=${(e:Event)=>d.steps=(e.target as HTMLTextAreaElement).value.split("\n")}></textarea></label>
      <button class="primary">${this.scheduled?tr("Gem for denne dag og i biblioteket","Save for this day and in the library"):tr("Gem opskrift","Save recipe")}</button></form>
      ${r.id&&!this.scheduled?html`${r.imageUrl?html`<button @click=${()=>void this.run(async()=>{
          if(!confirm(tr("Fjern billedet?","Remove photo?")))return;
          const saved=await this.api<{version:string}>("DELETE","recipes/{id}/image",{id:r.id,params:{version:r.version}});
          for(const row of [r,this.beforeProposal?.recipe])if(row)Object.assign(row,{version:saved.version,imageUrl:null,imageCredit:null});
          this.thumbnail="";this.message=tr("Billedet er fjernet.","Photo removed.");
        })}>${tr("Fjern billede","Remove photo")}</button>`:nothing}
        <button @click=${()=>void this.run(()=>this.removeRecord(r))}>${tr("Slet opskrift","Delete recipe")}</button>`:nothing}`;
  }
  private newSlot(date:string):Slot{return {date,mealType:"Dinner",recipeId:this.choices[0]?.id||"",servings:2};}
  private planEditor(p:Menu){
    const tr=this.tr.bind(this);
    return html`<h3>${tr("Redigér plan","Edit plan")}</h3><form @submit=${(e:Event)=>{e.preventDefault();void this.run(async()=>{
      const saved=await this.api<Item>(p.id?"PUT":"POST",p.id?"mealplans/{id}":"mealplans",{id:p.id,params:p.id?{version:p.version}:{},body:p});
      await this.open(saved);await this.load();this.message=tr("Planen er gemt.","Plan saved.");});}}>
      ${this.field(tr("Fra","From"),p.startDate!,v=>p.startDate=v,"date",true)}
      ${this.field(tr("Til","To"),p.endDate!,v=>p.endDate=v,"date",true)}
      ${this.select(tr("Status","Status"),p.status!,["Draft","Published"],v=>p.status=v,[tr("Udkast","Draft"),tr("Udgivet","Published")])}
      ${p.meals.map((m,i)=>html`<fieldset class="line"><legend>${i+1}</legend>
        ${this.field(tr("Dato","Date"),m.date,v=>m.date=v,"date",true)}
        ${this.select(tr("Måltid","Meal"),m.mealType,kinds,v=>m.mealType=v)}
        ${this.select(tr("Ret","Dish"),m.recipeId,this.choices.map(r=>r.id),v=>{m.recipeId=v;m.revision=undefined;},this.choices.map(r=>r.name||r.id))}
        ${this.field(tr("Portioner","Servings"),m.servings,v=>m.servings=Number(v),"number",true,1)}
        ${this.field(tr("Rester fra (valgfri)","Leftovers from (optional)"),m.leftoverFrom||"",v=>m.leftoverFrom=v||null,"date")}
        <button type="button" @click=${()=>{p.meals.splice(i,1);this.requestUpdate();}}>${tr("Fjern","Remove")}</button></fieldset>`)}
      <button type="button" @click=${()=>{p.meals.push(this.newSlot(p.startDate!));this.requestUpdate();}}>${tr("Tilføj måltid","Add meal")}</button>
      <button class="primary">${tr("Gem plan","Save plan")}</button></form>
      ${p.id?html`<div class="toolbar"><button @click=${()=>void this.run(async()=>{this.checks=await this.api("GET","mealplans/{id}/shopping-list",{id:p.id});})}>${tr("Indkøbsliste","Shopping list")}</button>
      ${p.status==="Draft"?html`<button @click=${()=>void this.run(async()=>{await this.api("POST","mealplans/{id}/publish",{id:p.id,params:{version:p.version}});await this.open(p);await this.load();})}>${tr("Udgiv plan","Publish plan")}</button>`:nothing}
      <button @click=${()=>void this.run(()=>this.removeRecord(p))}>${tr("Slet plan","Delete plan")}</button></div>`:nothing}
      ${this.checks?.map(c=>html`<label><span><input type="checkbox" .checked=${c.checked} @change=${(e:Event)=>void this.run(async()=>{
        const el=e.target as HTMLInputElement;try{await this.api("PUT","mealplans/{id}/shopping-list",{id:p.id,params:{version:p.version},body:{...c,checked:el.checked}});c.checked=el.checked;}finally{el.checked=c.checked;}
      })}> ${c.name} · ${c.quantity} ${label(words(this.language),c.unit)}</span></label>`)}`;
  }
  protected render(){
    const tr=this.tr.bind(this),rec=this.group==="recipes", today=new Date().toLocaleDateString("sv-SE");
    const feedback=this.message||this.busy?html`<p role=${this.failed?"alert":"status"}>${this.busy?words(this.language).working:this.message}</p>`:nothing;
    if(this.scheduled)return html`${feedback}<fieldset ?disabled=${this.busy}>${this.detail?keyed(this.detail,this.recipeEditor(this.detail)):nothing}</fieldset>`;
    return html`<fieldset ?disabled=${this.busy}><legend>${tr("Opskrifter og planer","Recipes and plans")}</legend>
      <div class="toolbar">${(["recipes","mealplans"] as const).map(g=>html`<button aria-pressed=${g===this.group} @click=${()=>void this.run(async()=>{
        this.group=g;this.list=undefined;this.term="";this.page=1;this.reset();await this.load();})}>${g==="recipes"?tr("Bibliotek","Library"):tr("Alle planer","All plans")}</button>`)}
      ${(!rec||this.edit)?html`<button @click=${()=>void this.run(async()=>{this.reset();if(rec)this.detail=blankRecipe();else{await this.recipeChoices();this.menu={id:"",version:"",startDate:today,endDate:addDays(today,6),status:"Draft",meals:[this.newSlot(today)]};}})}>
        ${rec?tr("Ny opskrift","New recipe"):tr("Ny plan","New plan")}</button>`:nothing}</div>
      ${this.detail || this.menu ? html`<button @click=${()=>this.reset()}>‹ ${tr("Tilbage til listen","Back to list")}</button>
        ${this.detail?html`${this.thumbnail?html`<figure><img class="photo" src=${"data:image/webp;base64,"+this.thumbnail} alt=${this.detail.recipe.name||""}></figure>`:nothing}
          ${photoCredit(this.detail.recipe,this.language.startsWith("en"),!this.edit)}
          ${keyed(this.detail,this.recipeEditor(this.detail))}`:this.planEditor(this.menu!)}`:html`
      ${rec?html`<form @submit=${(e:SubmitEvent)=>{e.preventDefault();const term=String(new FormData(e.target as HTMLFormElement).get("q")).trim();void this.run(()=>this.load({page:1,term}));}}>
        <label>${tr("Søg i biblioteket","Search library")}<input type="search" name="q" .value=${this.term}></label>
        ${this.select(tr("Vis","Show"),this.filter,["","favorite","standard"],v=>{void this.run(()=>this.load({page:1,filter:v}));},
          [tr("Alle opskrifter","All recipes"),tr("Favoritter","Favorites"),tr("Standardopskrifter","Standard recipes")])}<button>${tr("Søg","Search")}</button></form>
      ${this.edit?html`<form @submit=${(e:SubmitEvent)=>{e.preventDefault();const description=String(new FormData(e.target as HTMLFormElement).get("brief"));
        void this.run(async()=>{const saved=await this.api<Detail>("POST","recipes/discover",{body:{description:(this.language==="da"?"Skriv på dansk. ":"Write in English. ")+description}});
        await this.showRecipe(saved);await this.load();this.message=tr("Opskrift og billede er gemt. Markér Standardopskrift for at bruge retten i biblioteksuger.","Recipe and photo saved. Mark it as standard to use it in library weeks.");});}}>
        <label>${tr("Ønske til en ny AI-opskrift","Request an AI recipe")}<input name="brief" maxlength="1960" required></label><button>${tr("Find og gem opskrift med billede","Find and save a recipe with a photo")}</button></form>`:nothing}`:html`
      <form @submit=${(e:SubmitEvent)=>{e.preventDefault();const f=new FormData(e.target as HTMLFormElement);void this.run(async()=>{
        const startDate=String(f.get("from")),end=String(f.get("to"));if(end<startDate)throw Error(tr("Slutdato skal følge startdato.","Check the date range."));
        if((e.submitter as HTMLButtonElement)?.value==="stats"){this.stats=await this.api("GET","mealplans/statistics",{params:{from:startDate,to:end}});return;}
        const days=Math.round((Date.parse(end)-Date.parse(startDate))/86400000)+1;
        const p=await this.api<Item>("POST","mealplans/generate",{body:{startDate,days,reuseLeftovers:f.has("leftovers"),useAi:(e.submitter as HTMLButtonElement)?.value==="ai",budgetDkk:f.get("budget")?Number(f.get("budget")):null}});await this.open(p);await this.load();
      });}}><label>${tr("Fra","From")}<input name="from" type="date" required .value=${today}></label><label>${tr("Til","To")}<input name="to" type="date" required .value=${addDays(today,6)}></label>
      <label>${tr("Budget (kr.)","Budget (DKK)")}<input name="budget" type="number" step=".01" min="0"></label>
      <label><input name="leftovers" type="checkbox">${tr("Brug rester","Use leftovers")}</label>
      <button value="draft" class="primary">${tr("Lav udkast fra biblioteket","Create draft from library")}</button>
      ${this.draftAi?html`<button value="ai"><ha-icon aria-hidden="true" icon="mdi:robot-outline"></ha-icon> ${tr("Lad AI vælge fra biblioteket","Let AI pick from the library")}</button>`:nothing}
      <button value="stats">${tr("Vis statistik","Show statistics")}</button></form>
      ${this.stats?html`<p>${this.stats.meals} ${tr("måltider","meals")} · ${this.stats.servings} ${tr("portioner","servings")} · ${this.stats.averageCaloriesPerServing??"–"} kcal · ${this.stats.estimatedCostDkk??"–"} kr.</p>`:nothing}`}
      <div class="results" role="region" tabindex="-1" aria-label=${tr("Resultater","Results")}>${this.list?.items.map(i=>html`<div class="result"><button @click=${()=>void this.run(()=>this.open(i))}>${i.name||[i.startDate,i.endDate].join(" – ")} ${i.status==="Draft"?tr("· Udkast","· Draft"):""}
        ${rec&&!this.edit?html`<small>${[i.favorite?tr("★ Favorit","★ Favorite"):"",i.isStandard?tr("Standardret","Standard dish"):""].filter(Boolean).join(" · ")}</small>`:nothing}</button>
        ${rec&&this.edit?this.marks.render(i,this.language,this.call,true):nothing}
        ${rec&&this.edit?html`<button aria-label=${tr("Slet ","Delete ")+i.name} @click=${()=>void this.run(()=>this.removeRecord(i))}>${tr("Slet","Delete")}</button>`:nothing}</div>`)}</div>
      ${this.list && !this.list.items.length?html`<p role="status">${tr("Ingen resultater","No results")}</p>`:nothing}
      ${this.list?this.pagination(this.list):nothing}`}
    </fieldset>${feedback}`;
  }
}
if(!customElements.get(managementName))customElements.define(managementName,Management);
export function managementView(language:string,edit:boolean,draftAi:boolean,call:Api,avoidRecipe:(name:string)=>Promise<void>) {
  return staticHtml`<${managementTag} .language=${language} .edit=${edit} .draftAi=${draftAi} .call=${call} .avoidRecipe=${avoidRecipe}></${managementTag}>`;
}
export function scheduledEditor(language:string,call:Api,scheduled:ScheduledEditor){
  return staticHtml`<${managementTag} .language=${language} .edit=${true} .call=${call} .scheduled=${scheduled}></${managementTag}>`;
}

