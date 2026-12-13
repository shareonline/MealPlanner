import assert from "node:assert/strict";
import {createServer} from "node:http";
import {readFile} from "node:fs/promises";
import {after, before, test} from "node:test";
import {chromium} from "playwright";

const bundle = await readFile(new URL("../../../custom_components/mealplanner/www/mealplanner-card.js",import.meta.url));
const manifest = JSON.parse(await readFile(new URL("../../../custom_components/mealplanner/manifest.json",import.meta.url)));
const suffix = manifest.version.replaceAll(".", "-");
const panelName = "mealplanner-panel-" + suffix;
const calendarName = "mealplanner-calendar-" + suffix;
const previousBundle = process.env.MEALPLANNER_TEST_PREVIOUS_BUNDLE
  ? await readFile(process.env.MEALPLANNER_TEST_PREVIOUS_BUNDLE)
  : 'for (const name of ["mealplanner-panel","mealplanner-workspace","mealplanner-week-card"]) customElements.define(name, class extends HTMLElement {});';
const image = Buffer.from("UklGRjAAAABXRUJQVlA4ICQAAABwAQCdASoQAAwAAUAmJYwCdAIigAD+8U2tcXNkRRYYTA7AAAA=","base64");
let browser, server, origin, requests = [], failRecipe = false;
before(async () => {
  server = createServer((req,res) => {
    if (req.url === "/upgrade") return res.end("<!doctype html><title>Upgrade</title>");
    if (req.url === "/previous.js") { res.setHeader("Content-Type","text/javascript"); return res.end(previousBundle); }
    if (req.url === "/card.js") { res.setHeader("Content-Type","text/javascript"); return res.end(bundle); }
    if (req.url.startsWith("/api/mealplanner/")) {
      requests.push(req.url);
      if (req.headers.authorization !== "Bearer test-ha-session") {res.writeHead(401); return res.end();}
      if (req.url.endsWith("/recipe")) {
        if (failRecipe) {res.writeHead(502); return res.end();}
        res.setHeader("Content-Type","application/json");
        return res.end(JSON.stringify({recipe:{name:"Supper",description:"A winter dinner",baseServings:2,preparationMinutes:10,
          sourceSlug:"winter-dinner",adaptationNotes:req.url.endsWith("/2/recipe")?"Kartoflerne er omregnet fra pund til gram.":null,
          cookingMinutes:15,difficulty:"Easy",tags:[],nutritionPerServing:{calories:500,proteinGrams:40,carbohydrateGrams:50,fatGrams:10}},
          ingredients:[{name:"Kartofler",quantity:250,unit:"Gram"},{name:"Salt",quantity:null,unit:"ToTaste"}],steps:["Cook and serve."]}));
      }
      res.setHeader("Content-Type","image/webp"); return res.end(image);
    }
    res.setHeader("Content-Type","text/html");
    res.end('<!doctype html><meta name="viewport" content="width=device-width, initial-scale=1"><script type="module" src="/card.js"></script><mealplanner-week-card></mealplanner-week-card>');
  });
  await new Promise(resolve => server.listen(0,"127.0.0.1",resolve));
  origin = "http://127.0.0.1:" + server.address().port;
  browser = await chromium.launch({executablePath:process.env.CHROMIUM_PATH || undefined});
});
after(async () => {await browser?.close(); await new Promise(resolve => server?.close(resolve));});

async function setup(width, config = {}) {
  const page = await browser.newPage({viewport:{width,height:900}});
  await page.goto(origin);
  await page.evaluate(async ({config, panelName}) => {
    window.panelName = panelName;
    await customElements.whenDefined("mealplanner-week-card");
    const card = document.querySelector("mealplanner-week-card");
    const meal = {date:"2026-12-05",type:"Dinner",id:"a35f59ad-e075-4688-9d4c-9a4f158c6dd5",revision:2,version:"v1",image:true,
      name:"Svinemørbrad med hasselbackkartofler",description:"Med grønne bønner",minutes:25,servings:2,cook_servings:4,leftover_from:null,
      nutrition:{calories:500,proteinGrams:40,carbohydrateGrams:50,fatGrams:10}};
    const meals = [meal,{...meal,date:"2026-12-06",name:"Chili con carne",revision:1}];
    window.home = {language:"da",themes:{darkMode:false},panels:{"mealplanner-2":{config:{_panel_custom:{name:panelName}}}},states:{"sensor.household_week":{state:"2",
      attributes:{mealplanner_week:true,today:meal.date,start_date:meal.date,end_date:"2026-12-11",meals}}},
      fetchWithAuth:(url,opts) => fetch(url,{...opts,headers:{Authorization:"Bearer test-ha-session"}})};
    card.setConfig({entity:"sensor.household_week",...config});
    card.hass = window.home;
  },{config, panelName});
  return page;
}

test("mobile dinner, real decoded photos, pinned recipe, batch-scaled ingredients and keyboard dismissal",async () => {
  const page = await setup(320);
  try {
    await page.getByRole("heading",{name:"Svinemørbrad med hasselbackkartofler"}).waitFor();
    await page.waitForFunction(() => [...document.querySelector("mealplanner-week-card").shadowRoot.querySelectorAll("mealplanner-photo")]
      .every(p => p.shadowRoot.querySelector("img")?.naturalWidth === 16));
    assert.equal(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth),true);
    await page.getByRole("button",{name:/Vis opskrift/}).click();
    await page.getByRole("dialog").getByText("500 g",{exact:true}).waitFor();
    await page.getByRole("dialog").getByText("efter smag").waitFor();
    await page.getByText("Cook and serve.").waitFor();
    await page.getByText(/Kartoflerne er omregnet fra pund til gram/).waitFor();
    assert(requests.some(p => p.endsWith("/2/recipe")));
    await page.keyboard.press("Escape");
    await page.getByRole("dialog").waitFor({state:"detached"});
    await page.getByRole("button",{name:/Chili con carne/}).click();
    await page.getByRole("dialog").getByText("Kartofler").waitFor();
    await page.getByRole("link",{name:"Originalopskrift og foto fra Food Hero"}).waitFor();
    assert.equal(await page.getByRole("dialog").getByText("Tilpasninger",{exact:true}).count(),0);
    assert(requests.some(p => p.endsWith("/1/recipe")));
  } finally {await page.close();}
});

