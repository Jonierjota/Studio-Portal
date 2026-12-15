using System.Reflection;
using System.Text;
using Studio.Portal.Application.Security;
using Studio.Portal.Application.Services;
using Studio.Portal.Domain;
using Studio.Portal.Infrastructure.Security;
using Xunit;

namespace Studio.Portal.UnitTests;

public sealed class TotpTests
{
    // RFC 6238, apéndice B (SHA-1): secreto ASCII "12345678901234567890"; se comparan los 6 dígitos finales.
    [Theory]
    [InlineData(59, "287082")]
    [InlineData(1111111109, "081804")]
    [InlineData(1234567890, "005924")]
    [InlineData(2000000000, "279037")]
    public void Coincide_con_los_vectores_del_RFC_6238(long unixTime, string expected)
    {
        var secret = Encoding.ASCII.GetBytes("12345678901234567890");
        Assert.Equal(expected, Totp.Compute(secret, unixTime / 30));
    }

    [Fact]
    public void No_acepta_reutilizar_un_paso_ya_usado()
    {
        var secret = Totp.NewSecret();
        var now = DateTimeOffset.UtcNow;
        var code = Totp.Compute(secret, Totp.CurrentStep(now));
        var step = Totp.Verify(secret, code, now, null);
        Assert.NotNull(step);
        Assert.Null(Totp.Verify(secret, code, now, step));
    }

    [Fact]
    public void Base32_ida_y_vuelta()
    {
        var data = Totp.NewSecret();
        Assert.Equal(data, Base32.Decode(Base32.Encode(data)));
    }
}

public sealed class PolicyTests
{
    [Fact]
    public void Valores_iniciales_cumplen_el_prompt()
    {
        var p = SecurityPolicySettings.Default;
        Assert.Equal(15, p.PasswordMinLength);
        Assert.Equal(128, p.PasswordMaxLength);
        Assert.Equal(5, p.MaxFailedAttempts);
        Assert.Equal(15, p.FailureWindowMinutes);
        Assert.Equal(15, p.LockoutMinutes);
        Assert.Equal(30, p.IdleTimeoutMinutes);
        Assert.Equal(8, p.AbsoluteTimeoutHours);
        Assert.Equal(15, p.RecoveryTokenMinutes);
        Assert.True(p.MfaRequiredForAdmins);
        Assert.Empty(p.ValidateLimits());
    }

    [Fact]
    public void El_tenant_no_puede_relajar_la_base()
    {
        var weaker = SecurityPolicySettings.Default with { PasswordMinLength = 15, MaxFailedAttempts = 8, IdleTimeoutMinutes = 30, LockoutMinutes = 15 };
        var errors = weaker.ValidateOnlyStrengthens(SecurityPolicySettings.Default);
        Assert.Contains(errors, e => e.Contains("MaxFailedAttempts"));
    }

    [Fact]
    public void El_tenant_puede_reforzar_y_la_efectiva_toma_lo_mas_estricto()
    {
        var stronger = SecurityPolicySettings.Default with { PasswordMinLength = 20, IdleTimeoutMinutes = 10, MfaRequiredForAll = true, AllowSocialLogin = false };
        Assert.Empty(stronger.ValidateOnlyStrengthens(SecurityPolicySettings.Default));
        var effective = SecurityPolicySettings.Effective(SecurityPolicySettings.Default, stronger);
        Assert.Equal(20, effective.PasswordMinLength);
        Assert.Equal(10, effective.IdleTimeoutMinutes);
        Assert.True(effective.MfaRequiredForAll);
        Assert.False(effective.AllowSocialLogin);
    }

    [Fact]
    public void La_plataforma_no_puede_salir_de_los_limites_seguros()
    {
        var unsafePolicy = SecurityPolicySettings.Default with { PasswordMinLength = 8, IdleTimeoutMinutes = 120, MfaRequiredForAdmins = false };
        var errors = unsafePolicy.ValidateLimits();
        Assert.Equal(3, errors.Count);
    }
}

public sealed class PasswordTests
{
    private static readonly PasswordPolicy Policy = new(new NoExternalBreachChecker());

    [Fact]
    public async Task Exige_longitud_minima_y_admite_espacios_y_unicode()
    {
        Assert.NotEmpty(await Policy.ValidateAsync("corta", SecurityPolicySettings.Default, null, default));
        Assert.Empty(await Policy.ValidateAsync("mi gato ñandú come café", SecurityPolicySettings.Default, null, default));
    }

    [Fact]
    public async Task Rechaza_contrasenas_comunes_o_repetitivas()
    {
        Assert.NotEmpty(await Policy.ValidateAsync("passwordpassword", SecurityPolicySettings.Default, null, default));
        Assert.NotEmpty(await Policy.ValidateAsync("aaaaaaaaaaaaaaaaaaaa", SecurityPolicySettings.Default, null, default));
    }

