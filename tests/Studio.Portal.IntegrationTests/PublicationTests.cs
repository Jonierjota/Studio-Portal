using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace Studio.Portal.IntegrationTests;

/// <summary>API de publicaciones: idempotencia, versiones, retiro y límites del producto llamador.</summary>
[Collection(PortalCollection.Name)]
public sealed class PublicationTests(PortalFixture f)
{
    private static object Registration(string version, string title = "Solicitar permiso", string product = "studio-forms") => new
    {
        tenantKey = "demo-a", environment = "test", applicationKey = "vacaciones", productKey = product, resourceKey = "permisos",
        version, title, destinationKey = "forms-runtime-test", relativePath = "/forms/permisos", requiredPermission = "forms.submit"
    };

    [Fact]
    public async Task Registro_duplicado_crea_una_sola_entrada_y_el_cambio_de_version_conserva_datos_hasta_el_retiro()
    {
        var api = f.AnonymousClient();
        api.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await f.ServiceTokenAsync());

        var first = await api.PostAsJsonAsync("/api/v1/publications", Registration("1.0.0"));
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        var again = await api.PostAsJsonAsync("/api/v1/publications", Registration("1.0.0"));
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        var conflicting = await api.PostAsJsonAsync("/api/v1/publications", Registration("1.0.0", "Otro título"));
        Assert.Equal(HttpStatusCode.Conflict, conflicting.StatusCode);
        Assert.Equal(1, await f.Portal.DbAsync(db => db.Publications.CountAsync(x => x.ResourceKey == "permisos")));

        // Un producto no publica en nombre de otro.
        var other = await api.PostAsJsonAsync("/api/v1/publications", Registration("1.0.0", product: "studio-bi"));
        Assert.False(other.IsSuccessStatusCode);
        // Sin token, la API no responde.
        Assert.Equal(HttpStatusCode.Unauthorized, (await f.AnonymousClient().PostAsJsonAsync("/api/v1/publications", Registration("1.0.0"))).StatusCode);

        var ana = await f.LoginAsync("ana@demo.local", tenant: "demo-a");
        var card = (await ana.AppsAsync()).Single(x => x.GetProperty("resourceKey").GetString() == "permisos");
        var id = card.GetProperty("publicationId").GetGuid();
        Assert.Equal(HttpStatusCode.NoContent, (await ana.Client.PutAsync($"/api/v1/home/apps/{id}/favorite", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await ana.Client.PostAsync($"/api/v1/home/apps/{id}/launch", null)).StatusCode);

        var v2 = await api.PostAsJsonAsync("/api/v1/publications", Registration("1.1.0", "Solicitar permiso (v2)"));
        Assert.True(v2.IsSuccessStatusCode, await v2.Content.ReadAsStringAsync());
        card = (await ana.AppsAsync()).Single(x => x.GetProperty("resourceKey").GetString() == "permisos");
        Assert.Equal(id, card.GetProperty("publicationId").GetGuid());
        Assert.Equal("1.1.0", card.GetProperty("version").GetString());
        Assert.True(card.GetProperty("favorite").GetBoolean());
        Assert.NotNull(card.GetProperty("lastOpenedAt").GetString());

        var retire = await api.PostAsync("/api/v1/publications/demo-a/test/studio-forms/permisos/retire", null);
        Assert.True(retire.IsSuccessStatusCode, await retire.Content.ReadAsStringAsync());
        Assert.DoesNotContain(await ana.AppsAsync(), x => x.GetProperty("resourceKey").GetString() == "permisos");
        Assert.False((await ana.Client.PostAsync($"/api/v1/home/apps/{id}/launch", null)).IsSuccessStatusCode);
    }

    [Fact]
    public async Task La_url_de_lanzamiento_se_resuelve_en_el_servidor()
    {
        var ana = await f.LoginAsync("ana@demo.local", tenant: "demo-a");
        var card = (await ana.AppsAsync()).Single(x => x.GetProperty("resourceKey").GetString() == "tablero-ventas");
        var launch = await ana.Client.PostAsync($"/api/v1/home/apps/{card.GetProperty("publicationId")}/launch", null);
        var url = (await launch.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("url").GetString();
        Assert.Equal(PortalFixture.BiOrigin + "/bi/tablero-ventas", url);
    }
}