test("edit the opened meal, review online steps or an AI proposal, and remove only that slot",async()=>{
  const page=await setup(420);
  try{
    await page.evaluate(()=>{
      const card=document.querySelector("mealplanner-week-card");
      window.mealWrites=[];
      window.home.states["sensor.household_week"].attributes.meals[0].image=false;
      card.hass={...window.home,user:{is_admin:true},fetchWithAuth:async(path,opts)=>{
        const action=new URL(path,location.href).pathname.split("/").pop(), request=opts?.body&&JSON.parse(opts.body);
        const recipe={id:"a35f59ad-e075-4688-9d4c-9a4f158c6dd5",version:"current",revision:3,
          name:"Mørbrad",description:"",difficulty:"Easy",baseServings:2,preparationMinutes:10,cookingMinutes:20,
          nutritionPerServing:{calories:500,proteinGrams:40,carbohydrateGrams:20,fatGrams:12},tags:[],seasonMonths:[],favorite:false,isStandard:false};
        const detail={recipe,ingredients:[{name:"Kartofler",quantity:320,unit:"Gram"}],steps:["Kog kartoflerne."]};
        if(action==="manage"){
          if(request.resource.endsWith("/image/suggest")){
            const excluded=request.body.excludedPhotoKeys;
            if(excluded.includes("alternate"))return Response.json({message:"Der blev ikke fundet et nyt foto."},{status:422});
            const key=excluded.includes("original")?"alternate":"original";
            return Response.json({token:key+"-preview",photoKeys:[key],thumbnail:"UklGRjAAAABXRUJQVlA4ICQAAABwAQCdASoQAAwAAUAmJYwCdAIigAD+8U2tcXNkRRYYTA7AAAA=",credit:{name:key==="original"?"Food Hero":"Mummum",url:"https://example.org/"+key}});
          }
          if(request.resource.endsWith("/feedback"))return Response.json({...detail,recipe:{...recipe,...request.body,version:"after-star"}});
          if(request.resource.endsWith("/reference"))return Response.json({url:"https://foodhero.org/recipes/potatoes",name:"Potatoes",ingredients:["Potatoes"],method:"Boil the potatoes."});
          if(request.resource.endsWith("/suggest-update"))return Response.json({...request.body.draft,description:"AI-forslag"});
          return Response.json(detail);
        }
        if(action==="meal-update"||action==="meal-remove"){window.mealWrites.push({action,request});return Response.json(detail);}
        return window.home.fetchWithAuth(path,opts);
      }};
    });
    await page.getByRole("button",{name:/Vis opskrift/}).click();
    const dialog=page.getByRole("dialog");
    assert.equal(await dialog.getByRole("button",{name:"Opdatér med AI",exact:true}).count(),0);
    await dialog.getByRole("button",{name:"Redigér opskrift",exact:true}).click();
    await dialog.getByText(/Dagen bruger en ældre version/).waitFor();
    await dialog.getByText("Opdatér fra nettet eller AI",{exact:true}).click();
    await dialog.getByLabel(/Opskriftslink/).fill("https://foodhero.org/recipes/potatoes");
    await dialog.getByRole("button",{name:"Hent oplysninger fra nettet"}).click();
    await dialog.getByRole("button",{name:"Brug kildens fremgangsmåde"}).click();
    assert.equal(await dialog.getByLabel(/ét trin pr. linje/).inputValue(),"Boil the potatoes.");
    assert.match(await dialog.getByLabel("Tilpasninger fra originalopskriften").inputValue(),/foodhero.org\/recipes\/potatoes/);
    await dialog.getByText("Fortryd forslag").click();
    assert.equal(await dialog.getByLabel(/ét trin pr. linje/).inputValue(),"Kog kartoflerne.");
    await dialog.getByRole("button",{name:"Lav AI-forslag"}).click();
    await dialog.getByText(/AI-forslaget er klar/).waitFor();
    assert.equal(await dialog.getByLabel("Beskrivelse").inputValue(),"AI-forslag");
    const preview=dialog.getByRole("img",{name:/Billedforslag til/});
    assert.equal(await preview.evaluate(async img=>{await img.decode();return img.naturalWidth;}),16);
    await dialog.getByRole("link",{name:"Foto fra Food Hero",exact:true}).waitFor();
    await dialog.getByRole("button",{name:"Prøv igen",exact:true}).click();
    await dialog.getByRole("link",{name:"Foto fra Mummum",exact:true}).waitFor();
    await dialog.getByRole("button",{name:"Prøv igen",exact:true}).click();
    await dialog.getByRole("alert").filter({hasText:"Der blev ikke fundet et nyt foto."}).waitFor();
    await dialog.getByRole("button",{name:"Favorit",exact:true}).click();
    await dialog.getByRole("button",{name:"Favorit",exact:true,pressed:true}).waitFor();
    assert.equal(await page.evaluate(()=>window.mealWrites.length),0);
    await dialog.getByRole("button",{name:"Gem forslag på retten"}).click();
    await dialog.waitFor({state:"detached"});
    await page.getByRole("button",{name:/Vis opskrift/}).click();
    page.once("dialog", d=>d.dismiss());
    await dialog.getByRole("button",{name:"Fjern fra denne dag"}).click();
    assert.equal(await page.evaluate(()=>window.mealWrites.length),1);
    page.once("dialog", d=>d.accept());
    await dialog.getByRole("button",{name:"Fjern fra denne dag"}).click();
    await dialog.waitFor({state:"detached"});
    const [edit,remove]=await page.evaluate(()=>window.mealWrites);
    assert.equal(edit.request.slot.revision,2);
    assert.equal(edit.request.version,"after-star");
    assert.equal(edit.request.photoToken,"alternate-preview");
    assert.equal(edit.request.recipe.description,"AI-forslag");
    assert.deepEqual(remove.request,edit.request.slot);
  }finally{await page.close();}
});

test("tablet grid, error recovery, empty week and unavailable states",async () => {
  const page = await setup(850,{layout:"grid",columns:3,highlight_today:false,show_images:false});
  try {
    assert.equal(await page.locator(".grid .row").count(),2);
    assert.equal(await page.locator("mealplanner-photo").count(),0);
    failRecipe = true;
    await page.getByRole("button",{name:/Chili con carne/}).click();
    await page.getByRole("alert").waitFor();
    failRecipe = false;
    await page.getByRole("button",{name:"Prøv igen"}).click();
    await page.getByRole("dialog").getByText("Cook and serve.").waitFor();
    await page.getByRole("button",{name:"Luk"}).click();
    await page.evaluate(() => {
      const current = window.home.states["sensor.household_week"];
      const card = document.querySelector("mealplanner-week-card");
      card.hass = {...window.home,themes:{darkMode:true},states:{"sensor.household_week":{state:"0",attributes:{...current.attributes,meals:[]}}}};
    });
    await page.getByRole("table").getByText("Intet måltid planlagt").first().waitFor();
    assert.equal(await page.getByRole("row").count(), 7);
    assert.equal(await page.getByRole("link",{name:"Åbn madplanlæggeren"}).getAttribute("href"),"/mealplanner-2");
    assert(await page.locator("mealplanner-week-card").evaluate(el => el.hasAttribute("dark")));
    await page.evaluate(() => {document.querySelector("mealplanner-week-card").hass = {...window.home, states:{"sensor.household_week":{state:"unavailable",attributes:{}}}};});
    await page.getByRole("status").getByText("MealPlanner er utilgængelig.").waitFor();
  } finally {failRecipe = false; await page.close();}
});

test("calendar and recipe adapt from a phone to landscape tablet and large desktop",async () => {
  const page = await setup(320);
  try {
    await page.evaluate(() => {
      const panel = document.createElement(window.panelName);
      document.querySelector("mealplanner-week-card").replaceWith(panel);
      panel.hass = {...window.home,user:{is_admin:true}};
    });
    for (const [width,height] of [[320,740],[1024,768],[1920,1080]]) {
      await page.setViewportSize({width,height});
      const hero = await page.locator(".hero").boundingBox(), week = await page.getByRole("table").boundingBox();
      if (width>=1024) assert.ok(week.x >= hero.x+hero.width-1);
      else assert.ok(week.y >= hero.y+hero.height-1);
      assert.equal(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth),true);
      await page.getByRole("button",{name:/Vis opskrift/}).click();
      await page.getByRole("dialog").getByText("Cook and serve.").waitFor();
      const sections=page.locator(".recipe-columns section");
      const list=await sections.first().boundingBox(), method=await sections.last().boundingBox();
      if(width>=1024) assert.ok(method.x >= list.x+list.width-1);
      else assert.ok(method.y >= list.y+list.height-1);
      assert.equal(await page.getByRole("dialog").evaluate(d=>d.scrollWidth<=d.clientWidth+1),true);
      await page.keyboard.press("Escape");
    }
  } finally {await page.close();}
});

