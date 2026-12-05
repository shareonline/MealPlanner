export interface Nutrition {
  calories: number; proteinGrams: number; carbohydrateGrams: number; fatGrams: number;
}
export interface Meal {
  date: string; type: string; id: string; revision: number; version: string;
  name: string; description: string; minutes: number; image: boolean;
  servings: number; cook_servings: number; leftover_from: string | null; nutrition: Nutrition;
}
export interface Week {
  mealplanner_week: boolean; today: string; start_date: string; end_date: string; meals: Meal[];
}
export interface RecipeDetail {
  recipe: { name: string; description: string; baseServings: number; preparationMinutes: number;
    cookingMinutes: number; difficulty: string; tags: string[]; nutritionPerServing: Nutrition };
  ingredients: { name: string; unit: string; quantity: number | null; note?: string }[];
  steps: string[];
}
export interface Hass {
  language: string;
  themes?: { darkMode: boolean };
  states: Record<string, { state: string; attributes: Partial<Week> & {friendly_name?: string} }>;
  fetchWithAuth(path: string, init?: RequestInit): Promise<Response>;
}
export interface CardConfig {
  type: string; entity: string; title?: string; layout?: "table" | "grid"; columns?: number;
  show_images?: boolean; show_calories?: boolean; show_protein?: boolean; show_cooking_time?: boolean;
  show_recipe_dialog?: boolean; highlight_today?: boolean;
}
export function weekEntities(hass: Hass) {
  return Object.keys(hass.states).filter(id => id.startsWith("sensor.") && hass.states[id].attributes.mealplanner_week === true);
}
export function apiPath(entity: string, meal: Meal, kind: string) {
  return "/api/mealplanner/" + [entity, meal.id, String(meal.revision), kind].map(encodeURIComponent).join("/");
}
export function prettyDate(value: string, locale: string, options: Intl.DateTimeFormatOptions) {
  return new Intl.DateTimeFormat(locale, {...options, timeZone: "UTC"}).format(new Date(value + "T12:00:00Z"));
}
export function number(value: number, locale: string, digits = 1) {
  return new Intl.NumberFormat(locale, {maximumFractionDigits: digits}).format(value);
}
const en = {
  title:"Meal plan", tonight:"Today's dinner", week:"This week's meals", average:"Average per meal",
  none:"No dinner planned for today.", empty:"No meals planned for this week.", offline:"MealPlanner is unavailable.",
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
  title:"Madplan", tonight:"Dagens aftensmad", week:"Ugens måltider", average:"Gennemsnit pr. måltid",
  none:"Ingen aftensmad planlagt i dag.", empty:"Der er ingen måltider i denne uge.", offline:"MealPlanner er utilgængelig.",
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
export const label = (text: Text, key: string) => Object.hasOwn(text, key) ? text[key as keyof Text] : key;
