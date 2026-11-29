using System.Reflection;
using System.Text.RegularExpressions;
using Hemou.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Hemou.Architecture.Tests;

public sealed partial class PersistenceSchemaConventionTests
{
    private static readonly Assembly InfrastructureAssembly = typeof(HemouWriteDbContext).Assembly;

    private static readonly HashSet<string> AllowedContextSchemas = new(StringComparer.OrdinalIgnoreCase)
    {
        "knowledge",
        "retrieval",
        "conversation",
        "workflow",
        "audit",
        "identity",
        "evaluation",
        "code",
        "software_knowledge"
    };

    private static readonly HashSet<string> AllowedMigrationSchemas = new(AllowedContextSchemas, StringComparer.OrdinalIgnoreCase)
    {
        "hemou_meta"
    };

    [Fact]
    public void EmbeddedSqlMigrations_ShouldOnlyCreateObjectsInKnownSchemas()
    {
        var sqlResources = InfrastructureAssembly.GetManifestResourceNames()
            .Where(n => n.EndsWith(".sql", StringComparison.OrdinalIgnoreCase))
            .ToArray();

        Assert.NotEmpty(sqlResources);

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
                    parts.Length == 2 && AllowedMigrationSchemas.Contains(parts[0]),
                    $"Table '{tableIdentifier}' in '{resourceName}' must use a known context schema.");
            }

            foreach (Match match in CreateIndexTargetRegex().Matches(sql))
            {
                var tableIdentifier = match.Groups[1].Value.Trim('"');
                var parts = tableIdentifier.Split('.');
                Assert.True(
                    parts.Length == 2 && AllowedMigrationSchemas.Contains(parts[0]),
                    $"Index target '{tableIdentifier}' in '{resourceName}' must use a known context schema.");
            }
        }
    }

    [Fact]
    public void EfCoreEntityConfigurations_ShouldResideInBoundedContextNamespace_AndMapToOwnSchema()
    {
        var configTypes = InfrastructureAssembly.GetTypes()
            .Where(t => t.GetInterfaces().Any(i =>
                i.IsGenericType && i.GetGenericTypeDefinition().Name == "IEntityTypeConfiguration`1"))
            .ToDictionary(
                t => t.GetInterfaces()
                    .First(i => i.IsGenericType && i.GetGenericTypeDefinition().Name == "IEntityTypeConfiguration`1")
                    .GetGenericArguments()[0],
                t => t);

        var options = new DbContextOptionsBuilder<HemouWriteDbContext>()
            .UseNpgsql("Host=localhost;Database=arch_check")
            .Options;

        using var dbContext = new HemouWriteDbContext(options);

        foreach (var entityType in dbContext.Model.GetEntityTypes())
        {
            Assert.True(
                configTypes.TryGetValue(entityType.ClrType, out var configType),
                $"Entity '{entityType.ClrType.FullName}' must have an explicit IEntityTypeConfiguration<>.");

            var ns = configType.Namespace ?? string.Empty;
            var expectedSchema = AllowedContextSchemas.FirstOrDefault(schema =>
            {
                var nsToken = schema.Replace("_", string.Empty, StringComparison.Ordinal);
                return ns.Contains($".{schema}.", StringComparison.OrdinalIgnoreCase) ||
                       ns.EndsWith($".{schema}", StringComparison.OrdinalIgnoreCase) ||
                       ns.Contains($".{nsToken}.", StringComparison.OrdinalIgnoreCase) ||
                       ns.EndsWith($".{nsToken}", StringComparison.OrdinalIgnoreCase);
            });

            Assert.True(
                expectedSchema is not null,
                $"EF configuration '{configType.FullName}' must reside under a bounded-context namespace.");

            Assert.Equal(expectedSchema, entityType.GetSchema(), StringComparer.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void InfrastructureContextFiles_ShouldNotReferenceForeignContextSchemasInSqlOrQueries()
    {
        var infraRoot = LocateInfrastructureSourceRoot();

        foreach (var contextDir in Directory.GetDirectories(infraRoot))
        {
            var contextName = Path.GetFileName(contextDir);
            var schemaName = string.Equals(contextName, "SoftwareKnowledge", StringComparison.OrdinalIgnoreCase)
                ? "software_knowledge"
                : contextName;
            if (!AllowedContextSchemas.Contains(schemaName))
                continue;

            foreach (var csFile in Directory.EnumerateFiles(contextDir, "*.cs", SearchOption.AllDirectories))
            {
                var content = File.ReadAllText(csFile);
                var violations = FindForeignSchemaReferences(schemaName, content);
                Assert.True(
                    violations.Count == 0,
                    $"File '{csFile}' in context '{contextName}' references foreign schema(s): {string.Join(", ", violations)}");
            }
        }
    }

    [Fact]
    public void SoftwareKnowledgeInfrastructure_ShouldContainNoRetrievalOrKnowledgeTableReferences()
    {
        var swRoot = Path.Combine(LocateInfrastructureSourceRoot(), "SoftwareKnowledge");
        Assert.True(Directory.Exists(swRoot), $"Expected directory '{swRoot}' to exist.");

        foreach (var csFile in Directory.EnumerateFiles(swRoot, "*.cs", SearchOption.AllDirectories))
        {
            var content = File.ReadAllText(csFile);
            Assert.DoesNotMatch(@"(?i)\bretrieval\.[a-z_][a-z0-9_]*\b", content);
            Assert.DoesNotMatch(@"(?i)\bknowledge\.[a-z_][a-z0-9_]*\b", content);
        }
    }

    [Fact]
    public void ForeignSchemaScanner_SelfTest_DetectsCrossContextSqlReference()
    {
        const string offendingSnippet = """
            const string sql = "SELECT id FROM knowledge.documents WHERE source = @source";
            """;

        var violations = FindForeignSchemaReferences("Retrieval", offendingSnippet);
        Assert.Contains("knowledge.", violations, StringComparer.OrdinalIgnoreCase);

        var allowed = FindForeignSchemaReferences("Knowledge", offendingSnippet);
        Assert.Empty(allowed);
    }

    private static List<string> FindForeignSchemaReferences(string ownerContext, string sourceText)
    {
        var violations = new List<string>();
        foreach (var schema in AllowedContextSchemas)
        {
            if (string.Equals(schema, ownerContext, StringComparison.OrdinalIgnoreCase))
                continue;

            var pattern = $@"\b(?:FROM|JOIN|INTO|UPDATE|TABLE)\s+{Regex.Escape(schema)}\.[a-z_][a-z0-9_]*\b";
            if (Regex.IsMatch(sourceText, pattern, RegexOptions.IgnoreCase))
                violations.Add($"{schema}.");
        }

        return violations;
    }

    private static string LocateInfrastructureSourceRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "src", "Hemou.Infrastructure");
            if (Directory.Exists(candidate))
                return candidate;
            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate src/Hemou.Infrastructure from test base directory.");
    }

    [GeneratedRegex(@"CREATE\s+TABLE\s+(?:IF\s+NOT\s+EXISTS\s+)?([""\w\.]+)", RegexOptions.IgnoreCase)]
    private static partial Regex CreateTableRegex();

    [GeneratedRegex(@"CREATE\s+(?:UNIQUE\s+)?INDEX\s+\S+\s+ON\s+([""\w\.]+)", RegexOptions.IgnoreCase)]
    private static partial Regex CreateIndexTargetRegex();
}