test("graphical editor emits dashboard config and picks a renamed week sensor",async () => {
  const page = await setup(650);
  try {
    await page.evaluate(() => {
      const type = customElements.get("mealplanner-week-card");
      const editor = type.getConfigElement();
      editor.hass = window.home;
      editor.setConfig({type:"custom:mealplanner-week-card",...type.getStubConfig(window.home)});
      editor.addEventListener("config-changed",e => window.edited = e.detail.config);
      document.body.append(editor);
    });
    await page.getByLabel("Visning").selectOption("grid");
    await page.getByLabel("Kolonner").selectOption("3");
    await page.getByLabel("Billeder",{exact:true}).uncheck();
    const config = await page.evaluate(() => window.edited);
    assert.deepEqual(config,{type:"custom:mealplanner-week-card",entity:"sensor.household_week",layout:"grid",columns:3,show_images:false});
  } finally {await page.close();}
});

test("sidebar discovers visible plans and preserves an open recipe across state updates", async () => {
  const page = await setup(390);
  try {
    await page.evaluate(() => {
      const panel = document.createElement(window.panelName);
      document.querySelector("mealplanner-week-card").replaceWith(panel);
      panel.hass = {...window.home, states: {}};
      panel.narrow = true;
    });
    await page.getByRole("status").getByText("Ingen ugesensor fra MealPlanner er tilgængelig.").waitFor();
    await page.evaluate(() => { document.querySelector(window.panelName).hass = window.home; });
    await page.getByRole("button", {name: /Vis opskrift/}).click();
    await page.getByRole("dialog").getByText("Cook and serve.").waitFor();
    await page.evaluate(() => {
      document.querySelector(window.panelName).hass = {...window.home, states: {...window.home.states}};
    });
    assert(await page.getByRole("dialog").isVisible());
    await page.keyboard.press("Escape");
    await page.evaluate(() => {
      const week = window.home.states["sensor.household_week"];
      document.querySelector(window.panelName).hass = {...window.home, states: {
        "sensor.household_week": week,
        "sensor.cabin": {...week, attributes: {...week.attributes, friendly_name: "Sommerhus"}},
        "binary_sensor.meal_reminder": {state: "on", attributes: {mealplanner_week: true}},
        "sensor.temperature": {state: "22", attributes: {}}
      }};
    });
    await page.getByRole("heading", {name: "Sommerhus"}).waitFor();
    assert.equal(await page.locator(calendarName).count(), 2);
    await page.evaluate(() => { document.querySelector(window.panelName).hass = window.home; });
    await page.getByRole("heading", {name: "Sommerhus"}).waitFor({state: "detached"});
    assert.equal(await page.locator(calendarName).count(), 1);
  } finally { await page.close(); }
});

test("an already loaded sidebar and dashboard card cannot mask the new calendar", async () => {
  const page = await browser.newPage();
  try {
    await page.goto(origin + "/upgrade");
    await page.evaluate(async panelName => {
      await import("/previous.js");
      const previousPanel = customElements.get("mealplanner-panel");
      const previousCard = customElements.get("mealplanner-week-card");
      if (!previousPanel || !previousCard) throw new Error("Missing previous release");
      await import("/card.js");
      if (customElements.get("mealplanner-week-card") !== previousCard) throw new Error("Existing dashboard card changed");
      const panel = document.createElement(panelName);
      panel.hass = {language:"en", user:{is_admin:true}, states:{"sensor.week":{state:"0",attributes:{
        mealplanner_week:true, today:"2026-12-05", start_date:"2026-12-05", end_date:"2026-12-11", meals:[]
      }}}};
      document.body.append(panel);
    }, panelName);
    await page.getByRole("button", {name:/Planlæg fra biblioteket/}).waitFor();
    await page.getByLabel("Sprog").selectOption("en");
    await page.getByRole("button", {name:/Plan from library/}).waitFor();
    assert.equal(await page.getByRole("table").getByRole("row").count(), 7);
    assert.equal(await page.getByText("No meal planned", {exact:true}).count(), 7);
  } finally { await page.close(); }
});

test("empty sidebar week, percentages, generation and combined ingredients on mobile", async () => {
  const page = await setup(360);
  try {
    await page.evaluate(() => {
      const home = window.home;
      const entity = "sensor.household_week";
      const full = home.states[entity];
      const panel = document.createElement(window.panelName);
      document.querySelector("mealplanner-week-card").replaceWith(panel);
      home.user = {is_admin: true};
      const empty = {...full.attributes, meals: []};
      let weights = [30, 20, 20, 15, 15];
      const version = "ca412139-fbc3-46d8-aa67-e4915a40db19";
      const oldFetch = home.fetchWithAuth;
      home.fetchWithAuth = async (path, opts) => {
        if (!path.includes("/week/")) return oldFetch(path, opts);
        if (path.includes("/planning-ai")) return Response.json({source:"provider",target:"openai",canSelectRecipes:true});
        if (path.includes("/week/search")) return Response.json([{id:"a35f59ad-e075-4688-9d4c-9a4f158c6dd5",revision:2,name:"Kartoffelsuppe"}]);
        if (path.includes("/week/recipe")) return Response.json({name:"Kartoffelsuppe",servings:2,steps:["Kog suppen."],ingredients:[{name:"Kartofler",quantity:400,unit:"Gram"}]});
        if (path.includes("/weights")) {
          if (opts?.body) weights = JSON.parse(opts.body).weights;
          return Response.json({weights, version});
        }
        if (path.includes("/job-start")) {
          window.generation=JSON.parse(opts.body);
          const id=new URL(path,location.href).searchParams.get("id");
          const failed=window.generation.withPhotos!==false;
          return Response.json({id,status:failed?"failed":"ok",reason:failed?"photos_missing":null,events:[]});
        }
        if (path.includes("/generate")) {
          if (!window.canGenerate) return Response.json({code:"manage_key"}, {status:403});
          window.generation = {path, ...JSON.parse(opts.body)};
          if (window.generation.source==="provider" && window.generation.withPhotos!==false)
            return Response.json({code:"photo_source"},{status:503});
          if (window.generation.source==="library") panel.hass = {...home, states:{[entity]:full}};
          return Response.json({});
        }
        if (path.includes("/calendar")) return Response.json({...empty, start_date:"2026-12-12", end_date:"2026-12-18"});
        return Response.json([{name:"Kartofler",quantity:500,unit:"Gram"}]);
      };
      panel.hass = {...home, states:{[entity]:{state:"0",attributes:empty}}};
    });
    const table = page.getByRole("table");
    await table.getByText("Intet måltid planlagt").first().waitFor();
    assert.equal(await table.getByRole("row").count(), 7);
    assert.equal(await table.getByText("Intet måltid planlagt").count(), 7);
    await page.getByRole("button",{name:"Indstillinger"}).click();
    await page.getByLabel("Kylling %").fill("40");
    assert(await page.getByRole("button",{name:"Gem procenter"}).isDisabled());
    await page.getByLabel("Svin %").fill("10");
    await page.getByRole("button",{name:"Gem procenter"}).click();
    await page.getByText("Procenterne er gemt.").waitFor();
    await page.getByRole("button",{name:/Planlæg fra biblioteket/}).click();
    await page.getByRole("alert").getByText(/administratornøgle/).waitFor();
    await page.evaluate(() => {window.canGenerate = true;});
    await page.getByText("Tilføj ønsker til AI (valgfrit)",{exact:true}).click();
    await page.getByLabel("AI-ønsker til denne uge").fill("Hurtig aftensmad mandag");
    await page.getByRole("button",{name:/Planlæg ugen med AI/}).click();
    await page.getByRole("alert").filter({hasText:"Din madplan er uændret"}).waitFor();
    await page.getByRole("button",{name:"Fortsæt med AI uden billeder"}).click();
    await page.getByText("Ugeplanen er udgivet.").waitFor();
    assert.equal(await page.evaluate(()=>window.generation.source),"provider");
    assert.equal(await page.evaluate(()=>window.generation.withPhotos),false);
    assert.equal(await page.evaluate(()=>window.generation.instructions),"Hurtig aftensmad mandag");
    await page.getByRole("button",{name:/Planlæg fra biblioteket.*Standard/}).click();
    await page.getByText("Ugeplanen er udgivet.").waitFor();
    assert.deepEqual(await page.evaluate(() => window.generation), {path:"/api/mealplanner/sensor.household_week/week/generate?start=2026-12-05",source:"library",language:"da",expected:[]});
    await page.getByRole("button",{name:"Ingredienser",exact:true}).click();
    await page.getByText("500 g",{exact:true}).waitFor();
    await page.getByRole("button",{name:"Søg opskrifter"}).click();
    await page.getByRole("searchbox").fill("Kartoffel");
    await page.getByRole("searchbox").press("Enter");
    await page.getByRole("button",{name:"Kartoffelsuppe"}).click();
    await page.getByText("Kog suppen.").waitFor();
    await page.getByRole("button",{name:"Næste uge"}).click();
    await table.getByText("Intet måltid planlagt").first().waitFor();
    assert.equal(await table.getByRole("row").count(), 7);
    assert(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth));
  } finally { await page.close(); }
});

