export interface Nutrition {
  calories: number; proteinGrams: number; carbohydrateGrams: number; fatGrams: number;
}
export interface Meal {
  favorite?:boolean; isStandard?:boolean; rating?:number|null;
  week_start?: string;
  date: string; type: string; id: string; revision: number; version: string;
  name: string; description: string; minutes: number; image: boolean;
  servings: number; cook_servings: number; leftover_from: string | null; nutrition: Nutrition;
}
export interface Week {
  mealplanner_week: boolean; mealplanner_language?:string; today: string; start_date: string; end_date: string; meals: Meal[];
}
export interface Credit {name:string;url:string;license?:string|null;licenseUrl?:string|null}
export interface RecipeSource {sourceSlug?:string; adaptationNotes?:string|null; sourceCredit?:Credit; imageCredit?:Credit|null}
export interface RecipeDetail {
  recipe: RecipeSource & { name: string; description: string; baseServings: number; preparationMinutes: number;
    cookingMinutes: number; difficulty: string; tags: string[]; nutritionPerServing: Nutrition };
  ingredients: { name: string; unit: string; quantity: number | null; note?: string }[];
  steps: string[];
}
export interface Hass {
  language: string;
  user?: {is_admin: boolean; id?:string};
  panels?: Record<string, {config?: {_panel_custom?: {name?: string}} | null}>;
  themes?: { darkMode: boolean };
  states: Record<string, { state: string; attributes: Partial<Week> & {friendly_name?: string} }>;
  fetchWithAuth(path: string, init?: RequestInit): Promise<Response>;
}
export interface CardConfig {
  type: string; entity: string; title?: string; layout?: "table" | "grid"; columns?: number;
  show_images?: boolean; show_calories?: boolean; show_protein?: boolean; show_cooking_time?: boolean;
  show_recipe_dialog?: boolean; highlight_today?: boolean; calendar?: boolean; edit_days?: boolean; edit_recipes?: boolean; copy_meals?: boolean;
}
export function weekEntities(hass: Hass) {
  return Object.keys(hass.states).filter(id => id.startsWith("sensor.") && hass.states[id].attributes.mealplanner_week === true);
}
export function apiPath(entity: string, meal: Meal, kind: string) {
  return "/api/mealplanner/" + [entity, meal.id, String(meal.revision), kind].map(encodeURIComponent).join("/") +
    (meal.week_start ? "?start=" + encodeURIComponent(meal.week_start) : "");
}
export function addDays(value: string, days: number) {
  const date = new Date(value + "T12:00:00Z");
  date.setUTCDate(date.getUTCDate() + days);
  return date.toISOString().slice(0, 10);
}
const dayMs = 86400000;
const mondayIndex = (date:Date) => (date.getUTCDay()+6)%7;
function firstMonday(year:number) {
  const jan4 = new Date(String(year).padStart(4,"0")+"-01-04T12:00:00Z");
  return jan4.getTime() - mondayIndex(jan4)*dayMs;
}
export function isoWeek(start:string) {
  const date = new Date(start+"T12:00:00Z");
  const monday = date.getTime() - mondayIndex(date)*dayMs;
  const year = new Date(monday + 3*dayMs).getUTCFullYear();
  return {year,week:1+(monday-firstMonday(year))/(7*dayMs)};
}
export function planningWeek(year:number, week:number, anchor:string) {
  if (!Number.isInteger(year) || year<1 || year>9999 || !Number.isInteger(week) || week<1 || week>53) return;
  const day = mondayIndex(new Date(anchor+"T12:00:00Z"));
  const date = new Date(firstMonday(year) + ((week-1)*7+day)*dayMs);
  const start = date.toISOString().split("T")[0];
  if (date.getUTCFullYear()>9999 || start>"9999-12-25" || isoWeek(start).year!==year) return;
  return start;
}
export function prettyDate(value: string, locale: string, options: Intl.DateTimeFormatOptions) {
  return new Intl.DateTimeFormat(locale, {...options, timeZone: "UTC"}).format(new Date(value + "T12:00:00Z"));
}
export function number(value: number, locale: string, digits = 1) {
  return new Intl.NumberFormat(locale, {maximumFractionDigits: digits}).format(value);
}
const en = {
  editDay:"Edit",
  title:"Meal plan", tonight:"Today's dinner", week:"This week's meals", average:"Average per meal",
  unplanned:"No meal planned", current:"This week", next:"Next week", generate:"Generate week", settings:"Preferences",
  source:"Recipe source", library:"Recipe library", provider:"Saved AI connection", agent:"Local Codex or Claude", auto:"Local agent, then saved AI connection",
  save:"Save percentages", saved:"Percentages saved.", total:"Total", working:"Working…", generated:"Week published.",
  search:"Find recipes", recipeName:"Recipe name", noResults:"No matching recipes.", missing_recipe:"This recipe is unavailable.",
  noIngredients:"Ingredients will appear once meals are planned.", groups:["Chicken","Pork","Beef","Fish","Other"],
  weightHint:"A guide over time. Even 0% is allowed. Use household exclusions to rule something out. Percentages must add up to 100.",
  planning:"Preparing seven dinners…", more:"left to assign", over:"over the target", backResults:"Back to results", integration:"Open MealPlanner settings",
  manage_key:"To plan meals, reconfigure MealPlanner with the server’s admin key (mealplanner key show admin).",
  active_job:"MealPlanner is already planning. Check diagnostics or wait for the current job.",
  job_gone:"The API has no status for this job. Check the calendar before starting again.",
  update_api:"Update the MealPlanner API in the container with mealplanner update.",
  codex_offline:"The container’s Codex agent is offline. Check it in the container with systemctl status mealplanner-codex --no-pager.",
  codex_busy:"The agent is already working on a recipe. Try again when it finishes.",
  agent_busy:"The local agent is working on another request. Try again when it finishes.",
  agent_failed:"The local agent picked up the request but could not return a valid result.",
  agent_no_pickup:"No local agent picked up the request. For container Codex, run systemctl status mealplanner-codex --no-pager.",
  agent_timeout:"The local agent picked up the request but ran out of time. Your plan is unchanged.",
  codex_timeout:"The container’s Codex agent took too long to reply. Try again.",
  codex_failed:"The agent could not return a valid recipe. Check its login and the container log with journalctl -u mealplanner-codex -n 30.",
  unreachable:"Could not reach the server or agent.", auth:"The server rejected its key.",
  photo_source:"Too few new recipes have a usable photo right now. Your plan is unchanged.",
  none:"No dinner planned for today.", openPlanner:"Open meal planner", offline:"MealPlanner is unavailable.",
  noWeek:"No MealPlanner week sensor is available.", missing:"Select a MealPlanner week sensor in the card settings.", close:"Close", retry:"Try again",
  details:"View recipe", loading:"Loading recipe…", failed:"The recipe could not be loaded.",
  ingredients:"Ingredients", method:"Method", nutrition:"Nutrition per serving", servings:"servings",
  cookFor:"Cook for", serves:"Serves", prep:"Prep", cook:"Cooking", protein:"protein", carbs:"Carbohydrate", fat:"Fat",
  calories:"Energy", leftover:"Leftovers from", time:"min", photo:"Meal photo", preparing:"Preparing the menu…",
  Breakfast:"Breakfast", Lunch:"Lunch", Dinner:"Dinner", Snack:"Snack", Easy:"Easy", Medium:"Medium", Advanced:"Advanced",
  Gram:"g", Kilogram:"kg", Millilitre:"ml", Litre:"l", Piece:"pcs", Teaspoon:"tsp", Tablespoon:"tbsp", Pinch:"pinch", ToTaste:"to taste",
  entity:"Week sensor", heading:"Title", layout:"Layout", table:"List", grid:"Grid", columns:"Columns",
  show_images:"Photos", show_calories:"Calories", show_protein:"Protein", show_cooking_time:"Cooking time",
  show_recipe_dialog:"Open recipe details", highlight_today:"Highlight today", weekly:"Week"
};
const da: typeof en = {
  editDay:"Redigér",
  title:"Madplan", tonight:"Dagens aftensmad", week:"Ugens måltider", average:"Gennemsnit pr. måltid",
  unplanned:"Intet måltid planlagt", current:"Denne uge", next:"Næste uge", generate:"Generér uge", settings:"Indstillinger",
  source:"Opskriftskilde", library:"Opskriftsbibliotek", provider:"Gemt AI-forbindelse", agent:"Lokal Codex eller Claude", auto:"Lokal agent, ellers gemt AI-forbindelse",
  save:"Gem procenter", saved:"Procenterne er gemt.", total:"I alt", working:"Arbejder…", generated:"Ugeplanen er udgivet.",
  search:"Søg opskrifter", recipeName:"Opskriftens navn", noResults:"Ingen opskrifter matcher.", missing_recipe:"Opskriften er utilgængelig.",
  noIngredients:"Ingredienserne vises, når der er planlagt måltider.", groups:["Kylling","Svin","Okse","Fisk","Andet"],
  weightHint:"Vejledende fordeling over tid. Selv ved 0 % kan en ret vælges. Brug fravalg under Husstand for at udelukke noget helt. Procenterne skal tilsammen give 100.",
  planning:"Laver syv aftensmåltider…", more:"mangler at blive fordelt", over:"over målet", backResults:"Tilbage til søgeresultater", integration:"Åbn MealPlanners integrationsindstillinger",
  manage_key:"For at skrive til madplanen skal du rekonfigurere MealPlanner med serverens administratornøgle (mealplanner key show admin).",
  active_job:"MealPlanner arbejder allerede på en plan. Se fejlsøgning eller vent på den igangværende opgave.",
  job_gone:"API’et har ingen status for denne opgave. Tjek ugeplanen, før du starter igen.",
  update_api:"Opdatér MealPlanner-API’et i containeren med mealplanner update.",
  codex_offline:"Containerens Codex-agent er offline. Tjek den i containeren med systemctl status mealplanner-codex --no-pager.",
  codex_busy:"Agenten arbejder allerede på en opskrift. Prøv igen, når den er færdig.",
  agent_busy:"Den lokale agent arbejder allerede på en anden opgave. Prøv igen, når den er færdig.",
  agent_failed:"Den lokale agent hentede opgaven, men kunne ikke levere et gyldigt resultat.",
  agent_no_pickup:"Ingen lokal agent hentede opgaven. Bruger du Codex i containeren, kan du tjekke den med systemctl status mealplanner-codex --no-pager.",
  agent_timeout:"Den lokale agent hentede opgaven, men nåede tidsgrænsen. Din madplan er uændret.",
  codex_timeout:"Containerens Codex-agent nåede ikke at svare. Prøv igen.",
  codex_failed:"Agenten kunne ikke levere en gyldig opskrift. Tjek dens login og se loggen i containeren med journalctl -u mealplanner-codex -n 30.",
  unreachable:"Kunne ikke kontakte serveren eller agenten.", auth:"Serveren afviste nøglen.",
  photo_source:"Der er lige nu for få nye opskrifter med et brugbart billede. Din madplan er uændret.",
  none:"Ingen aftensmad planlagt i dag.", openPlanner:"Åbn madplanlæggeren", offline:"MealPlanner er utilgængelig.",
  noWeek:"Ingen ugesensor fra MealPlanner er tilgængelig.", missing:"Vælg en ugesensor fra MealPlanner i kortets indstillinger.", close:"Luk", retry:"Prøv igen",
  details:"Vis opskrift", loading:"Henter opskrift…", failed:"Opskriften kunne ikke hentes.",
  ingredients:"Ingredienser", method:"Fremgangsmåde", nutrition:"Næring pr. portion", servings:"portioner",
  cookFor:"Tilbered til", serves:"Portioner", prep:"Forberedelse", cook:"Tilberedning", protein:"protein", carbs:"Kulhydrat", fat:"Fedt",
  calories:"Energi", leftover:"Rester fra", time:"min.", photo:"Madbillede", preparing:"Henter madplan…",
  Breakfast:"Morgenmad", Lunch:"Frokost", Dinner:"Aftensmad", Snack:"Mellemmåltid", Easy:"Nem", Medium:"Mellem", Advanced:"Avanceret",
  Gram:"g", Kilogram:"kg", Millilitre:"ml", Litre:"l", Piece:"stk.", Teaspoon:"tsk.", Tablespoon:"spsk.", Pinch:"knivspids", ToTaste:"efter smag",
  entity:"Ugesensor", heading:"Titel", layout:"Visning", table:"Liste", grid:"Gitter", columns:"Kolonner",
  show_images:"Billeder", show_calories:"Kalorier", show_protein:"Protein", show_cooking_time:"Tilberedningstid",
  show_recipe_dialog:"Åbn opskrifter", highlight_today:"Fremhæv i dag", weekly:"Uge"
};
export type Text = typeof en;
export const words = (locale: string) => locale.toLowerCase().startsWith("da") ? da : en;
export function plannerLanguage(fallback?:string) { return (localStorage.getItem("mealplanner-language") || fallback) === "en" ? "en" : "da"; }
export const label = (text: Text, key: string) => typeof text[key as keyof Text] === "string" ? text[key as keyof Text] as string : key;