    [Fact]
    public async Task No_trunca_contrasenas_largas_dentro_del_maximo()
    {
        var hashing = new PasswordHashing();
        var user = new PortalUser { Email = "x@y.co", DisplayName = "x" };
        var longPassword = new string('k', 100) + "fin-distinto";
        user.PasswordHash = hashing.Hash(user, longPassword);
        Assert.Equal(Microsoft.AspNetCore.Identity.PasswordVerificationResult.Failed, hashing.Verify(user, new string('k', 100) + "fin-otro"));
        Assert.NotEqual(Microsoft.AspNetCore.Identity.PasswordVerificationResult.Failed, hashing.Verify(user, longPassword));
    }
}

public sealed class AccessScopeTests
{
    [Fact]
    public void Alcance_de_tenant_cubre_todo_y_los_demas_solo_su_clave()
    {
        var scope = new AccessScope("test", "vacaciones", null, "studio-forms:solicitud");
        Assert.True(scope.Matches(ScopeType.Tenant, "*"));
        Assert.True(scope.Matches(ScopeType.Application, "vacaciones"));
        Assert.False(scope.Matches(ScopeType.Application, "nomina"));
        Assert.False(scope.Matches(ScopeType.Project, "p1"));
        Assert.False(AccessScope.Tenant.Matches(ScopeType.Environment, "test"));
    }
}

public sealed class RelativePathTests
{
    [Theory]
    [InlineData("/forms/solicitud", true)]
    [InlineData("//evil.example/x", false)]
    [InlineData("https://evil.example", false)]
    [InlineData("/a/../../etc", false)]
    [InlineData("/a\\b", false)]
    [InlineData("forms/sin-barra", false)]
    public void Solo_rutas_relativas_seguras(string path, bool expected) => Assert.Equal(expected, RelativePaths.IsSafe(path));

    [Fact]
    public void Combina_sin_cambiar_el_origen() =>
        Assert.Equal("https://forms.example.com/runtime/forms/x", RelativePaths.Combine("https://forms.example.com/runtime", "/forms/x").ToString());
}

public sealed class AuditTests
{
    [Fact]
    public void Los_detalles_omiten_secretos()
    {
        var json = AuditHashing.SanitizeDetails(new Dictionary<string, object?>
        {
            ["password"] = "Secreta123456789", ["recoveryCode"] = "ABCDE-12345", ["accessToken"] = "eyJ...", ["clientSecret"] = "s", ["reason"] = "ok"
        })!;
        Assert.DoesNotContain("Secreta", json);
        Assert.DoesNotContain("ABCDE", json);
        Assert.DoesNotContain("eyJ", json);
        Assert.Contains("\"reason\":\"ok\"", json);
    }

    [Fact]
    public void El_hash_cambia_si_se_altera_el_evento()
    {
        var e = new AuditEvent { Action = "x", PreviousHash = AuditHashing.Genesis, Hash = "", OccurredAt = DateTimeOffset.UnixEpoch, Outcome = AuditOutcome.Success };
        var original = AuditHashing.Compute(e);
        e.ResourceId = "alterado";
        Assert.NotEqual(original, AuditHashing.Compute(e));
    }
}

public sealed class SsrfTests
{
    [Theory]
    [InlineData("10.1.2.3", true)]
    [InlineData("192.168.0.10", true)]
    [InlineData("169.254.169.254", true)]
    [InlineData("127.0.0.1", true)]
    [InlineData("8.8.8.8", false)]
    public void Detecta_direcciones_privadas(string ip, bool expected) =>
        Assert.Equal(expected, HttpDestinationProbe.IsPrivate(System.Net.IPAddress.Parse(ip)));
}

public sealed class ArchitectureTests
{
    [Fact]
    public void El_dominio_no_depende_de_otras_capas()
    {
        var references = typeof(Tenant).Assembly.GetReferencedAssemblies().Select(a => a.Name!).ToList();
        Assert.DoesNotContain(references, r => r.StartsWith("Studio.Portal.", StringComparison.Ordinal));
        Assert.DoesNotContain(references, r => r.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal));
    }

    [Fact]
    public void La_aplicacion_no_depende_de_infraestructura_ni_de_la_api()
    {
        var references = typeof(AuthService).Assembly.GetReferencedAssemblies().Select(a => a.Name!).ToList();
        Assert.DoesNotContain("Studio.Portal.Infrastructure", references);
        Assert.DoesNotContain("Studio.Portal.Api", references);
        Assert.DoesNotContain(references, r => r.StartsWith("Npgsql", StringComparison.Ordinal));
    }

    [Fact]
    public void Todos_los_permisos_de_las_plantillas_existen()
    {
        foreach (var template in RoleTemplates.All)
            Assert.All(template.Permissions, p => Assert.True(Permissions.Exists(p), p));
        _ = Assembly.GetExecutingAssembly();
    }
}
