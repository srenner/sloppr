using System.ComponentModel;

namespace sloppr.Content;

public class RecipeContent
{
    [Description("Recipe title only, for example \"Baked Fried Chicken Drumsticks\".")]
    public string Name { get; set; } = string.Empty;

    [Description("Optional. One short technical sentence about ingredients, technique, or structure. No marketing language. Leave empty if there is nothing technical to say.")]
    public string Description { get; set; } = string.Empty;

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

    [Description("Optional notes. Leave empty for generated recipes.")]
    public string? Notes { get; set; }

    public void Normalize()
    {
        Name = string.IsNullOrWhiteSpace(Name) ? "Untitled Recipe" : Name.Trim();
        Description = Description?.Trim() ?? string.Empty;
        Notes = TrimToNull(Notes);
        Ingredients ??= [];
        Steps ??= [];

        ServingCount = Math.Clamp(ServingCount < 1 ? 4 : ServingCount, 1, 100);
        PrepTimeMinutes = Math.Clamp(PrepTimeMinutes, 0, 1440);
        CookTimeMinutes = Math.Clamp(CookTimeMinutes, 0, 1440);
        if (Difficulty is < 1 or > 3)
        {
            Difficulty = null;
        }

        foreach (var ingredient in Ingredients)
        {
            ingredient.Name = ingredient.Name?.Trim() ?? string.Empty;
            ingredient.Unit = TrimToNull(ingredient.Unit);
            ingredient.Group = TrimToNull(ingredient.Group);
            ingredient.Note = TrimToNull(ingredient.Note);

            if (string.IsNullOrWhiteSpace(ingredient.Name)
                && !string.IsNullOrWhiteSpace(ingredient.Note))
            {
                ingredient.Name = ingredient.Note!;
                ingredient.Note = null;
            }
        }

        Ingredients.RemoveAll(ingredient => string.IsNullOrWhiteSpace(ingredient.Name));

        foreach (var step in Steps)
        {
            step.Instruction = step.Instruction?.Trim() ?? string.Empty;
            step.Group = TrimToNull(step.Group);
        }

        Steps.RemoveAll(step => string.IsNullOrWhiteSpace(step.Instruction));
    }

    private static string? TrimToNull(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

public class RecipeIngredientContent
{
    [Description("The food item only, for example \"all-purpose flour\" or \"chicken drumsticks\". Never a sentence, instruction, or purpose.")]
    public string Name { get; set; } = string.Empty;

    [Description("Numeric amount only, for example 2 or 0.5. Put words like \"cups\" in unit.")]
    public double? Quantity { get; set; }

    [Description("Measurement unit only, for example \"cups\", \"tbsp\", or \"g\".")]
    public string? Unit { get; set; }

    [Description("Optional component name such as Sauce, Marinade, or Topping. Never a food category such as Vegetables, Protein, or Pantry.")]
    public string? Group { get; set; }

    [Description("Optional preparation or substitution detail only, for example \"finely chopped\". Never the ingredient name or a whole ingredient line.")]
    public string? Note { get; set; }
}

public class RecipeStepContent
{
    [Description("One cooking instruction. Never a section heading or group label.")]
    public string Instruction { get; set; } = string.Empty;

    [Description("Optional component name such as Sauce, Marinade, or Topping.")]
    public string? Group { get; set; }
}
