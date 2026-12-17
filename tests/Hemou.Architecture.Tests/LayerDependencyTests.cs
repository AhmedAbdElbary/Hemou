using System.Reflection;
using System.Runtime.CompilerServices;
using NetArchTest.Rules;

namespace Hemou.Architecture.Tests;

public sealed class LayerDependencyTests
{
    private static readonly Assembly SharedKernelAssembly = typeof(Hemou.SharedKernel.IDomainEvent).Assembly;
    private static readonly Assembly DomainAssembly = typeof(Hemou.Domain.Knowledge.KnowledgeSourceKind).Assembly;
    private static readonly Assembly ApplicationAssembly = typeof(Hemou.Application.DependencyInjection).Assembly;
    private static readonly Assembly InfrastructureAssembly = typeof(Hemou.Infrastructure.Ai.AiProviderOptions).Assembly;
    private static readonly Assembly ParseWorkerAssembly = typeof(Hemou.ParseWorker.DocxParser).Assembly;

    [Fact]
    public void SharedKernel_ShouldHaveNoDependenciesOnOuterLayers()
    {
        var result = Types.InAssembly(SharedKernelAssembly)
            .ShouldNot()
            .HaveDependencyOnAny("Hemou.Domain", "Hemou.Application", "Hemou.Infrastructure", "Hemou.Api")
            .GetResult();

        Assert.True(result.IsSuccessful, FormatFailures(result));
    }

    [Fact]
    public void Domain_ShouldHaveNoDependenciesOnApplicationInfrastructureOrApi()
    {
        var result = Types.InAssembly(DomainAssembly)
            .ShouldNot()
            .HaveDependencyOnAny("Hemou.Application", "Hemou.Infrastructure", "Hemou.Api")
            .GetResult();

        Assert.True(result.IsSuccessful, FormatFailures(result));
    }

    [Fact]
    public void Application_ShouldHaveNoDependenciesOnInfrastructureOrApi()
    {
        var result = Types.InAssembly(ApplicationAssembly)
            .ShouldNot()
            .HaveDependencyOnAny("Hemou.Infrastructure", "Hemou.Api")
            .GetResult();

        Assert.True(result.IsSuccessful, FormatFailures(result));
    }

    [Fact]
    public void Infrastructure_ShouldHaveNoDependenciesOnApi()
    {
        var result = Types.InAssembly(InfrastructureAssembly)
            .ShouldNot()
            .HaveDependencyOn("Hemou.Api")
            .GetResult();

        Assert.True(result.IsSuccessful, FormatFailures(result));
    }

    [Fact]
    public void SharedKernelAndDomain_ShouldBePure_WithZeroFrameworkOrVendorPackages()
    {
        string[] forbiddenPrefixes =
        [
            "Microsoft.",
            "EntityFramework",
            "Npgsql",
            "Pgvector",
            "Dapper",
            "DbUp",
            "Mediator",
            "MediatR",
            "Ollama",
            "AspNetCore"
        ];

        foreach (var assembly in new[] { SharedKernelAssembly, DomainAssembly })
        {
            var referenced = assembly.GetReferencedAssemblies()
                .Select(a => a.Name ?? string.Empty)
                .ToArray();

            foreach (var prefix in forbiddenPrefixes)
            {
                Assert.DoesNotContain(referenced, name =>
                    name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
            }
        }
    }

    [Fact]
    public void Application_ShouldNotReferenceVendorSpecificPackages()
    {
        string[] forbiddenVendors =
        [
            "Npgsql",
            "Pgvector",
            "Microsoft.EntityFrameworkCore",
            "Dapper",
            "DbUp",
            "OllamaSharp",
            "Microsoft.AspNetCore"
        ];

        var referenced = ApplicationAssembly.GetReferencedAssemblies()
            .Select(a => a.Name ?? string.Empty)
            .ToArray();

        foreach (var vendor in forbiddenVendors)
        {
            Assert.DoesNotContain(referenced, name =>
                name.StartsWith(vendor, StringComparison.OrdinalIgnoreCase));
        }
    }

    [Fact]
    public void DomainAndApplication_ShouldNeverReferenceCorpusGeneratorOrPdfPig()
    {
        string[] forbidden = ["Hemou.CorpusGenerator", "PdfPig", "UglyToad.PdfPig"];

        foreach (var assembly in new[] { SharedKernelAssembly, DomainAssembly, ApplicationAssembly })
        {
            var referenced = assembly.GetReferencedAssemblies()
                .Select(a => a.Name ?? string.Empty)
                .ToArray();

            foreach (var pkg in forbidden)
            {
                Assert.DoesNotContain(referenced, name =>
                    name.StartsWith(pkg, StringComparison.OrdinalIgnoreCase));
            }
        }
    }

    private static string FormatFailures(TestResult result) =>
        result.FailingTypeNames is { Count: > 0 }
            ? $"Architecture rule violated by: {string.Join(", ", result.FailingTypeNames)}"
            : "Architecture rule violated.";

    [Fact]
    public void ParseWorker_ShouldHaveNoNetworkOrDatabaseOrApiDependencies()
    {
        var result = Types.InAssembly(ParseWorkerAssembly)
            .ShouldNot()
            .HaveDependencyOnAny("Hemou.Api", "Hemou.Infrastructure", "System.Net.Http")
            .GetResult();

        Assert.True(result.IsSuccessful, FormatFailures(result));

        var referenced = ParseWorkerAssembly.GetReferencedAssemblies()
            .Select(a => a.Name ?? string.Empty)
            .ToArray();

        foreach (var forbidden in new[] { "Npgsql", "Microsoft.EntityFrameworkCore", "Microsoft.AspNetCore", "System.Net.Http" })
        {
            Assert.DoesNotContain(referenced, name =>
                name.StartsWith(forbidden, StringComparison.OrdinalIgnoreCase));
        }
    }

    [Fact]
    public void ApiEndpoints_ShouldNotDependOnInfrastructureAdmin()
    {
        var apiAssembly = typeof(Hemou.Api.Endpoints.AdminEndpoints).Assembly;
        var result = Types.InAssembly(apiAssembly)
            .That()
            .ResideInNamespace("Hemou.Api.Endpoints")
            .ShouldNot()
            .HaveDependencyOn("Hemou.Infrastructure.Admin")
            .GetResult();

        Assert.True(result.IsSuccessful, FormatFailures(result));
    }

    [Fact]
    public void SourceAssemblies_ShouldHaveNoNestedTypes()
    {
        var srcAssemblies = new[]
        {
            SharedKernelAssembly,
            DomainAssembly,
            ApplicationAssembly,
            InfrastructureAssembly,
            ParseWorkerAssembly,
            typeof(Hemou.Api.Endpoints.AdminEndpoints).Assembly
        };

        var violations = new List<string>();
        foreach (var assembly in srcAssemblies)
        {
            foreach (var type in assembly.GetTypes())
            {
                if (!type.IsNested || IsCompilerGenerated(type))
                    continue;

                violations.Add($"{assembly.GetName().Name}: {type.FullName}");
            }
        }

        Assert.True(violations.Count == 0, $"Nested types found in src assemblies: {string.Join(", ", violations)}");
    }

    private static bool IsCompilerGenerated(Type type)
    {
        for (var current = type; current is not null; current = current.DeclaringType)
        {
            if (current.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false) ||
                current.Name.StartsWith('<') ||
                (current.Namespace?.StartsWith("System.Text.RegularExpressions.Generated", StringComparison.Ordinal) ?? false))
            {
                return true;
            }
        }
        return false;
    }
}
