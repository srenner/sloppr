using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using sloppr.DataAccess;
using sloppr.Enums;
using sloppr.Models;

namespace sloppr.Services;

public class AiModelService(ApplicationDbContext db) : IAiModelService
{
    private readonly ApplicationDbContext _db = db;


    #region CRUD operations

    public async Task AddAsync(AiModel model)
    {
        _db.AiModels.Add(model);
        await _db.SaveChangesAsync();
    }

    public async Task<int> AddRangeAsync(IEnumerable<AiModel> models)
    {
        _db.AiModels.AddRange(models);
        return await _db.SaveChangesAsync();
    }

    public async Task<AiModel?> GetByIdAsync(int id)
    {
        return await _db.AiModels.FindAsync(id);
    }

    public async Task<AiModel?> GetByIdWithProviderAsync(int id)
    {
        return await _db.AiModels
            .Include(x => x.AiProvider)
            .FirstOrDefaultAsync(x => x.Id == id);
    }

    public async Task<AiModel?> GetForCapabilityAsync(AiCapabilityType capability)
    {
        var models = await _db.AiModels
            .Include(x => x.AiProvider)
            .AsNoTracking()
            .ToListAsync();

        return models
            .OrderByDescending(model => !string.IsNullOrWhiteSpace(model.Capabilities))
            .ThenBy(model => model.Id)
            .FirstOrDefault(model => HasCapability(model, capability));
    }

    private static bool HasCapability(AiModel model, AiCapabilityType capability)
    {
        if (string.IsNullOrWhiteSpace(model.Capabilities))
        {
            return capability != AiCapabilityType.OcrScanning;
        }

        try
        {
            using var document = JsonDocument.Parse(model.Capabilities);
            if (document.RootElement.ValueKind != JsonValueKind.Array)
            {
                return false;
            }

            var name = capability.ToString();
            return document.RootElement.EnumerateArray().Any(item =>
                item.ValueKind == JsonValueKind.String
                && string.Equals(item.GetString(), name, StringComparison.OrdinalIgnoreCase));
        }
        catch (JsonException)
        {
            return false;
        }
    }

    public async Task<IEnumerable<AiModel>> GetFilteredAsync()
    {
        return await _db.AiModels
            .Include(x => x.AiProvider)
            .AsNoTracking()
            .ToListAsync();
    }

    public async Task<IEnumerable<AiModel>> GetAllAsync()
    {
        return await _db.AiModels
            .IgnoreQueryFilters()
            .Include(x => x.AiProvider)
            .AsNoTracking()
            .ToListAsync();
    }

    public async Task<AiModel> UpdateAsync(AiModel model)
    {
        _db.AiModels.Update(model);
        await _db.SaveChangesAsync();
        return model;
    }

    #endregion

}
