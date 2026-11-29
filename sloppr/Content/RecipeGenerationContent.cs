using System.ComponentModel;

namespace sloppr.Content;

/// <summary>
/// The shape sent to the recipe model. Deliberately omits description and notes;
/// generated recipes use only the fields the markdown renderer needs.
/// </summary>
public class RecipeGenerationContent
{
    [Description("Recipe title only, for example \"Baked Fried Chicken Drumsticks\".")]
    public string Name { get; set; } = string.Empty;

    [Description("Number of servings, between 1 and 100.")]
    public int ServingCount { get; set; } = 4;

    [Description("Preparation time in minutes, between 0 and 1440.")]
    public int PrepTimeMinutes { get; set; }

    [Description("Cooking time in minutes, between 0 and 1440.")]
    public int CookTimeMinutes { get; set; }

    [Description("Optional difficulty from 1 (easy) to 3 (hard).")]
    public int? Difficulty { get; set; }

    [Description("One entry per ingredient line, in order of use. Never split one line across multiple entries.")]
    public List<RecipeIngredientContent> Ingredients { get; set; } = [];

    [Description("Cooking steps in order. Must contain at least one step.")]
    public List<RecipeStepContent> Steps { get; set; } = [];

    public RecipeContent ToContent() => new()
    {
        Name = Name,
        Description = string.Empty,
        ServingCount = ServingCount,
        PrepTimeMinutes = PrepTimeMinutes,
        CookTimeMinutes = CookTimeMinutes,
        Difficulty = Difficulty,
        Ingredients = Ingredients,
        Steps = Steps
    };
}