test("lost start acknowledgement, panel reopen and a temporary gateway error resume the same generation", async () => {
  const page=await setup(360);
  try {
    await page.evaluate(() => {
      const entity="sensor.household_week";
      const attributes={...window.home.states[entity].attributes,meals:[]};
      const hass={...window.home,user:{id:"planner",is_admin:true},states:{[entity]:{state:"0",attributes}},
        fetchWithAuth:async(path)=>{
          const url=new URL(path,location.href);
          if (url.pathname.endsWith("/planning-ai"))return Response.json({source:"provider",target:"codex",canSelectRecipes:true});
          const id=url.searchParams.get("id");
          if (url.pathname.endsWith("/job-start")) {
            window.starts.push(id);
            throw TypeError("lost acknowledgement");
          }
          if (url.pathname.endsWith("/job-status")) {
            window.polls.push(id);
            if (window.polls.length===1) return new Response("",{status:502});
            return Response.json({id,status:window.releaseJob?"ok":"running",started:new Date().toISOString(),
              events:[{code:"container_picked_up"}]});
          }
          throw Error("Unexpected route "+url.pathname);
        }};
      window.starts=[]; window.polls=[];
      window.reopen=()=>{
        document.querySelector("main")?.remove();
        const main=document.createElement("main");
        const panel=document.createElement(window.panelName);
        panel.hass=hass;
        main.append(panel); document.body.append(main);
      };
      document.querySelector("mealplanner-week-card").remove();
      window.reopen();
    });
    await page.getByRole("button",{name:/Planlæg ugen med AI/}).click();
    await page.getByText(/Kontakten er afbrudt/).waitFor();
    await page.evaluate(()=>window.reopen());
    await page.getByText(/Codex i containeren hentede opgaven/).waitFor();
    await page.evaluate(()=>{window.releaseJob=true;});
    await page.getByText("Ugeplanen er udgivet.").waitFor();
    const {starts,polls}=await page.evaluate(()=>({starts:window.starts,polls:window.polls}));
    assert.equal(starts.length,1);
    assert(polls.length>=3 && polls.every(id=>id===starts[0]));
  } finally {await page.close();}
});

test("browse past weeks, jump to ISO week 53 and open its scheduled recipe", async () => {
  const page = await setup(320);
  try {
    await page.evaluate(() => {
      const panel = document.createElement(window.panelName);
      document.querySelector("mealplanner-week-card").replaceWith(panel);
      const current = window.home.states["sensor.household_week"].attributes;
      window.historyRequests=[];
      panel.hass={...window.home,user:{is_admin:true},fetchWithAuth:async(path,opts)=>{
        const url=new URL(path,location.href);
        const start=url.searchParams.get("start");
        window.historyRequests.push([url.pathname.split("/").pop(),start]);
        if(url.pathname.endsWith("/edit")){
          window.copyWrite={start,...JSON.parse(opts.body)};
          return Response.json({});
        }
        if(url.pathname.endsWith("/calendar")){
          const end=new Date(start+"T12:00:00Z");
          end.setUTCDate(end.getUTCDate()+6);
          return Response.json({...current,start_date:start,end_date:end.toISOString().slice(0,10),
            meals:start==="2021-01-02"?[{...current.meals[0],date:start,name:"Nytårsgryde"}]:start===current.start_date?current.meals:[]});
        }
        if(url.pathname.endsWith("/ingredients"))return Response.json([{name:"Porre",quantity:1,unit:"Piece"}]);
        return window.home.fetchWithAuth(url.pathname,opts);
      }};
    });
    const previous=page.getByRole("button",{name:"Forrige uge"});
    const next=page.getByRole("button",{name:"Næste uge"});
    const today=page.getByRole("button",{name:"Denne uge"});
    for (const action of [previous,previous,next]) await action.click();
    assert.deepEqual(await page.evaluate(()=>window.historyRequests.filter(([kind])=>kind==="calendar").map(([,s])=>s)),
      ["2026-11-28","2026-11-21","2026-11-28"]);
    await page.getByRole("button",{name:/Uge 48 · 2026/}).click();
    await page.getByLabel("År",{exact:true}).fill("2021");
    await page.getByLabel("Ugenummer").fill("53");
    await page.getByRole("button",{name:"Gå til uge"}).click();
    assert(await page.getByLabel("Ugenummer").evaluate(el=>!el.validity.valid));
    await page.getByLabel("År",{exact:true}).fill("2020");
    await page.getByRole("button",{name:"Gå til uge"}).click();
    await page.getByRole("button",{name:/Nytårsgryde/}).click();
    await page.getByRole("dialog").getByText("Cook and serve.").waitFor();
    await page.getByRole("button",{name:"Sæt på madplanen"}).click();
    const picker=page.getByRole("dialog",{name:"Nytårsgryde"});
    await picker.getByRole("button",{name:"Erstat retten"}).waitFor();
    await picker.getByText(/Planlagt på dagen.*Svinemørbrad/).waitFor();
    await picker.getByLabel("Vælg dag").selectOption("2026-12-17");
    await picker.getByRole("button",{name:"Tilføj retten"}).click();
    await page.getByRole("status").filter({hasText:"På madplanen"}).waitFor();
    const copy=await page.evaluate(()=>window.copyWrite);
    assert.deepEqual([copy.start,copy.action,copy.date,copy.fromMeal.date,copy.fromMeal.revision,copy.expected],
      ["2026-12-12","copy","2026-12-17","2021-01-02",2,[]]);
    await page.getByRole("button",{name:"Ingredienser",exact:true}).click();
    await page.getByText("Porre").waitFor();
    for(const kind of ["recipe","image","ingredients"])
      assert(await page.evaluate(k=>window.historyRequests.some(([action,start])=>action===k && start==="2021-01-02"),kind));
    await next.click();
    await page.getByRole("button",{name:/Uge 1 · 2021/}).waitFor();
    await today.click();
    await page.getByRole("button",{name:/Uge 49 · 2026/}).waitFor();
    assert(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth));
  } finally {await page.close();}
});

