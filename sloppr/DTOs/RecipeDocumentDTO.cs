using sloppr.Enums;

namespace sloppr.DTOs;

/// <summary>
/// A stored recipe read from its markdown file. <see cref="Markdown"/> is the
/// body only; frontmatter is exposed as typed metadata.
/// </summary>
public class RecipeDocumentDTO
{
    public int Id { get; set; }
    public DateTime DateCreated { get; set; }
    public DateTime DateUpdated { get; set; }

    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public int ServingCount { get; set; }
    public int PrepTimeMinutes { get; set; }
    public int CookTimeMinutes { get; set; }
    public int? Difficulty { get; set; }
    public RecipeSourceType SourceType { get; set; }
    public int? MealIdeaId { get; set; }

    public required string Markdown { get; set; }
}
