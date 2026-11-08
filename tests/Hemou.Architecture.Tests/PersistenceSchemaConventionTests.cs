using System.Reflection;
using System.Text.RegularExpressions;

namespace Hemou.Architecture.Tests;

public sealed partial class PersistenceSchemaConventionTests
{
    private static readonly Assembly InfrastructureAssembly = typeof(Hemou.Infrastructure.Ai.AiProviderOptions).Assembly;

    private static readonly HashSet<string> AllowedContextSchemas = new(StringComparer.OrdinalIgnoreCase)
    {
        "knowledge",
        "retrieval",
        "conversation",
        "workflow",
        "audit",
        "identity",
        "evaluation",
        "code"
    };

    [Fact]
    public void EmbeddedSqlMigrations_ShouldUsePerContextSchemasForAllTables()
    {
        var sqlResources = InfrastructureAssembly.GetManifestResourceNames()
            .Where(n => n.EndsWith(".sql", StringComparison.OrdinalIgnoreCase))
            .ToArray();

        foreach (var resourceName in sqlResources)
        {
            using var stream = InfrastructureAssembly.GetManifestResourceStream(resourceName)!;
            using var reader = new StreamReader(stream);
            var sql = reader.ReadToEnd();

            foreach (Match match in CreateTableRegex().Matches(sql))
            {
                var tableIdentifier = match.Groups[1].Value.Trim('"');
                var parts = tableIdentifier.Split('.');
                Assert.True(
                    parts.Length == 2 && AllowedContextSchemas.Contains(parts[0]),
                    $"Table '{tableIdentifier}' in '{resourceName}' must use a per-context schema ({string.Join(", ", AllowedContextSchemas)}).");
            }
        }
    }

    [Fact]
    public void EfCoreEntityConfigurations_ShouldResideInBoundedContextNamespaces()
    {
        var configTypes = InfrastructureAssembly.GetTypes()
            .Where(t => t.GetInterfaces().Any(i =>
                i.IsGenericType && i.GetGenericTypeDefinition().Name == "IEntityTypeConfiguration`1"))
            .ToArray();

        foreach (var type in configTypes)
        {
            var ns = type.Namespace ?? string.Empty;
            var matchesContext = AllowedContextSchemas.Any(schema =>
                ns.Contains($".{schema}.", StringComparison.OrdinalIgnoreCase) ||
                ns.EndsWith($".{schema}", StringComparison.OrdinalIgnoreCase));

            Assert.True(
                matchesContext,
                $"EF configuration '{type.FullName}' must reside under a bounded-context namespace.");
        }
    }

    [GeneratedRegex(@"CREATE\s+TABLE\s+(?:IF\s+NOT\s+EXISTS\s+)?([""\w\.]+)", RegexOptions.IgnoreCase)]
    private static partial Regex CreateTableRegex();
}
