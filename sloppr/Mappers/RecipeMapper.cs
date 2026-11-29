using sloppr.Content;
using sloppr.DTOs;
using sloppr.Models;

namespace sloppr.Mappers;

public class RecipeMapper
{
    public RecipeSummaryDTO ToSummaryDto(Recipe recipe)
    {
        return new RecipeSummaryDTO
        {
            Id = recipe.Id,
            Name = recipe.Name,
            Description = recipe.Description,
            SourceType = recipe.SourceType,
            ServingCount = recipe.ServingCount,
            PrepTimeMinutes = recipe.PrepTimeMinutes,
            CookTimeMinutes = recipe.CookTimeMinutes,
            Difficulty = recipe.Difficulty,
            DateUpdated = recipe.FileLastWriteTimeUtc ?? recipe.DateUpdated
        };
    }

    public RecipeDocumentDTO ToDocumentDto(Recipe recipe, RecipeDocument document)
    {
        return new RecipeDocumentDTO
        {
            Id = recipe.Id,
            DateCreated = recipe.DateCreated,
            DateUpdated = recipe.FileLastWriteTimeUtc ?? recipe.DateUpdated,
            Name = document.Name,
            Description = document.Description,
            ServingCount = document.ServingCount,
            PrepTimeMinutes = document.PrepTimeMinutes,
            CookTimeMinutes = document.CookTimeMinutes,
            Difficulty = document.Difficulty,
            SourceType = document.SourceType,
            MealIdeaId = recipe.MealIdeaId,
            Markdown = document.Body
        };
    }
}
