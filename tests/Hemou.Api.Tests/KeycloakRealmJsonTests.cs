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
        Assert.False(webClient.GetProperty("fullScopeAllowed").GetBoolean());
        Assert.True(webClient.GetProperty("standardFlowEnabled").GetBoolean());
        Assert.False(webClient.GetProperty("directAccessGrantsEnabled").GetBoolean());
        Assert.Equal("S256", webClient.GetProperty("attributes").GetProperty("pkce.code.challenge.method").GetString());

        var webDefaultScopes = webClient.GetProperty("defaultClientScopes")
            .EnumerateArray()
            .Select(s => s.GetString()!)
            .ToArray();
        Assert.Contains("basic", webDefaultScopes);
        Assert.Contains("roles", webDefaultScopes);
        Assert.Contains("hemou-api-audience", webDefaultScopes);

        // Resolve user -> realmRoles -> scopeMappings
        var scopeRoleRequirements = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        HashSet<string>? webClientAllowedRoles = null;
        HashSet<string>? rolesScopeAllowedRoles = null;
        if (root.TryGetProperty("scopeMappings", out var scopeMappingsEl))
        {
            foreach (var mapping in scopeMappingsEl.EnumerateArray())
            {
                var roles = mapping.GetProperty("roles").EnumerateArray().Select(r => r.GetString()!).ToHashSet(StringComparer.Ordinal);
                if (mapping.TryGetProperty("client", out var clientEl) && clientEl.GetString() == "hemou-web")
                    webClientAllowedRoles = roles;
                if (mapping.TryGetProperty("clientScope", out var csEl))
                {
                    var scopeName = csEl.GetString()!;
                    scopeRoleRequirements[scopeName] = roles;
                    if (scopeName == "roles")
                        rolesScopeAllowedRoles = roles;
                }
            }
        }

        Assert.NotNull(webClientAllowedRoles);
        Assert.NotNull(rolesScopeAllowedRoles);
        foreach (var role in new[] { "Reader", "Engineer", "DocumentController", "Approver", "Admin" })
        {
            Assert.Contains(role, webClientAllowedRoles);
            Assert.Contains(role, rolesScopeAllowedRoles);
        }

        var users = root.GetProperty("users")
            .EnumerateArray()
            .ToDictionary(u => u.GetProperty("username").GetString()!, u => u, StringComparer.Ordinal);

        var webOptionalScopes = webClient.GetProperty("optionalClientScopes")
            .EnumerateArray()
            .Select(s => s.GetString()!)
            .ToArray();

        IReadOnlySet<string> ResolveEffectiveScopes(string username)
        {
            var userRoles = users[username].GetProperty("realmRoles").EnumerateArray().Select(r => r.GetString()!).ToHashSet(StringComparer.Ordinal);
            return webDefaultScopes
                .Where(scope => !scopeRoleRequirements.TryGetValue(scope, out var reqRoles) || userRoles.Overlaps(reqRoles))
                .ToHashSet(StringComparer.Ordinal);
        }

        IReadOnlySet<string> ResolveRequestableWriteScopes(string username)
        {
            var userRoles = users[username].GetProperty("realmRoles").EnumerateArray().Select(r => r.GetString()!).ToHashSet(StringComparer.Ordinal);
            return webOptionalScopes
                .Where(scope => !scopeRoleRequirements.TryGetValue(scope, out var reqRoles) || userRoles.Overlaps(reqRoles))
                .ToHashSet(StringComparer.Ordinal);
        }

        var readerScopes = ResolveEffectiveScopes("reader");
        Assert.Contains("assets:read", readerScopes);
        Assert.DoesNotContain("workorders:read", readerScopes);
        Assert.DoesNotContain("changerequests:read", readerScopes);
        Assert.DoesNotContain("workorders:write", ResolveRequestableWriteScopes("reader"));
        Assert.DoesNotContain("changerequests:write", ResolveRequestableWriteScopes("reader"));

        var engineerScopes = ResolveEffectiveScopes("engineer");
        Assert.Contains("assets:read", engineerScopes);
        Assert.Contains("workorders:read", engineerScopes);
        Assert.Contains("changerequests:read", engineerScopes);
        Assert.DoesNotContain("workorders:write", ResolveRequestableWriteScopes("engineer"));
        Assert.DoesNotContain("changerequests:write", ResolveRequestableWriteScopes("engineer"));

        var docControlWriteScopes = ResolveRequestableWriteScopes("doccontrol");
        Assert.DoesNotContain("workorders:write", docControlWriteScopes);
        Assert.DoesNotContain("changerequests:write", docControlWriteScopes);

        var approverWriteScopes = ResolveRequestableWriteScopes("approver");
        Assert.Contains("workorders:write", approverWriteScopes);
        Assert.Contains("changerequests:write", approverWriteScopes);

        var adminWriteScopes = ResolveRequestableWriteScopes("admin");
        Assert.Contains("workorders:write", adminWriteScopes);
        Assert.Contains("changerequests:write", adminWriteScopes);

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