test("calendar, recipe and day editor share independent household marks across pinned revisions",async()=>{
  const page=await setup(360);
  try{
    await page.evaluate(()=>{
      const panel=document.createElement(window.panelName);
      document.querySelector("mealplanner-week-card").replaceWith(panel);
      const week=window.home.states["sensor.household_week"].attributes;
      const flags={id:week.meals[0].id,favorite:false,isStandard:false,rating:4,version:"v1"};
      for(const meal of week.meals)Object.assign(meal,flags);
      window.markWrites=[];
      panel.hass={...window.home,user:{id:"editor",is_admin:true},fetchWithAuth:async(path,opts)=>{
        if(path.includes("/manage")){
          const change=JSON.parse(opts.body);
          if(change.resource==="recipes/{id}/feedback"){
            if(change.params.version!==flags.version)return Response.json({message:"Stale version"},{status:409});
            window.markWrites.push(change.body);
            Object.assign(flags,change.body,{version:"v"+(window.markWrites.length+1)});
            return Response.json({recipe:flags});
          }
        }
        if(path.includes("/planning-ai"))return Response.json({source:null,target:null});
        return window.home.fetchWithAuth(path,opts);
      }};
    });
    const star=page.getByRole("button",{name:"Favorit · Svinemørbrad med hasselbackkartofler",exact:true});
    await star.click();
    await page.getByRole("button",{name:"Favorit · Chili con carne",pressed:true}).waitFor();
    await page.getByRole("button",{name:/Vis opskrift/}).click();
    let dialog=page.getByRole("dialog");
    await dialog.getByRole("button",{name:"Favorit",exact:true,pressed:true}).waitFor();
    await dialog.getByRole("button",{name:"Standardret",exact:true,pressed:false}).click();
    await dialog.getByRole("button",{name:"Standardret",exact:true,pressed:true}).waitFor();
    await dialog.getByRole("button",{name:"Vælg en anden aftensmad"}).click();
    dialog=page.getByRole("dialog");
    await dialog.getByRole("button",{name:"Standardret",exact:true,pressed:true}).waitFor();
    await dialog.getByRole("button",{name:"Favorit",exact:true,pressed:true}).click();
    await dialog.getByRole("button",{name:"Luk",exact:true}).click();
    await page.getByRole("button",{name:"Favorit · Chili con carne",pressed:false}).waitFor();
    assert.deepEqual(await page.evaluate(()=>window.markWrites),[
      {favorite:true,isStandard:false,rating:4},{favorite:true,isStandard:true,rating:4},{favorite:false,isStandard:true,rating:4}]);
    assert(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth));
  }finally{await page.close();}
});

test("offline setup and planner-only AI choices use the available connection",async()=>{
  const page=await setup(360);
  try{
    await page.evaluate(()=>{
      const panel=document.createElement(window.panelName);
      document.querySelector("mealplanner-week-card").replaceWith(panel);
      window.asPlanner=()=>{
        panel.hass={...window.home,user:{id:"planner",is_admin:false},fetchWithAuth:async(path,opts)=>{
          if(path.includes("/permissions"))return Response.json({plan:true,edit:false});
          if(path.includes("/planning-ai"))return Response.json({source:"local",target:"worker",canSelectRecipes:false});
          if(path.includes("/job-start")){
            window.dayJob=JSON.parse(opts.body);
            if(window.dayJob.requirement==="lasagne")return Response.json({id:new URL(path,location.href).searchParams.get("id"),status:"failed",reason:"dinner_requirement",events:[]});
            return Response.json({id:new URL(path,location.href).searchParams.get("id"),status:"ok",events:[]});
          }
          return window.home.fetchWithAuth(path,opts);
        }};
      };
      panel.hass={...window.home,user:{is_admin:true,id:"admin"},fetchWithAuth:async(path,opts)=>{
        const planningAi={source:null,target:null,canSelectRecipes:false};
        if(path.includes("/planning-ai"))return Response.json(planningAi);
        if(path.includes("/connection"))return Response.json({provider:"environment",serverTarget:"none",planningAi});
        return window.home.fetchWithAuth(path,opts);
      }};
    });
    await page.getByRole("button",{name:"Opsæt AI"}).click();
    await page.getByLabel("Udbyder").waitFor();
    assert.equal(await page.getByRole("button",{name:/Planlæg ugen med AI/}).count(),0);
    await page.evaluate(()=>window.asPlanner());
    await page.getByRole("button",{name:/Planlæg ugen med AI.*Tilsluttet agent/}).waitFor();
    await page.getByRole("button",{name:/Vis opskrift/}).click();
    await page.getByRole("button",{name:"Vælg en anden aftensmad"}).click();
    const dialog=page.getByRole("dialog");
    const rule=dialog.getByLabel("Fast krav (valgfrit)");
    await rule.fill("lasagne");
    await dialog.getByRole("button",{name:"Kylling",exact:true}).click();
    await dialog.getByRole("button",{name:"Oksekød",exact:true}).click();
    assert.equal(await rule.inputValue(),"lasagne med oksekød");
    assert.equal(await dialog.getByRole("button",{name:"Oksekød",exact:true}).getAttribute("aria-pressed"),"true");
    assert(await dialog.evaluate(el=>el.scrollWidth<=el.clientWidth));
    await dialog.getByRole("button",{name:/Find ny ret med AI.*Tilsluttet agent/}).click();
    await page.waitForFunction(()=>window.dayJob?.action==="day");
    assert.equal(await page.evaluate(()=>window.dayJob.source),"local");
    assert.equal(await page.evaluate(()=>window.dayJob.date),"2026-12-05");
    assert.equal(await page.evaluate(()=>window.dayJob.requirement),"lasagne med oksekød");
    await page.getByRole("button",{name:/Find en anden ret · lørdag/i}).click();
    assert.equal(await rule.inputValue(),"lasagne med oksekød");
    await dialog.getByRole("button",{name:"Oksekød",exact:true}).click();
    assert.equal(await rule.inputValue(),"lasagne");
    await dialog.getByRole("button",{name:/Find ny ret med AI/}).click();
    await page.getByRole("alert").filter({hasText:"Dagen er uændret"}).waitFor();
    await page.getByRole("button",{name:/Tilpas og prøv igen/}).click();
    assert.equal(await rule.inputValue(),"lasagne");
  }finally{await page.close();}
});

test("Codex settings save model and effort, diagnose rejected models and reset to automatic",async()=>{
  const page=await setup(360);
  try{
    await page.evaluate(()=>{
      const panel=document.createElement(window.panelName);
      document.querySelector("mealplanner-week-card").replaceWith(panel);
      const planningAi={source:"provider",target:"codex",canSelectRecipes:true};
      const connection={provider:"environment",serverTarget:"codex",containerOnline:true,version:"v1",planningAi,
        codex:{model:null,effort:null},scheduledAi:true};
      panel.hass={...window.home,user:{id:"admin",is_admin:true},fetchWithAuth:async(path,opts)=>{
        if(path.includes("/planning-ai"))return Response.json(planningAi);
        if(path.includes("/connection-test"))return Response.json({code:"cli_model"},{status:502});
        if(path.includes("/connection")){
          if(opts?.body)Object.assign(connection,window.saved=JSON.parse(opts.body));
          return Response.json(connection);
        }
        return window.home.fetchWithAuth(path,opts);
      }};
    });
    await page.getByRole("button",{name:"AI-forbindelse",exact:true}).click();
    await page.getByText("Opsæt eller skift AI-udbyder").click();
    await page.getByText("Avanceret · model og forbrug").click();
    const model=page.getByLabel("Codex-model"),effort=page.getByLabel("Grundighed");
    const save=page.getByRole("button",{name:"Gem AI-forbindelse"});
    await model.selectOption("gpt-6.3-astra");
    await effort.selectOption("low");
    await save.click();
    await page.getByText("Indstillingerne er gemt.").waitFor();
    assert.deepEqual(await page.evaluate(()=>window.saved.codex),{model:"gpt-6.3-astra",effort:"low"});
    assert.equal(await page.evaluate(()=>window.saved.scheduledAi),true);
    await page.getByRole("button",{name:"Test den gemte forbindelse"}).click();
    await page.getByRole("alert").filter({hasText:"Codex afviste modellen"}).waitFor();
    await model.selectOption("");
    await effort.selectOption("");
    await save.click();
    await page.getByText("Indstillingerne er gemt.").waitFor();
    assert.deepEqual(await page.evaluate(()=>window.saved.codex),{model:null,effort:null});
    assert(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth));
  }finally{await page.close();}
});

