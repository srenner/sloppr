using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using sloppr.DataAccess;
using sloppr.Models;
using sloppr.Settings;

namespace sloppr.Services;

public class AiProviderService(ApplicationDbContext db,
                                IHttpClientFactory httpClientFactory,
                                IOptions<ProviderTypeSettings> options,
                                IModelDiscoveryService modelDiscoveryService) : IAiProviderService
{
    private readonly ApplicationDbContext _db = db;
    private readonly IHttpClientFactory _httpClientFactory = httpClientFactory;
    private readonly ProviderTypeSettings _providerTypeSettings = options.Value;
    private readonly IModelDiscoveryService _modelDiscoveryService = modelDiscoveryService;

    public async Task AddAsync(AiProvider provider, bool allowUnhealthy = false)
    {
        await CheckHealthAsync(provider);
        if (provider.IsHealthy == true || allowUnhealthy)
        {
            _db.AiProviders.Add(provider);
            await _db.SaveChangesAsync();
        }
    }


    public async Task<IEnumerable<AiProvider>> GetFilteredAsync()
    {
        return await _db.AiProviders.AsNoTracking().ToListAsync();
    }

    public async Task<IEnumerable<AiProvider>> GetAllAsync()
    {
        return await _db.AiProviders.IgnoreQueryFilters().AsNoTracking().ToListAsync();
    }

    public async Task<AiProvider?> GetByIdAsync(int id)
    {
        return await _db.AiProviders.FindAsync(id);
    }

    public async Task<AiProvider?> GetByIdWithModelsAsync(int id)
    {
        return await _db.AiProviders
            .Include(x => x.ProviderModels)
            .FirstOrDefaultAsync(x => x.Id == id);
    }

    public async Task<List<AiModel>> DiscoverModels(int providerId)
    {
        var provider = await GetByIdWithModelsAsync(providerId);
        if (provider != null)
        {
            var config = _providerTypeSettings.Types[provider.ProviderType];
            var discoverUrl = provider.BaseUrl + config.ModelDiscoveryPath;
            try
            {
                var httpClient = _httpClientFactory.CreateClient();
                var response = await httpClient.GetAsync(discoverUrl);
                var responseBody = await response.Content.ReadAsStringAsync();
                var models = _modelDiscoveryService.Parse(provider, responseBody);

                // Parse only compares against active models because of the query filter;
                // inactive (but not deleted) models must not be offered again.
                var knownIdentifiers = await _db.AiModels
                    .IgnoreQueryFilters()
                    .Where(m => m.AiProviderId == providerId && !m.IsDeleted)
                    .Select(m => m.Identifier)
                    .ToListAsync();
                var known = knownIdentifiers.ToHashSet();
                var newModels = models.Where(m => !known.Contains(m.Identifier)).ToList();

                await PopulateCapabilitiesAsync(provider, provider.ProviderModels, httpClient);
                await PopulateCapabilitiesAsync(provider, newModels, httpClient);
                await _db.SaveChangesAsync();

                return newModels;
            }
            catch (Exception)
            {
                //
            }
        }
        return new();
    }

    private async Task PopulateCapabilitiesAsync(
        AiProvider provider,
        IEnumerable<AiModel> models,
        HttpClient httpClient)
    {
        var capabilityPath = _providerTypeSettings.Types[provider.ProviderType].CapabilityPath;
        if (string.IsNullOrWhiteSpace(capabilityPath))
        {
            return;
        }

        foreach (var model in models)
        {
            try
            {
                using var response = await httpClient.PostAsJsonAsync(
                    provider.BaseUrl + capabilityPath,
                    new { model = model.Identifier });

                if (!response.IsSuccessStatusCode)
                {
                    continue;
                }

                var body = await response.Content.ReadAsStringAsync();
                model.Capabilities = _modelDiscoveryService.ParseCapabilities(body);
            }
            catch (Exception)
            {
                // Leave capabilities unset and keep discovery working.
            }
        }
    }

    public async Task<AiProvider?> CheckHealthAsync(int id)
    {
        var provider = await GetByIdAsync(id);
        if (provider != null)
        {
            return await CheckHealthAsync(provider);
        }
        else return null;
    }

    public async Task<AiProvider?> CheckHealthAsync(AiProvider provider)
    {
        var healthUrl = provider.BaseUrl + _providerTypeSettings.Types[provider.ProviderType].HealthPath;

        try
        {
            var httpClient = _httpClientFactory.CreateClient("health");
            var response = await httpClient.GetAsync(healthUrl);
            var responseBody = await response.Content.ReadAsStringAsync();

            provider.DateHealthChecked = DateTime.UtcNow;
            provider.IsHealthy = response.IsSuccessStatusCode;
            provider.LastHealthStatusCode = (int?)response.StatusCode;
            provider.LastHealthResponse = responseBody[..Math.Min(200, responseBody.Length)];
        }
        catch (Exception ex)
        {
            provider.DateHealthChecked = DateTime.UtcNow;
            provider.IsHealthy = false;
            provider.LastHealthStatusCode = 0;
            provider.LastHealthResponse = $"Error: {ex.Message}";
        }
        if (provider.Id > 0)
        {
            return await UpdateAsync(provider);
        }
        else
        {
            return provider;
        }
    }

    public async Task<AiProvider> UpdateAsync(AiProvider provider)
    {
        _db.AiProviders.Update(provider);
        await _db.SaveChangesAsync();
        return provider;
    }
}
