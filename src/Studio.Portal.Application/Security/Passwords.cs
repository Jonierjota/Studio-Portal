using System.Globalization;
using System.Reflection;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using Studio.Portal.Application.Abstractions;
using Studio.Portal.Domain;

namespace Studio.Portal.Application.Security;

/// <summary>
/// Hash de contraseñas con PBKDF2-HMAC-SHA512 (PasswordHasher de ASP.NET Core Identity, mismo mecanismo que SAC)
/// con 210.000 iteraciones (OWASP Password Storage Cheat Sheet), sal individual y rehash al iniciar sesión.
/// </summary>
public sealed class PasswordHashing
{
    public const int Iterations = 210_000;
    private readonly PasswordHasher<PortalUser> hasher = new(Options.Create(new PasswordHasherOptions
    {
        CompatibilityMode = PasswordHasherCompatibilityMode.IdentityV3,
        IterationCount = Iterations
    }));

    // Hash fijo para igualar tiempos cuando el usuario no existe (evita enumeración por tiempo).
    private readonly Lazy<string> dummy;

    public PasswordHashing() => dummy = new Lazy<string>(() => hasher.HashPassword(null!, Tokens.New()));

    public string Hash(PortalUser user, string password) => hasher.HashPassword(user, password);

    public PasswordVerificationResult Verify(PortalUser user, string password) =>
        user.PasswordHash is null ? PasswordVerificationResult.Failed : hasher.VerifyHashedPassword(user, user.PasswordHash, password);

    public void VerifyDummy(string password) => hasher.VerifyHashedPassword(null!, dummy.Value, password);
}

/// <summary>Reglas de contraseña local según ASVS v5 / NIST 800-63B: longitud, sin composición ni vencimiento, sin truncar.</summary>
public sealed class PasswordPolicy(IBreachedPasswordChecker breached)
{
    public async Task<IReadOnlyList<string>> ValidateAsync(string password, SecurityPolicySettings policy, string? email, CancellationToken cancellationToken)
    {
        var errors = new List<string>();
        // Se cuentan caracteres Unicode (puntos de código), no bytes; se admiten espacios.
        var length = new StringInfo(password.Normalize(NormalizationForm.FormC)).LengthInTextElements;
        if (length < policy.PasswordMinLength) errors.Add($"La contraseña debe tener al menos {policy.PasswordMinLength} caracteres.");
        if (length > policy.PasswordMaxLength) errors.Add($"La contraseña no puede superar {policy.PasswordMaxLength} caracteres.");
        if (errors.Count > 0) return errors;
        if (email is not null && password.Contains(email.Split('@')[0], StringComparison.OrdinalIgnoreCase) && email.Split('@')[0].Length >= 4)
            errors.Add("La contraseña no puede contener tu usuario.");
        if (CommonPasswords.Contains(password))
            errors.Add("La contraseña es demasiado común. Usa una frase más larga y propia.");
        else if (policy.CheckBreachedPasswords && await breached.IsCompromisedAsync(password, cancellationToken))
            errors.Add("Esta contraseña aparece en filtraciones conocidas. Elige otra.");
        return errors;
    }
}

public static class CommonPasswords
{
    private static readonly Lazy<HashSet<string>> Set = new(Load);

    public static bool Contains(string password)
    {
        var normalized = password.Trim().ToLowerInvariant();
        if (Set.Value.Contains(normalized)) return true;
        // Repeticiones triviales ("aaaaaaaaaaaaaaa", "abcabcabcabcabc").
        for (var size = 1; size <= 4; size++)
        {
            if (normalized.Length % size == 0 && normalized.Length / size >= 3)
            {
                var unit = normalized[..size];
                if (string.Concat(Enumerable.Repeat(unit, normalized.Length / size)) == normalized) return true;
            }
        }
        return false;
    }

    private static HashSet<string> Load()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Studio.Portal.Application.Security.common-passwords.txt")
            ?? throw new InvalidOperationException("Falta la lista de contraseñas comunes.");
        using var reader = new StreamReader(stream);
        var set = new HashSet<string>(StringComparer.Ordinal);
        while (reader.ReadLine() is { } line)
        {
            if (line.Length > 0 && !line.StartsWith('#')) set.Add(line.Trim().ToLowerInvariant());
        }
        return set;
    }
}

/// <summary>Sin servicio externo configurado solo se aplica la lista local.</summary>
public sealed class NoExternalBreachChecker : IBreachedPasswordChecker
{
    public Task<bool> IsCompromisedAsync(string password, CancellationToken cancellationToken) => Task.FromResult(false);
}
