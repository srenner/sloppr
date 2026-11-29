using sloppr.DTOs;
using sloppr.Models;

namespace sloppr.Services;

public interface IRecipeService
{
    Task EnsureFilesAsync();
    Task<IReadOnlyList<Recipe>> GetAllAsync();
    Task<RecipePageDTO> GetPagedAsync(int page, int pageSize);
    Task<RecipeDocumentDTO?> GetDocumentAsync(int id);
    Task<RecipeDocumentDTO> AddAsync(RecipeRequest request);
    Task<bool> DeleteAsync(int id);
}
