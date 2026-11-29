using Microsoft.EntityFrameworkCore;
using sloppr.Content;
using sloppr.DataAccess;
using sloppr.DTOs;
using sloppr.Enums;
using sloppr.Mappers;
using sloppr.Models;
using sloppr.Storage;

namespace sloppr.Services;

public class RecipeService : IRecipeService
{
    private static readonly SemaphoreSlim ScanLock = new(1, 1);

    private readonly ApplicationDbContext _db;
    private readonly RecipeMapper _mapper;
    private readonly RecipeFileStore _files;

    public RecipeService(
        ApplicationDbContext db,
        RecipeMapper mapper,
        RecipeFileStore files)
    {
        _db = db;
        _mapper = mapper;
        _files = files;
    }

    public async Task EnsureFilesAsync() => await ReconcileAsync();

    public async Task<IReadOnlyList<Recipe>> GetAllAsync()
    {
        await ReconcileAsync();

        return await _db.Recipes
            .AsNoTracking()
            .OrderByDescending(r => r.FileLastWriteTimeUtc ?? r.DateUpdated)
            .ThenByDescending(r => r.Id)
            .ToListAsync();
    }

    public async Task<RecipePageDTO> GetPagedAsync(int page, int pageSize)
    {
        await ReconcileAsync();

        var query = _db.Recipes.AsNoTracking();
        var total = await query.CountAsync();
        var recipes = await query
            .OrderByDescending(r => r.FileLastWriteTimeUtc ?? r.DateUpdated)
            .ThenByDescending(r => r.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        return new RecipePageDTO
        {
            Items = recipes.Select(_mapper.ToSummaryDto).ToList(),
            Total = total,
            Page = page,
            PageSize = pageSize
        };
    }

    public async Task<RecipeDocumentDTO?> GetDocumentAsync(int id)
    {
        await ReconcileAsync();

        var recipe = await _db.Recipes
            .AsNoTracking()
            .FirstOrDefaultAsync(r => r.Id == id);

        if (recipe == null || string.IsNullOrWhiteSpace(recipe.Path))
        {
            return null;
        }

        var file = _files.TryRead(recipe.Path);
        if (file == null)
        {
            return null;
        }

        return _mapper.ToDocumentDto(recipe, RecipeMarkdown.Parse(file.Text));
    }

    public async Task<RecipeDocumentDTO> AddAsync(RecipeRequest request)
    {
        var content = request.Content;
        content.Normalize();

        var now = DateTime.UtcNow;
        var sourceType = request.SourceType
            ?? (request.MealIdeaId.HasValue ? RecipeSourceType.Llm : RecipeSourceType.Manual);
        var document = RecipeMarkdown.FromContent(
            content,
            sourceType,
            request.MealIdeaId,
            Guid.NewGuid().ToString("N"),
            now,
            now);

        var file = await _files.WriteNewAsync(
            content.Name,
            RecipeMarkdown.Serialize(document));

        var recipe = new Recipe();
        ApplyFile(recipe, file);

        _db.Recipes.Add(recipe);
        await _db.SaveChangesAsync();

        return _mapper.ToDocumentDto(recipe, RecipeMarkdown.Parse(file.Text));
    }

    public async Task<bool> DeleteAsync(int id)
    {
        await ReconcileAsync();

        var recipe = await _db.Recipes.FirstOrDefaultAsync(r => r.Id == id);
        if (recipe == null)
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(recipe.Path))
        {
            _files.MoveToTrash(recipe.Path);
        }

        _db.Recipes.Remove(recipe);
        await _db.SaveChangesAsync();
        return true;
    }

    private async Task ReconcileAsync()
    {
        await ScanLock.WaitAsync();
        try
        {
            await ReconcileCoreAsync();
        }
        finally
        {
            ScanLock.Release();
        }
    }

    private async Task ReconcileCoreAsync()
    {
        var recipes = await _db.Recipes.IgnoreQueryFilters().ToListAsync();

        var byPath = recipes
            .Where(r => r.IsActive && !r.IsDeleted && !string.IsNullOrWhiteSpace(r.Path))
            .GroupBy(r => r.Path!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var byUid = recipes
            .Where(r => r.IsActive && !r.IsDeleted && !string.IsNullOrWhiteSpace(r.Uid))
            .GroupBy(r => r.Uid!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        var used = new HashSet<Recipe>();
        var mealIdeaIds = await _db.MealIdeas
            .IgnoreQueryFilters()
            .Select(m => m.Id)
            .ToHashSetAsync();

        foreach (var file in _files.Scan())
        {
            var document = RecipeMarkdown.Parse(file.Text);

            Recipe? recipe = null;
            if (!string.IsNullOrWhiteSpace(document.Uid)
                && byUid.TryGetValue(document.Uid, out var byUidMatch)
                && !used.Contains(byUidMatch))
            {
                recipe = byUidMatch;
            }
            else if (byPath.TryGetValue(file.RelativePath, out var byPathMatch)
                     && !used.Contains(byPathMatch))
            {
                recipe = byPathMatch;
            }

            if (recipe == null)
            {
                recipe = new Recipe();
                _db.Recipes.Add(recipe);
            }

            ApplyFile(recipe, file, mealIdeaIds);
            used.Add(recipe);
        }

        foreach (var recipe in recipes)
        {
            if (!used.Contains(recipe)
                && !string.IsNullOrWhiteSpace(recipe.Path)
                && !_files.Exists(recipe.Path))
            {
                _db.Recipes.Remove(recipe);
            }
        }

        await _db.SaveChangesAsync();
    }

    private static void ApplyFile(
        Recipe recipe,
        RecipeFile file,
        ISet<int>? mealIdeaIds = null)
    {
        var document = RecipeMarkdown.Parse(file.Text);

        recipe.Path = file.RelativePath;
        recipe.Uid = document.Uid;
        recipe.FileLastWriteTimeUtc = file.LastWriteTimeUtc;
        recipe.FileSize = file.Size;
        recipe.Name = string.IsNullOrWhiteSpace(document.Name)
            ? Path.GetFileNameWithoutExtension(file.RelativePath)
            : document.Name;
        recipe.Description = document.Description;
        recipe.ServingCount = document.ServingCount;
        recipe.PrepTimeMinutes = document.PrepTimeMinutes;
        recipe.CookTimeMinutes = document.CookTimeMinutes;
        recipe.Difficulty = document.Difficulty;
        recipe.SourceType = document.SourceType;
        recipe.MealIdeaId = document.MealIdeaId is int mealIdeaId
            && (mealIdeaIds == null || mealIdeaIds.Contains(mealIdeaId))
            ? mealIdeaId
            : null;
    }
}
