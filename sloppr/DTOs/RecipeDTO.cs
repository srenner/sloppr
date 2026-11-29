using sloppr.Content;

namespace sloppr.DTOs;

public class RecipeDTO
{
    public required RecipeContent Content { get; set; } = new();
}
