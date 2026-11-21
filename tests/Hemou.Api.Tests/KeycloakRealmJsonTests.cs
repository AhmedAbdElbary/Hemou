using System.Text.Json;

namespace Hemou.Api.Tests;

public sealed class KeycloakRealmJsonTests
{
    [Fact]
    public void HemouRealmJson_DefinesRequiredRolesScopesPkceAndAudienceMapper()
    {
        var realmPath = LocateRepoFile("infra", "keycloak", "hemou-realm.json");
        using var doc = JsonDocument.Parse(File.ReadAllText(realmPath));
        var root = doc.RootElement;

        var realmRoles = root.GetProperty("roles").GetProperty("realm")
            .EnumerateArray()
            .Select(r => r.GetProperty("name").GetString()!)
            .ToHashSet(StringComparer.Ordinal);

        foreach (var requiredRole in new[] { "Reader", "Engineer", "DocumentController", "Approver", "Admin" })
            Assert.Contains(requiredRole, realmRoles);

        var definedScopes = root.GetProperty("clientScopes")
            .EnumerateArray()
            .ToDictionary(s => s.GetProperty("name").GetString()!, s => s, StringComparer.Ordinal);

        Assert.True(definedScopes.ContainsKey("basic"), "Keycloak 26 requires 'basic' scope for sub claim.");
        Assert.True(definedScopes.ContainsKey("roles"), "Keycloak requires 'roles' scope for realm_access.roles.");
        Assert.True(definedScopes.ContainsKey("groups"));
        Assert.True(definedScopes.TryGetValue("hemou-api-audience", out var audScope));

        var hasAudienceMapper = audScope.GetProperty("protocolMappers")
            .EnumerateArray()
            .Any(m =>
                m.GetProperty("protocolMapper").GetString() == "oidc-audience-mapper" &&
                m.GetProperty("config").GetProperty("included.client.audience").GetString() == "hemou-api");
        Assert.True(hasAudienceMapper, "hemou-api-audience scope must map 'hemou-api' audience.");

        var clients = root.GetProperty("clients")
            .EnumerateArray()
            .ToDictionary(c => c.GetProperty("clientId").GetString()!, c => c, StringComparer.Ordinal);

        Assert.True(clients.TryGetValue("hemou-web", out var webClient));
        Assert.True(webClient.GetProperty("publicClient").GetBoolean());
        Assert.True(webClient.GetProperty("standardFlowEnabled").GetBoolean());
        Assert.Equal("S256", webClient.GetProperty("attributes").GetProperty("pkce.code.challenge.method").GetString());

        var webDefaultScopes = webClient.GetProperty("defaultClientScopes")
            .EnumerateArray()
            .Select(s => s.GetString()!)
            .ToArray();
        Assert.Contains("basic", webDefaultScopes);
        Assert.Contains("roles", webDefaultScopes);
        Assert.Contains("hemou-api-audience", webDefaultScopes);

        foreach (var (_, client) in clients)
        {
            if (client.TryGetProperty("defaultClientScopes", out var defScopes))
            {
                foreach (var scope in defScopes.EnumerateArray().Select(s => s.GetString()!))
                    Assert.True(definedScopes.ContainsKey(scope), $"Undefined defaultClientScope '{scope}'.");
            }

            if (client.TryGetProperty("optionalClientScopes", out var optScopes))
            {
                foreach (var scope in optScopes.EnumerateArray().Select(s => s.GetString()!))
                    Assert.True(definedScopes.ContainsKey(scope), $"Undefined optionalClientScope '{scope}'.");
            }
        }
    }

    private static string LocateRepoFile(params string[] parts)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(new[] { dir.FullName }.Concat(parts).ToArray());
            if (File.Exists(candidate))
                return candidate;
            dir = dir.Parent;
        }

        throw new FileNotFoundException($"Could not locate {Path.Combine(parts)}.");
    }
}
