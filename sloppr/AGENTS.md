# Backend (`sloppr/`)

ASP.NET Core API (.NET 10, EF Core + SQLite, Microsoft.Extensions.AI/Ollama). Entrypoint: `sloppr/Program.cs`.

Commands are human-run; suggest them: `dotnet build`, `dotnet run --launch-profile https` (https://localhost:7187, also http://localhost:5220), `dotnet ef database update`.

- Fresh clone: the SQLite DB is gitignored and not auto-migrated; human runs `dotnet ef database update` before `dotnet run`. `dotnet ef migrations add <Name>` is human-only.
- Recipes are markdown files under `RecipeStorage:Folder` (default `recipes/`, Docker `/data/recipes`). Files are the source of truth; the `Recipes` table is a rebuildable index. Delete moves files to `.trash`. Edit files directly.
- Routes are `api/[controller]`; OpenAPI/Scalar only in Development at `/openapi/v1.json` and `/scalar`.
- Data access: services inject `ApplicationDbContext` (no repository layer). Reads: `_db.<Set>`; `GetFilteredAsync()` keeps global filters, `GetAllAsync()` uses `IgnoreQueryFilters()`; `AsNoTracking()` for lists. Writes: `Add`/`Update`/`Remove` + `SaveChangesAsync()`. Includes, projections, and raw SQL allowed.
- DTOs live in `DTOs/` as `ModelNameDTO.cs`; don't modify models for DTO work; Mapperly source-gen mapping.
- Keep `sloppr/sloppr.http` in sync with controller endpoints.
- Only Ollama/OpenAI are supported (Anthropic throws `NotSupportedException`); provider URLs and default prompts are in `appsettings.json`; capability settings are DB-backed and load once at startup.
- Enums serialize as strings globally.
- No backend test project.

## Change discipline

- Fix the reported problem; stop there. Broader cleanup is a separate proposal; wait for approval.
- Before editing, state the files touched, new types/files, and behavior changes.
- No new abstraction (base class, filter, interface, service method) unless it removes more code than it adds.
- Prefer the minimal diff that compiles over consistency improvements elsewhere.