test("Danish workspace configures AI, swaps dates and regenerates just the selected dinner", async () => {
  const page = await setup(390);
  try {
    await page.evaluate(() => {
      const panel = document.createElement(window.panelName);
      document.querySelector("mealplanner-week-card").replaceWith(panel);
      const connection = {provider:"environment",serverTarget:"codex",containerOnline:true,version:"initial",model:"",imageModel:"",endpoint:"",hasKey:false};
      const aiStatus=()=>({source:"provider",target:connection.provider==="environment"?"codex":connection.provider,canSelectRecipes:true});
      window.edits = [];
      panel.hass = {...window.home,language:"en",user:{is_admin:true},fetchWithAuth:async(path,opts)=>{
        const body = opts?.body && JSON.parse(opts.body);
        if(path.includes("/planning-ai"))return Response.json(aiStatus());
        if(path.includes("/codex-test")) {
          if (opts.method !== "POST" || body.language !== "da") throw Error("Unexpected Codex test request");
          if(window.testedCodex) return Response.json({code:"codex_offline"},{status:503});
          window.testedCodex=true;
          return Response.json({name:"Prøvefrikadeller",baseServings:2,ingredients:[{name:"Løg",quantity:1,unit:"Piece"}],steps:["Rør farsen."]});
        }
        if(path.includes("/connection-test"))return Response.json(connection.provider === "environment" ?
          {ok:true,target:"codex",recipe:{name:"Codex-gryde",baseServings:2,ingredients:[{name:"Bønner",quantity:250,unit:"Gram"}],steps:["Servér gryden."]}} : {ok:true,target:connection.provider});
        if(path.includes("/connection")) {
          if(body)Object.assign(connection,{provider:body.provider,model:body.model,endpoint:body.endpoint,hasKey:!!body.apiKey});
          return Response.json({...connection,planningAi:aiStatus()});
        }
        if(path.includes("/job-start")){
          window.edits.push(body);
          return Response.json({id:new URL(path,location.href).searchParams.get("id"),status:"ok",events:[]});
        }
        if(path.includes("/edit"))window.edits.push(body);
        return Response.json({});
      }};
    });
    await page.getByRole("button",{name:"AI-forbindelse",exact:true}).click();
    await page.getByRole("button",{name:/Planlæg ugen med AI.*Codex/}).waitFor();
    await page.getByRole("button",{name:"Test den gemte forbindelse"}).click();
    await page.getByText("Codex-gryde · 2 portioner").click();
    await page.getByText("Servér gryden.").waitFor();
    await page.getByText("Opsæt eller skift AI-udbyder").click();
    await page.getByLabel("Udbyder").selectOption("local");
    assert(await page.getByRole("button",{name:"Test den gemte forbindelse"}).isDisabled());
    await page.getByLabel("Serveradresse inkl. /v1").fill("http://server:11434/v1");
    await page.getByLabel("Model",{exact:true}).fill("min-model");
    await page.getByLabel("API-nøgle",{exact:true}).fill("demo");
    await page.getByRole("button",{name:"Gem AI-forbindelse"}).click();
    await page.getByText("Indstillingerne er gemt.").waitFor();
    assert.equal(await page.getByLabel("API-nøgle",{exact:true}).inputValue(),"");
    await page.getByRole("button",{name:"Test den gemte forbindelse"}).click();
    await page.getByText("Modellen svarede. Forbindelsen virker.").waitFor();
    await page.getByText("Agentopsætning og nøgler").click();
    const codexTest = page.getByRole("button",{name:"Test Codex i containeren"});
    await codexTest.click();
    await page.getByText("Prøvefrikadeller · 2 portioner").click();
    await page.getByText("Rør farsen.").waitFor();
    await codexTest.click();
    await page.getByRole("alert").filter({hasText:"Containerens Codex-agent er offline"}).waitFor();
    assert.equal(await page.getByText("Rør farsen.").count(),0);
    const editSaturday = page.getByRole("button",{name:/Redigér lørdag/i});
    assert.ok(await editSaturday.evaluate(button => Math.abs(button.getBoundingClientRect().right - button.closest("tr").getBoundingClientRect().right) < 1));
    await editSaturday.click();
    const dialog = page.getByRole("dialog");
    await dialog.getByLabel("Flyt eller byt med").selectOption("2026-12-06");
    await dialog.getByRole("button",{name:"Byt dage"}).click();
    await page.getByText("Ugeplanen er opdateret.").waitFor();
    await page.getByRole("button",{name:/Redigér søndag/i}).click();
    await dialog.getByLabel("Fast krav (valgfrit)").fill("lasagne med oksekød");
    await dialog.getByRole("button",{name:/Vælg ret fra biblioteket/}).click();
    await page.getByText("Ugeplanen er opdateret.").waitFor();
    await page.getByRole("button",{name:/Planlæg fra biblioteket/}).click();
    assert.equal(await page.evaluate(()=>window.edits.length),2);
    page.once("dialog", d=>d.accept());
    await page.getByRole("button",{name:/Planlæg fra biblioteket/}).click();
    await page.waitForFunction(()=>window.edits.length===3);
    const edits=await page.evaluate(()=>window.edits);
    assert.deepEqual(edits.map(e=>e.action),["swap","day","week"]);
    assert.equal(edits[0].target,"2026-12-06");
    assert.equal(edits[1].date,"2026-12-06");
    assert.equal(edits[2].expected.length,2);
    assert.equal(edits[2].language,"da");
    assert.equal(edits[1].source,"library");
    assert.equal(edits[1].requirement,"lasagne med oksekød");
    assert.equal(edits[2].requirement,undefined);
    await page.getByRole("button",{name:/Redigér søndag/i}).click();
    assert.equal(await dialog.getByLabel("Fast krav (valgfrit)").inputValue(),"");
    await dialog.getByText("Tilføj ønsker til AI (valgfrit)",{exact:true}).click();
    await dialog.getByLabel("AI-ønsker til denne ret").fill("Samme ret med kylling");
    await dialog.getByRole("button",{name:/Find ny ret med AI.*Lokal AI-server/}).click();
    await page.waitForFunction(()=>window.edits.length===4);
    assert.equal(await page.evaluate(()=>window.edits[3].source),"provider");
    assert.equal(await page.evaluate(()=>window.edits[3].date),"2026-12-06");
    assert.equal(await page.evaluate(()=>window.edits[3].instructions),"Samme ret med kylling");
    page.once("dialog", d=>d.accept());
    await page.getByRole("button",{name:/Planlæg ugen med AI/}).click();
    await page.waitForFunction(()=>window.edits.length===5);
    assert.equal(await page.evaluate(()=>window.edits[4].source),"provider");
    assert.equal(await page.evaluate(()=>window.edits[4].instructions),undefined);
    assert(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth));
  } finally {await page.close();}
});

