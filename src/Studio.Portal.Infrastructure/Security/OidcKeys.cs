using System.Security.Cryptography;
using Microsoft.IdentityModel.Tokens;

namespace Studio.Portal.Infrastructure.Security;

public sealed class OidcOptions
{
    /// <summary>Emisor público (URL del portal). Debe coincidir con lo que validan las aplicaciones.</summary>
    public string? Issuer { get; set; }
    /// <summary>Rutas de llaves RSA privadas (PEM). La primera firma; las demás se publican para rotación.</summary>
    public List<string> SigningKeyFiles { get; set; } = [];
    public List<string> EncryptionKeyFiles { get; set; } = [];
    /// <summary>Solo desarrollo: genera y guarda llaves locales en esta carpeta si no hay archivos configurados.</summary>
    public string? DevelopmentKeyDirectory { get; set; } = ".portal-data/keys";
    public int AccessTokenMinutes { get; set; } = 5;
    public int RefreshTokenHours { get; set; } = 8;
    public List<OidcClientOptions> Clients { get; set; } = [];
}

/// <summary>Cliente registrado desde configuración. Los secretos llegan por variables de entorno o user-secrets.</summary>
public sealed class OidcClientOptions
{
    public required string ClientId { get; set; }
    public string DisplayName { get; set; } = "";
    /// <summary>web (código + PKCE), service (client_credentials, publicador).</summary>
    public string Type { get; set; } = "web";
    public string? Secret { get; set; }
    public List<string> RedirectUris { get; set; } = [];
    public List<string> PostLogoutRedirectUris { get; set; } = [];
    public List<string> Scopes { get; set; } = [];
    public string? ProductKey { get; set; }
}

public static class OidcKeys
{
    public static IReadOnlyList<SecurityKey> Load(IEnumerable<string> files) =>
        files.Select(file =>
        {
            var rsa = RSA.Create();
            rsa.ImportFromPem(File.ReadAllText(file));
            return (SecurityKey)new RsaSecurityKey(rsa) { KeyId = Path.GetFileNameWithoutExtension(file) };
        }).ToList();

    /// <summary>Crea (si no existe) una llave RSA 3072 local para desarrollo, fuera del repositorio.</summary>
    public static string EnsureDevelopmentKey(string directory, string name)
    {
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, name + ".pem");
        if (!File.Exists(path))
        {
            using var rsa = RSA.Create(3072);
            File.WriteAllText(path, rsa.ExportPkcs8PrivateKeyPem());
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
        return path;
    }
}
