using sloppr.Enums;

namespace sloppr.Content;

/// <summary>
/// A parsed recipe markdown file: frontmatter metadata plus the freeform body.
/// The body owns the title, description, ingredients, steps, and notes.
/// </summary>
public class RecipeDocument
{
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public int ServingCount { get; set; } = 4;
    public int PrepTimeMinutes { get; set; }
    public int CookTimeMinutes { get; set; }
    public int? Difficulty { get; set; }
    public RecipeSourceType SourceType { get; set; } = RecipeSourceType.Manual;
    public int? MealIdeaId { get; set; }
    public string? Uid { get; set; }
    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public string Body { get; set; } = string.Empty;
}