test("library pagination requests only the selected filtered page and recovers when its last recipe is deleted",async()=>{
  const page=await setup(1280);
  try{
    await page.evaluate(()=>{
      const panel=document.createElement(window.panelName);
      document.querySelector("mealplanner-week-card").replaceWith(panel);
      let total=151;
      window.libraryPages=[];
      panel.hass={...window.home,user:{is_admin:true},fetchWithAuth:async(path,opts)=>{
        if(!path.includes("/week/manage"))return window.home.fetchWithAuth(path,opts);
        const request=JSON.parse(opts.body);
        if(request.method==="DELETE"){total--;return Response.json({});}
        if(request.resource==="recipes/{id}")return Response.json({recipe:{id:request.id,version:"1",name:"Opskrift 1",
          baseServings:2,nutritionPerServing:{},tags:[],seasonMonths:[]},ingredients:[],steps:[]});
        const {page,pageSize,search,favorite}=request.params;window.libraryPages.push(request.params);
        const totalCount=search==="missing"?0:favorite?31:total;
        const start=(page-1)*pageSize,totalPages=Math.ceil(totalCount/pageSize);
        const items=Array.from({length:Math.max(0,Math.min(pageSize,totalCount-start))},(_,i)=>({id:String(start+i),version:"1",name:"Opskrift "+(start+i+1)}));
        return Response.json({items,totalCount,pageSize,pageNumber:page,totalPages,hasNextPage:page<totalPages,hasPreviousPage:page>1});
      }};
    });
    await page.getByRole("button",{name:"Opskrifter og planer"}).click();
    const nav=page.getByRole("navigation",{name:"Sidevalg"});
    await nav.getByText("1–15 af 151 opskrifter").waitFor();
    assert.equal(await page.getByRole("button",{name:"Redigér Opskrift 1",exact:true}).count(),0);
    await page.getByRole("button",{name:"Opskrift 1",exact:true}).press("Enter");
    assert.equal(await page.getByLabel("Opskriftens navn",{exact:true}).inputValue(),"Opskrift 1");
    await page.getByRole("button",{name:/Tilbage til listen/}).click();
    assert(await nav.getByRole("button",{name:"Forrige side"}).isDisabled());
    await nav.getByRole("button",{name:"Side 11",exact:true}).click();
    await nav.getByText("151 af 151 opskrifter").waitFor();
    assert.equal(await nav.getByRole("button",{name:"Side 11",exact:true}).getAttribute("aria-current"),"page");
    page.once("dialog",d=>d.accept());
    await page.getByRole("button",{name:"Slet Opskrift 151",exact:true}).click();
    await nav.getByText("136–150 af 150 opskrifter").waitFor();
    assert(await nav.getByRole("button",{name:"Næste side"}).isDisabled());
    await page.setViewportSize({width:320,height:740});
    await nav.getByRole("spinbutton").fill("3");
    await nav.getByRole("button",{name:"Gå",exact:true}).click();
    await nav.getByText("31–45 af 150 opskrifter").waitFor();
    assert.equal(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth),true);
    await page.getByLabel("Vis",{exact:true}).selectOption("favorite");
    await nav.getByText("1–15 af 31 opskrifter").waitFor();
    await nav.getByLabel("Pr. side").selectOption("30");
    await nav.getByText("1–30 af 31 opskrifter").waitFor();
    await nav.getByRole("button",{name:"Næste side"}).click();
    await nav.getByText("31 af 31 opskrifter").waitFor();
    await page.getByLabel("Søg i biblioteket").fill("missing");
    await page.getByRole("button",{name:"Søg",exact:true}).click();
    await page.getByText("Ingen resultater",{exact:true}).waitFor();
    assert.equal(await nav.count(),0);
    const requests=await page.evaluate(()=>window.libraryPages);
    assert.deepEqual(requests.map(r=>r.page),[1,11,11,10,3,1,1,2,1]);
    assert.deepEqual(requests.at(-1),{page:1,pageSize:30,search:"missing",favorite:"true"});
  }finally{await page.close();}
});

