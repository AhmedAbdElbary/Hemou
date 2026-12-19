using System.CodeDom.Compiler;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Hemou.Architecture.Tests;

public sealed class SourceFileConventionTests
{
    private static readonly Assembly[] ProductionAssemblies =
    [
        typeof(Hemou.SharedKernel.Result).Assembly,
        typeof(Hemou.Domain.Knowledge.KnowledgeSourceKind).Assembly,
        typeof(Hemou.Application.DependencyInjection).Assembly,
        typeof(Hemou.Infrastructure.Ai.AiProviderOptions).Assembly,
        typeof(Program).Assembly
    ];

    [Fact]
    public void ProductionAssemblies_ShouldNotDeclareNestedTypes()
    {
        var nested = ProductionAssemblies
            .SelectMany(a => a.GetTypes())
            .Where(t => t.IsNested && !IsGenerated(t))
            .Select(t => t.FullName)
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.True(nested.Length == 0, "Nested types must be extracted to their own files: " + string.Join(", ", nested));
    }

    private static bool IsGenerated(Type type)
    {
        for (var current = type; current is not null; current = current.DeclaringType)
        {
            if (current.Name.Contains('<', StringComparison.Ordinal) ||
                current.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false) ||
                current.IsDefined(typeof(GeneratedCodeAttribute), inherit: false))
            {
                return true;
            }
        }

        return false;
    }
}
