using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Studio.Portal.IntegrationTests;

[Collection(PortalCollection.Name)]
public sealed class AppearanceTests(PortalFixture fixture)
{
    private const string Manage = "/api/v1/platform/appearance";
    private const string Public = "/api/v1/appearance";

    [Fact]
    public async Task Solo_plataforma_administra_hojas_publicas_ordenadas()
    {
        using var anonymous = fixture.AnonymousClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(Manage)).StatusCode);

        var tenantAdmin = await fixture.LoginAsync("admin-a@demo.local", tenant: "demo-a");
        Assert.Equal(HttpStatusCode.Forbidden, (await tenantAdmin.Client.GetAsync(Manage)).StatusCode);
        using var blocked = Upload(("bloqueada.css", "body { color: red; }"));
        Assert.Equal(HttpStatusCode.Forbidden, (await tenantAdmin.Client.PostAsync(Manage, blocked)).StatusCode);

        var admin = await fixture.PlatformAdminAsync();
        using var invalid = Upload(("valida.css", "body {}"), ("archivo.html", "<p>No es CSS</p>"));
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.Client.PostAsync(Manage, invalid)).StatusCode);
        Assert.Empty((await admin.GetJsonAsync(Manage)).EnumerateArray());

        using var multipart = Upload(("base.css", ":root { --primary: blue; }"), ("marca.css", ":root { --primary: purple; }"));
        using var uploaded = await admin.Client.PostAsync(Manage, multipart);
        Assert.True(uploaded.IsSuccessStatusCode, await uploaded.Content.ReadAsStringAsync());
        var styles = await uploaded.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(2, styles.GetArrayLength());
        var baseId = styles[0].GetProperty("id").GetGuid();
        var brandId = styles[1].GetProperty("id").GetGuid();

        var css = await anonymous.GetStringAsync($"{Public}/portal.css");
        Assert.Contains($"{baseId}.css", css);
        Assert.Contains($"{brandId}.css", css);
        Assert.True(css.IndexOf(baseId.ToString(), StringComparison.Ordinal) < css.IndexOf(brandId.ToString(), StringComparison.Ordinal));
        using var brand = await anonymous.GetAsync($"{Public}/{brandId}.css");
        Assert.Equal("text/css", brand.Content.Headers.ContentType?.MediaType);
        Assert.Contains("purple", await brand.Content.ReadAsStringAsync());

        (await admin.Client.PutAsJsonAsync($"{Manage}/{brandId}", new { position = 0 })).EnsureSuccessStatusCode();
        css = await anonymous.GetStringAsync($"{Public}/portal.css");
        Assert.True(css.IndexOf(brandId.ToString(), StringComparison.Ordinal) < css.IndexOf(baseId.ToString(), StringComparison.Ordinal));

        (await admin.Client.PutAsJsonAsync($"{Manage}/{brandId}", new { enabled = false })).EnsureSuccessStatusCode();
        Assert.DoesNotContain(brandId.ToString(), await anonymous.GetStringAsync($"{Public}/portal.css"));
        Assert.Equal(HttpStatusCode.NotFound, (await anonymous.GetAsync($"{Public}/{brandId}.css")).StatusCode);
        (await admin.Client.DeleteAsync($"{Manage}/{baseId}")).EnsureSuccessStatusCode();
        Assert.Empty(await anonymous.GetStringAsync($"{Public}/portal.css"));

        var invalidUrl = await admin.Client.PostAsJsonAsync($"{Manage}/urls", new { urls = new[] { "http://cdn.example.test/theme.css" } });
        Assert.Equal(HttpStatusCode.BadRequest, invalidUrl.StatusCode);

        const string externalUrl = "https://cdn.example.test/font-awesome/css/all.min.css";
        (await admin.Client.PostAsJsonAsync($"{Manage}/urls", new { urls = new[] { externalUrl } })).EnsureSuccessStatusCode();
        Assert.Contains(externalUrl, await anonymous.GetStringAsync($"{Public}/portal.css"));
        var duplicate = await admin.Client.PostAsJsonAsync($"{Manage}/urls", new { urls = new[] { externalUrl } });
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);

        using var page = await anonymous.GetAsync("/plataforma/apariencia");
        var csp = Assert.Single(page.Headers.GetValues("Content-Security-Policy"));
        Assert.Contains("style-src 'self' 'unsafe-inline' https://cdn.example.test;", csp);
        Assert.Contains("font-src 'self' https://cdn.example.test;", csp);
        Assert.Contains("script-src 'self';", csp);
        using var basePage = await anonymous.GetAsync("/plataforma/apariencia?tema=base");
        Assert.DoesNotContain("cdn.example.test", Assert.Single(basePage.Headers.GetValues("Content-Security-Policy")));
    }

    private static MultipartFormDataContent Upload(params (string Name, string Css)[] files)
    {
        var content = new MultipartFormDataContent();
        foreach (var file in files) content.Add(new StringContent(file.Css), "files", file.Name);
        return content;
    }
}
