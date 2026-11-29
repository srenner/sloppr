using sloppr.Enums;

namespace sloppr.Models;

/// <summary>
/// Index row for a recipe markdown file. The file is the source of truth; this
/// table is rebuildable and caches the fields the list pages need.
/// </summary>
public class Recipe : BaseModel
{
    public RecipeSourceType SourceType { get; set; } = RecipeSourceType.Manual;

    /// <summary>Path relative to the recipe folder.</summary>
    public string Path { get; set; } = string.Empty;

    /// <summary>Stable identifier from frontmatter; null for hand-written files without one.</summary>
    public string? Uid { get; set; }

    public DateTime? FileLastWriteTimeUtc { get; set; }
    public long FileSize { get; set; }

    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public int ServingCount { get; set; } = 4;
    public int PrepTimeMinutes { get; set; }
    public int CookTimeMinutes { get; set; }
    public int? Difficulty { get; set; }

    public int? MealIdeaId { get; set; }
    public MealIdea? MealIdea { get; set; }
}
