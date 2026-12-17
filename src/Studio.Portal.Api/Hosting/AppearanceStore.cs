using System.Text.Json;
using Studio.Portal.Application.Abstractions;

namespace Studio.Portal.Api.Hosting;

public sealed record AppearanceFile(Guid Id, string Name, string Css, bool Enabled, string? Url = null);
public sealed record AppearanceSnapshot(AppearanceFile[] Files);
public sealed record AppearanceFileUpdate(bool? Enabled, int? Position);

/// <summary>Guarda los cambios del tema como una sola operación en el volumen del portal.</summary>
public sealed class AppearanceStore(IConfiguration configuration, IWebHostEnvironment environment)
{
    public const int MaxFiles = 12;
    public const int MaxFileBytes = 256 * 1024;

    private readonly string directory = Path.GetFullPath(configuration["Portal:AppearanceDirectory"] ?? ".portal-data/appearance", environment.ContentRootPath);
    private readonly SemaphoreSlim writeLock = new(1, 1);

    private string SnapshotPath => Path.Combine(directory, "styles.json");

    public async Task<AppearanceSnapshot> ReadAsync(CancellationToken ct)
    {
        try
        {
            await using var file = new FileStream(SnapshotPath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 4096, FileOptions.Asynchronous);
            return await JsonSerializer.DeserializeAsync<AppearanceSnapshot>(file, cancellationToken: ct)
                ?? throw new InvalidDataException("La configuración de apariencia está vacía.");
        }
        catch (FileNotFoundException) { return new([]); }
        catch (DirectoryNotFoundException) { return new([]); }
    }

    public Task<AppearanceSnapshot> AddAsync(AppearanceFile[] newFiles, CancellationToken ct) => ChangeAsync(files =>
    {
        if (files.Count + newFiles.Length > MaxFiles)
            throw AppException.Validation($"El portal admite hasta {MaxFiles} hojas de estilo.");
        var urls = files.Where(file => file.Url is not null).Select(file => file.Url!).ToHashSet(StringComparer.Ordinal);
        foreach (var file in newFiles)
        {
            if (file.Url is not null && !urls.Add(file.Url))
                throw AppException.Conflict("STYLESHEET_URL_EXISTS", "Una de las URL ya está registrada.");
        }
        files.AddRange(newFiles);
    }, ct);

    public static AppearanceFile FromUrl(string? value)
    {
        var input = value?.Trim();
        if (input is null || input.Length > 2048 || input.Any(c => char.IsControl(c) || c is '"' or '\\') ||
            !Uri.TryCreate(input, UriKind.Absolute, out var url) || url.Scheme != Uri.UriSchemeHttps ||
            url.HostNameType != UriHostNameType.Dns || url.UserInfo.Length != 0 || url.Fragment.Length != 0)
            throw AppException.Validation("Ingresa una URL HTTPS válida, sin credenciales ni fragmento.");

        url = new UriBuilder(url) { Host = url.IdnHost }.Uri;
        var filename = Uri.UnescapeDataString(url.Segments[^1].TrimEnd('/'));
        var name = filename.Length is > 0 and <= 150 && !filename.Any(char.IsControl) ? filename : url.IdnHost;
        return new AppearanceFile(Guid.NewGuid(), name, "", true, url.AbsoluteUri);
    }

    public Task<AppearanceSnapshot> UpdateAsync(Guid id, AppearanceFileUpdate update, CancellationToken ct) => ChangeAsync(files =>
    {
        var index = RequireIndex(files, id);
        if (update.Enabled is { } enabled)
            files[index] = files[index] with { Enabled = enabled };
        if (update.Position is { } position)
        {
            if (position < 0 || position >= files.Count)
                throw AppException.Validation("La posición de la hoja de estilo no es válida.");
            var file = files[index];
            files.RemoveAt(index);
            files.Insert(position, file);
        }
    }, ct);

    public Task<AppearanceSnapshot> RemoveAsync(Guid id, CancellationToken ct) =>
        ChangeAsync(files => files.RemoveAt(RequireIndex(files, id)), ct);

    private static int RequireIndex(List<AppearanceFile> files, Guid id)
    {
        var index = files.FindIndex(file => file.Id == id);
        return index >= 0 ? index : throw AppException.NotFound("La hoja de estilo no existe.");
    }

    private async Task<AppearanceSnapshot> ChangeAsync(Action<List<AppearanceFile>> change, CancellationToken ct)
    {
        await writeLock.WaitAsync(ct);
        try
        {
            var files = (await ReadAsync(ct)).Files.ToList();
            change(files);
            var next = new AppearanceSnapshot([.. files]);
            Directory.CreateDirectory(directory);
            var temporaryPath = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                await using (var file = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.Asynchronous))
                    await JsonSerializer.SerializeAsync(file, next, cancellationToken: ct);
                File.Move(temporaryPath, SnapshotPath, overwrite: true);
            }
            finally
            {
                File.Delete(temporaryPath);
            }
            return next;
        }
        finally
        {
            writeLock.Release();
        }
    }
}