test("household settings, member roles and recipe creation use the management API", async () => {
  const page = await setup(420);
  page.setDefaultTimeout(8000);
  try {
    await page.evaluate(() => {
      const panel = document.createElement(window.panelName);
      document.querySelector("mealplanner-week-card").replaceWith(panel);
      const household={version:"v1",timeZoneId:"Europe/Copenhagen",weekStartsOn:"Monday",servings:2,days:7,weekdayMinutes:30,
        weekendMinutes:60,minCalories:400,maxCalories:700,minProtein:30,maxProtein:55,ryeBreadDays:1,preferences:"",preferredIngredients:[],
        recipeSources:["mummum.dk","foodhero.org","makebetterfood.com"],builtInRecipeSources:["mummum.dk","foodhero.org","makebetterfood.com"],
        disabledRecipeSources:[],avoidedIngredients:[],lessOftenIngredients:[],avoidedRecipes:[],sameSourcePhotosOnly:false};
      const membership={users:[{id:"1",name:"Anna"}],grants:[]};
      const illustrated={recipe:{id:"found",version:"v1",name:"Bønnegryde",description:"",baseServings:2,preparationMinutes:10,
        cookingMinutes:15,difficulty:"Easy",nutritionPerServing:{calories:500},tags:[],seasonMonths:[],favorite:false,isStandard:false,
          imageUrl:"/api/recipes/found/image",sourceSlug:"mbf_bean-stew",imageCredit:{name:"Food Hero",url:"https://foodhero.org/recipes/bean-stew"},
          sourceCredit:{name:"Make Better Food · Kevin Conroy",url:"https://www.makebetterfood.com/recipes/bean-stew/",license:"CC BY-NC-SA 3.0",licenseUrl:"https://creativecommons.org/licenses/by-nc-sa/3.0/"}},ingredients:[{name:"Bønner",quantity:200,unit:"Gram"}],steps:["Kog bønnerne."]};
      window.writes=[];
      panel.hass={...window.home,user:{is_admin:true},fetchWithAuth:async(path,opts)=>{
        const action=new URL(path,location.href).pathname.split("/").pop();
        const body=opts?.body&&JSON.parse(opts.body);
        if(body)window.writes.push({action,body});
        if(action==="household")return Response.json(Object.assign(household,body||{}));
        if(action==="members"){
          if(body)membership.grants=[body];return Response.json(membership);
        }
        if(action==="manage" && body.resource==="recipes/discover")return Response.json(illustrated);
        if(action==="manage" && body.resource==="recipes/{id}/image/suggest")return Response.json({token:"other",photoKeys:["other"],credit:null,
          thumbnail:"UklGRjAAAABXRUJQVlA4ICQAAABwAQCdASoQAAwAAUAmJYwCdAIigAD+8U2tcXNkRRYYTA7AAAA="});
        if(action==="manage" && body.resource==="recipes/{id}/image/preview-link")return Response.json({token:"linked-photo",photoKeys:["linked"],
          credit:{name:"mummum.dk",url:body.body.url},thumbnail:"UklGRjAAAABXRUJQVlA4ICQAAABwAQCdASoQAAwAAUAmJYwCdAIigAD+8U2tcXNkRRYYTA7AAAA="});
        if(action==="manage" && body.resource==="recipes/{id}" && body.method==="PUT")return Response.json(illustrated);
        if(action==="manage" && body.resource==="recipes/{id}" && body.method==="GET")return Response.json(illustrated);
        if(action==="manage" && body.resource==="recipes/{id}/image")return Response.json({thumbnail:"UklGRjAAAABXRUJQVlA4ICQAAABwAQCdASoQAAwAAUAmJYwCdAIigAD+8U2tcXNkRRYYTA7AAAA="});
        if(action==="manage" && body.resource==="recipes/{id}/feedback"){
          Object.assign(illustrated.recipe,body.body);return Response.json(illustrated);
        }
        if(action==="manage" && body.method==="GET")return Response.json({items:[],totalCount:0});
        if(action==="manage" && body.method==="POST")return Response.json({recipe:{...body.body,id:"created",version:"v1"},ingredients:body.body.ingredients,steps:body.body.steps});
        return Response.json({});
      }};
    });
    await page.getByRole("button",{name:"Husstand",exact:true}).click();
    await page.getByLabel("Antal portioner").fill("4");
    await page.getByLabel("Ny opskriftskilde").fill("https://madblog.dk/");
    await page.getByRole("button",{name:"Tilføj kilde"}).click();
    await page.getByRole("button",{name:"Flyt op · madblog.dk"}).click();
    for (const url of ["https://www.arla.dk/opskrifter", "https://gourministeriet.dk/"]) {
      await page.getByLabel("Ny opskriftskilde").fill(url);
      await page.getByRole("button",{name:"Tilføj kilde"}).click();
    }
    await page.getByLabel("Food Hero",{exact:true}).uncheck();
    assert.equal(await page.getByRole("button",{name:"Fjern · mummum.dk"}).count(),0);
    await page.locator("textarea[name=preferences]").fill("Simple hverdagsretter");
    const sameSource = page.getByLabel(/Brug kun billeder fra opskriftens kilde/);
    assert.equal(await sameSource.isChecked(),false);
    await sameSource.check();
    await page.getByLabel("Undgå ingredienser").fill("Koriander\nBladselleri");
    await page.getByLabel("Brug ingredienser sjældnere").fill("Pasta");
    await page.getByLabel("Undgå opskrifter").fill("Risengrød");
    await page.getByRole("button",{name:"Gem husstand"}).click();
    await page.getByText("Indstillingerne er gemt.").waitFor();
    const savedHousehold=await page.evaluate(()=>window.writes.find(w=>w.action==="household").body);
    assert.deepEqual(savedHousehold.recipeSources,["mummum.dk","foodhero.org","madblog.dk","makebetterfood.com","arla.dk","gourministeriet.dk"]);
    assert.deepEqual(savedHousehold.disabledRecipeSources,["foodhero.org"]);
    assert.equal(savedHousehold.preferences,"Simple hverdagsretter");
    await page.getByRole("button",{name:"Brugeradgang",exact:true}).click();
    await page.getByLabel("Anna").selectOption("Editor");
    await page.getByRole("button",{name:"Gem rolle"}).click();
    await page.getByText("Adgangen er opdateret.").waitFor();
    await page.getByRole("button",{name:"Opskrifter og planer"}).click();
    await page.getByRole("button",{name:"Ny opskrift",exact:true}).click();
    await page.getByLabel("Opskriftens navn",{exact:true}).fill("Kartoffelsuppe");
    await page.getByLabel("Ingrediens",{exact:true}).fill("Kartofler");
    await page.getByLabel(/Fremgangsmåde · ét trin/).fill("Kog kartoflerne.");
    await page.getByRole("button",{name:"Gem opskrift"}).click();
    await page.getByText("Opskriften er gemt.").waitFor();
    await page.getByRole("button",{name:/Tilbage til listen/}).click();
    await page.getByLabel("Ønske til en ny AI-opskrift").fill("En gryde med bønner");
    await page.getByRole("button",{name:"Find og gem opskrift med billede"}).click();
    await page.getByRole("button",{name:"Fravælg denne ret i forslag"}).click();
    await page.getByText("Opskriften står nu under Husstand → Fravalg.").waitFor();
    assert.equal(await page.getByRole("link",{name:/fra Make Better Food/}).getAttribute("href"),"https://www.makebetterfood.com/recipes/bean-stew/");
    assert.equal(await page.getByRole("link",{name:"Foto fra Food Hero"}).getAttribute("href"),"https://foodhero.org/recipes/bean-stew");
    assert.equal(await page.getByRole("link",{name:"CC BY-NC-SA 3.0"}).getAttribute("href"),"https://creativecommons.org/licenses/by-nc-sa/3.0/");
    assert.equal(await page.getByRole("img",{name:"Bønnegryde"}).evaluate(async img=>{await img.decode();return img.naturalWidth;}),16);
    await page.getByText("Opdatér fra nettet eller AI",{exact:true}).click();
    await page.getByRole("button",{name:"Find et andet foto"}).click();
    await page.getByRole("button",{name:"Prøv igen",exact:true}).waitFor();
    const photoUrl="https://mummum.dk/wp-content/uploads/2019/04/chili-con-carne-img.jpg-5-1536x1536.jpg.webp";
    await page.getByLabel("Direkte billedlink").fill(photoUrl);
    await page.getByRole("button",{name:"Hent billede fra link"}).click();
    await page.getByRole("link",{name:"Foto fra mummum.dk"}).waitFor();
    assert.equal(await page.getByRole("link",{name:"Foto fra mummum.dk"}).getAttribute("href"),photoUrl);
    assert.equal(await page.getByRole("button",{name:"Prøv igen",exact:true}).count(),0);
    assert.equal(await page.evaluate(()=>window.writes.some(w=>w.body.params?.photoToken)),false);
    await page.getByRole("button",{name:"Gem forslag på retten"}).click();
    await page.waitForFunction(()=>window.writes.some(w=>w.body.method==="PUT" && w.body.params?.photoToken==="linked-photo"));
    assert.equal(await page.getByRole("button",{name:"Standardret",exact:true}).getAttribute("aria-pressed"),"false");
    await page.getByRole("button",{name:"Favorit",exact:true}).click();
    await page.getByText("Dine valg er gemt.").waitFor();
    await page.getByRole("button",{name:/Tilbage til listen/}).click();
    await page.getByLabel("Vis",{exact:true}).selectOption("favorite");
    const writes=await page.evaluate(()=>window.writes);
    assert.deepEqual(writes.find(w=>w.body.resource==="recipes/{id}/feedback").body.body,{favorite:true,isStandard:false,rating:null});
    assert(writes.some(w=>w.body.params?.favorite==="true"));
    assert.equal(writes.find(w=>w.action==="household").body.servings,4);
    assert.equal(writes.find(w=>w.action==="household").body.sameSourcePhotosOnly,true);
    const exclusions=writes.filter(w=>w.action==="household").at(-1).body;
    assert.deepEqual(exclusions.avoidedIngredients,["Koriander","Bladselleri"]);
    assert.deepEqual(exclusions.lessOftenIngredients,["Pasta"]);
    assert.deepEqual(exclusions.avoidedRecipes,["Risengrød","Bønnegryde"]);
    assert.equal(writes.find(w=>w.action==="members").body.role,"Editor");
    assert.equal(writes.find(w=>w.action==="manage" && w.body.method==="POST").body.body.ingredients[0].name,"Kartofler");
  } finally {await page.close();}
});

test("admin runs a diagnostic week, reads the timeline and downloads its report",async()=>{
  const page=await setup(360);
  try {
    await page.evaluate(()=>{
      const panel=document.createElement(window.panelName);
      document.querySelector("mealplanner-week-card").replaceWith(panel);
      const now="2026-12-06T12:00:00Z";
      const report={apiVersion:"1.9.0",started:now,now,agent:{containerOnline:true,lastContainerSeen:now},runs:[]};
      window.probes=[];
      panel.hass={...window.home,user:{is_admin:true},fetchWithAuth:async(path,opts)=>{
        if(path.includes("/diagnostic-week")){
          window.probes.push(JSON.parse(opts.body));
          report.runs=[{id:"probe-1",week:"2026-12-05",action:"test",source:"container",photos:false,started:now,
            status:"failed",reason:"agent_failed",httpStatus:502,events:[{at:now,code:"container_picked_up"},{at:now,code:"cli_login"}]}];
          return Response.json({id:"probe-1"});
        }
        if(path.includes("/diagnostics"))return Response.json(report);
        return Response.json({provider:"environment",serverTarget:"codex",containerOnline:true});
      }};
    });
    await page.getByRole("button",{name:"AI-forbindelse",exact:true}).click();
    await page.getByRole("button",{name:"Åbn fejlsøgning"}).click();
    await page.getByText("Der er endnu ingen registrerede ugeopgaver.").waitFor();
    await page.getByLabel("Med opskriftskilder og billeder").uncheck();
    await page.getByRole("button",{name:"Start ugeprøve"}).click();
    await page.getByText("CLI afviste login").waitFor();
    assert.deepEqual(await page.evaluate(()=>window.probes),[{withPhotos:false,language:"da"}]);
    const download=page.waitForEvent("download");
    await page.getByRole("button",{name:"Hent diagnoserapport"}).click();
    assert.equal((await download).suggestedFilename(),"mealplanner-diagnose-probe-1.json");
    assert.equal(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth),true);
  } finally {await page.close();}
});
