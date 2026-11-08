using System.Reflection;
using NetArchTest.Rules;

namespace Hemou.Architecture.Tests;

public sealed class BoundedContextIsolationTests
{
    private static readonly string[] BoundedContexts =
    [
        "Knowledge",
        "Retrieval",
        "Conversation",
        "Workflow",
        "Audit",
        "Identity",
        "Evaluation",
        "SoftwareKnowledge"
    ];

    private static readonly Assembly[] EnforcedAssemblies =
    [
        typeof(Hemou.Domain.Knowledge.KnowledgeSourceKind).Assembly,
        typeof(Hemou.Application.DependencyInjection).Assembly,
        typeof(Hemou.Infrastructure.Ai.AiProviderOptions).Assembly
    ];

    [Theory]
    [MemberData(nameof(GetContextPairs))]
    public void BoundedContext_ShouldNotDependOnOtherContext_ExceptPublicApplicationContracts(
        string sourceContext,
        string targetContext)
    {
        var sourcePatterns = new[]
        {
            $"Hemou.Domain.{sourceContext}",
            $"Hemou.Application.{sourceContext}",
            $"Hemou.Infrastructure.{sourceContext}"
        };

        var forbiddenTargets = new[]
        {
            $"Hemou.Domain.{targetContext}",
            $"Hemou.Infrastructure.{targetContext}"
        };

        // Within Application, non-Contract namespaces of another context are also forbidden;
        // only Hemou.Application.<TargetContext>.Contracts is permitted.
        var allTypes = Types.InAssemblies(EnforcedAssemblies);

        foreach (var sourceNs in sourcePatterns)
        {
            var result = allTypes
                .That()
                .ResideInNamespace(sourceNs)
                .ShouldNot()
                .HaveDependencyOnAny(forbiddenTargets)
                .GetResult();

            Assert.True(
                result.IsSuccessful,
                $"Context '{sourceContext}' ({sourceNs}) illegally depends on '{targetContext}': {string.Join(", ", result.FailingTypeNames ?? [])}");

            // Check Application non-Contract dependency on target Application context
            var targetAppNs = $"Hemou.Application.{targetContext}";
            var allowedContractNs = $"Hemou.Application.{targetContext}.Contracts";

            var appDependencies = allTypes
                .That()
                .ResideInNamespace(sourceNs)
                .And()
                .HaveDependencyOn(targetAppNs)
                .GetTypes()
                .Where(t => !IsAllowedContractDependencyOnly(t, targetAppNs, allowedContractNs))
                .Select(t => t.FullName)
                .ToArray();

            Assert.Empty(appDependencies);
        }
    }

    public static IEnumerable<object[]> GetContextPairs()
    {
        foreach (var source in BoundedContexts)
        {
            foreach (var target in BoundedContexts)
            {
                if (!string.Equals(source, target, StringComparison.Ordinal))
                    yield return [source, target];
            }
        }
    }

    private static bool IsAllowedContractDependencyOnly(
        Type type,
        string targetAppNs,
        string allowedContractNs)
    {
        var referencedTypes = type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static)
            .Select(f => f.FieldType)
            .Concat(type.GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static).Select(p => p.PropertyType))
            .Concat(type.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance).SelectMany(c => c.GetParameters().Select(p => p.ParameterType)))
            .Concat(type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
                .SelectMany(m => m.GetParameters().Select(p => p.ParameterType).Append(m.ReturnType)));

        foreach (var dep in referencedTypes)
        {
            var ns = dep.Namespace;
            if (ns is null)
                continue;

            if ((ns == targetAppNs || ns.StartsWith(targetAppNs + ".", StringComparison.Ordinal))
                && ns != allowedContractNs
                && !ns.StartsWith(allowedContractNs + ".", StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }
}
