using System.Text;
using Microsoft.Extensions.Options;
using sloppr.Content;
using sloppr.Settings;

namespace sloppr.Storage;

/// <summary>
/// Owns the recipe folder: scanning, reading, atomic writes, and moving
/// deleted files to <c>.trash</c>.
/// </summary>
public class RecipeFileStore
{
    private const string MarkdownExtension = ".md";
    private const string TrashFolder = ".trash";

    private readonly string _root;
    private readonly string _rootPrefix;
    private readonly ILogger<RecipeFileStore> _logger;
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    public RecipeFileStore(
        IOptions<RecipeStorageSettings> settings,
        IWebHostEnvironment environment,
        ILogger<RecipeFileStore> logger)
    {
        var folder = string.IsNullOrWhiteSpace(settings.Value.Folder)
            ? "recipes"
            : settings.Value.Folder;
        _root = Path.GetFullPath(
            Path.IsPathRooted(folder)
                ? folder
                : Path.Combine(environment.ContentRootPath, folder));
        _rootPrefix = _root + Path.DirectorySeparatorChar;
        _logger = logger;
    }

    public string Root => _root;

    public void EnsureCreated() => Directory.CreateDirectory(_root);

    public IReadOnlyList<RecipeFile> Scan()
    {
        EnsureCreated();

        var files = new List<RecipeFile>();
        foreach (var fullPath in Directory.EnumerateFiles(
                     _root,
                     "*",
                     SearchOption.AllDirectories))
        {
            if (!fullPath.EndsWith(MarkdownExtension, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var relativePath = Path.GetRelativePath(_root, fullPath).Replace('\\', '/');
            if (IsIgnored(relativePath))
            {
                continue;
            }

            var file = ReadFile(fullPath, relativePath);
            if (file != null)
            {
                files.Add(file);
            }
        }

        return files;
    }

    public RecipeFile? TryRead(string relativePath)
    {
        var fullPath = Resolve(relativePath);
        if (!File.Exists(fullPath))
        {
            return null;
        }

        return ReadFile(fullPath, NormalizeRelative(relativePath));
    }

    public bool Exists(string relativePath) => File.Exists(Resolve(relativePath));

    public async Task<RecipeFile> WriteNewAsync(
        string title,
        string text,
        CancellationToken cancellationToken = default)
    {
        await _writeLock.WaitAsync(cancellationToken);
        try
        {
            return await WriteAsync(UniquePath(title), text, cancellationToken);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    public async Task<RecipeFile> WriteAsync(
        string relativePath,
        string text,
        CancellationToken cancellationToken = default)
    {
        var fullPath = Resolve(relativePath);
        if (Encoding.UTF8.GetByteCount(text) > RecipeMarkdown.MaxFileBytes)
        {
            throw new InvalidOperationException(
                $"Recipe files must be {RecipeMarkdown.MaxFileBytes} bytes or fewer.");
        }

        EnsureCreated();
        var directory = Path.GetDirectoryName(fullPath)!;
        Directory.CreateDirectory(directory);

        // A dot-prefixed temp file is ignored by Scan, so a concurrent reconcile
        // cannot pick up a half-written recipe.
        var tempPath = Path.Combine(
            directory,
            $".{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}.tmp");

        try
        {
            await File.WriteAllTextAsync(
                tempPath,
                text,
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
                cancellationToken);
            File.Move(tempPath, fullPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }
        }

        var info = new FileInfo(fullPath);
        return new RecipeFile
        {
            FullPath = fullPath,
            RelativePath = NormalizeRelative(relativePath),
            LastWriteTimeUtc = info.LastWriteTimeUtc,
            Size = info.Length,
            Text = text
        };
    }

    public void MoveToTrash(string relativePath)
    {
        var fullPath = Resolve(relativePath);
        if (!File.Exists(fullPath))
        {
            return;
        }

        var trash = Path.Combine(_root, TrashFolder);
        Directory.CreateDirectory(trash);

        var target = Path.Combine(trash, Path.GetFileName(fullPath));
        if (File.Exists(target))
        {
            target = Path.Combine(
                trash,
                $"{Path.GetFileNameWithoutExtension(fullPath)}-{DateTime.UtcNow:yyyyMMddHHmmssfff}.md");
        }

        File.Move(fullPath, target);
    }

    private RecipeFile? ReadFile(string fullPath, string relativePath)
    {
        try
        {
            var info = new FileInfo(fullPath);
            if (info.Length > RecipeMarkdown.MaxFileBytes)
            {
                _logger.LogWarning(
                    "Skipping recipe file over the size limit: {Path}",
                    relativePath);
                return null;
            }

            return new RecipeFile
            {
                FullPath = fullPath,
                RelativePath = relativePath,
                LastWriteTimeUtc = info.LastWriteTimeUtc,
                Size = info.Length,
                Text = File.ReadAllText(fullPath)
            };
        }
        catch (IOException exception)
        {
            _logger.LogWarning(
                exception,
                "Skipping unreadable recipe file: {Path}",
                relativePath);
            return null;
        }
        catch (UnauthorizedAccessException exception)
        {
            _logger.LogWarning(
                exception,
                "Skipping inaccessible recipe file: {Path}",
                relativePath);
            return null;
        }
    }

    private string UniquePath(string title)
    {
        var slug = Slugify(title);
        if (slug.Length == 0)
        {
            slug = "recipe";
        }

        var candidate = slug + MarkdownExtension;
        var suffix = 2;

        while (File.Exists(Resolve(candidate)))
        {
            candidate = $"{slug}-{suffix}{MarkdownExtension}";
            suffix++;
        }

        return candidate;
    }

    private string Resolve(string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath))
        {
            throw new InvalidOperationException("A recipe path is required.");
        }

        var normalized = relativePath.Replace('\\', '/').TrimStart('/');
        if (!normalized.EndsWith(MarkdownExtension, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Recipe files must end with .md.");
        }

        if (IsIgnored(normalized))
        {
            throw new InvalidOperationException("Recipe paths cannot point at hidden files or folders.");
        }

        var fullPath = Path.GetFullPath(Path.Combine(_root, normalized));
        if (!fullPath.StartsWith(_rootPrefix, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Recipe path escapes the recipe folder.");
        }

        return fullPath;
    }

    private string NormalizeRelative(string relativePath) =>
        Path.GetRelativePath(_root, Resolve(relativePath)).Replace('\\', '/');

    private static bool IsIgnored(string relativePath) =>
        relativePath
            .Replace('\\', '/')
            .Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Any(segment => segment.StartsWith(".", StringComparison.Ordinal));

    private static string Slugify(string title)
    {
        var builder = new StringBuilder();
        var lastWasDash = false;

        foreach (var character in title.Trim().ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(character))
            {
                builder.Append(character);
                lastWasDash = false;
            }
            else if (!lastWasDash && builder.Length > 0)
            {
                builder.Append('-');
                lastWasDash = true;
            }
        }

        return builder.ToString().Trim('-');
    }
}
