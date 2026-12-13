using System.Text.Json;
using MealPlanner.Application;
using MealPlanner.Domain;
using MealPlanner.Infrastructure.Planning;
using MealPlanner.Infrastructure.Recipes;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;

namespace MealPlanner.WebApi.Hosting;

public sealed class WeekKitchen(PhotoRecipeCatalog catalog, RecipeService recipes, IllustratedRecipeService illustrated,
    LocalKitchenAgent agent, AiKitchen ai, KitchenConfiguration configuration, WeekActivity activity,
    IObjectModelValidator validator, IServiceProvider services)
{
    public async Task<List<PhotoRecipe>?> Photos(PlannerSettings settings, int days, bool photos, CancellationToken ct, string? keywords = null)
    {
        if (!photos) return null;
        activity.Step("photos");
        var options = await catalog.ForWeekAsync(settings, days, ct, activity.Step, keywords);
        activity.Step("photos_ready", options.Count);
        return options;
    }

    public async Task<(WeekRecipes, string)> Suggest(string prompt, string source, int days, List<PhotoRecipe>? options, PlannerSettings household, CancellationToken ct, bool allowOriginal = false, DinnerRequirement? requirement = null)
    {
        if (source is not ("local" or "auto" or "provider" or "container")) throw PlannerException.Invalid("Ukendt opskriftskilde.");
        prompt += await recipes.ExclusionPromptAsync(ct);
        if (options != null) prompt += PhotoRecipeCatalog.Instructions(options, allowOriginal);
        var filter = new SuggestionFilter(household);
        var codex = await configuration.CodexAsync(ct);
        for (var attempt = 0; ; attempt++)
        {
            WeekRecipes? menu = null;
            var origin = "Local agent";
            if (source is "auto" or "local")
                menu = await agent.TryGenerateAsync(prompt, ct, days, waitForWorker: source == "local", activity: activity, codex: codex);
            if (menu is null)
            {
                if (source == "local")
                    throw new PlannerException(503, "Ingen lokal agent hentede opgaven. Kontrollér agentens status.", "local_agent");
                if (source == "container" || await configuration.SavedTargetAsync(ct) == "codex")
                {
                    menu = await agent.TryGenerateAsync(prompt, ct, days, containerCodexOnly: true, waitForWorker: true, activity: activity, codex: codex)
                        ?? throw new PlannerException(503, "Containerens Codex-agent hentede ikke opgaven. Kør systemctl status mealplanner-codex --no-pager i containeren.", "local_agent");
                }
                else
                {
                    activity.Step("provider");
                    menu = await ai.SuggestWeekAsync(prompt, ct);
                    origin = "AI provider";
                }
            }
            activity.Step("validate");
            var validation = new ActionContext(new DefaultHttpContext { RequestServices = services },
                new RouteData(), new Microsoft.AspNetCore.Mvc.Abstractions.ActionDescriptor());
            validator.Validate(validation, null, "", menu);
            if (!validation.ModelState.IsValid || menu.Recipes.Length != days || menu.Recipes.Any(r => r is null))
                throw new PlannerException(502, "AI-udbyderen returnerede en ufuldstændig madplan.");
            if (options != null && !allowOriginal && menu.Recipes.Any(r => r.SourceSlug is null))
                throw new PlannerException(422, "Vælg en kilde med billede for hver af ugens retter.");
            if (options != null && menu.Recipes.Any(r => r.SourceSlug != null && r.AdaptationNotes is null))
                throw new PlannerException(502, "AI-svaret mangler oplysninger om tilpasninger fra originalopskriften.");
            try
            {
                requirement?.Check(menu.Recipes[0]);
                foreach (var recipe in menu.Recipes) filter.Check(recipe);
                await recipes.EnsureNewAsync(menu.Recipes, ct);
                return (menu, origin);
            }
            catch (PlannerException ex) when (ex.Target == "dinner_requirement" && attempt == 0)
            {
                activity.Step("requirement_retry");
                prompt += "\nThe previous proposal failed the mandatory requirement. Correct the dish name and actual ingredients. Use sourceSlug null if necessary. " +
                    JsonSerializer.Serialize(new { rejected = menu.Recipes[0].Name, required = requirement!.Text });
            }
            catch (PlannerException ex) when (ex.Target == "household_exclusions" && attempt == 0)
            {
                prompt += "\nReplace the proposal that violated the household exclusions. " + ex.Message;
            }
            catch (PlannerException ex) when (ex.Status == 409 && attempt == 0)
            {
                activity.Step("duplicate_retry");
                prompt += "\nYour previous proposal contained a duplicate. Select other dishes. " + ex.Message;
            }
        }
    }

    public async Task<MealInput[]> StoreDinners(DateOnly start, WeekRecipes menu, PlannerSettings household, CancellationToken ct, List<PhotoRecipe>? options)
    {
        await recipes.EnsureNewAsync(menu.Recipes, ct);
        var filter = new SuggestionFilter(household);
        activity.Step("store", menu.Recipes.Length);
        var meals = new List<MealInput>();
        foreach (var recipe in menu.Recipes)
        {
            filter.Check(recipe);
            var date = start.AddDays(meals.Count);
            var minutes = date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday ? household.WeekendMinutes : household.WeekdayMinutes;
            if (recipe.NutritionPerServing.Calories < household.MinCalories || recipe.NutritionPerServing.Calories > household.MaxCalories ||
                recipe.NutritionPerServing.ProteinGrams < household.MinProtein || recipe.NutritionPerServing.ProteinGrams > household.MaxProtein ||
                recipe.PreparationMinutes + recipe.CookingMinutes > minutes)
            {
                activity.Step("household_limit", meals.Count + 1);
                throw new PlannerException(422, $"The dinner for {date:yyyy-MM-dd} exceeds the household time or nutrition limits.");
            }
            var detail = options != null && recipe.SourceSlug != null ? await illustrated.SaveAsync(recipe, options, ct) :
                await recipes.SaveAsync(null, default, recipe, ct, generated: true);
            meals.Add(new(date, MealType.Dinner, detail.Recipe.Id, household.Servings, detail.Recipe.Revision));
        }
        return meals.ToArray();
    }
}
