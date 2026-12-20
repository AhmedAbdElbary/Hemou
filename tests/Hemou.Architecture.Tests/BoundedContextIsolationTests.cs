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
        var allTypes = Types.InAssemblies(EnforcedAssemblies);
        var result = CheckContextPair(allTypes, sourceContext, targetContext);

        Assert.True(result.IsSuccess, result.FailureMessage);
    }

    [Fact]
    public void BoundedContextIsolationRule_ShouldDetectNonContractMethodBodyDependency_AndAllowContracts()
    {
        var testAssemblyTypes = Types.InAssembly(typeof(BoundedContextIsolationTests).Assembly);

        var violation = CheckContextPair(testAssemblyTypes, "Knowledge", "Retrieval");
        Assert.False(violation.IsSuccess);
        Assert.Contains(
            "Hemou.Application.Knowledge.ArchFixture.ViolatingService",
            violation.FailureMessage,
            StringComparison.Ordinal);

        var allowed = CheckContextPair(testAssemblyTypes, "Conversation", "Retrieval");
        Assert.True(allowed.IsSuccess, allowed.FailureMessage);
    }

    [Fact]
    public void RetrievalNamespaces_ShouldNeverDependOnKnowledgeBlockLocator()
    {
        var allTypes = Types.InAssemblies(EnforcedAssemblies);
        var result = allTypes
            .That()
            .ResideInNamespace("Hemou.Domain.Retrieval")
            .Or()
            .ResideInNamespace("Hemou.Application.Retrieval")
            .Or()
            .ResideInNamespace("Hemou.Infrastructure.Retrieval")
            .ShouldNot()
            .HaveDependencyOn("Hemou.Domain.Knowledge.Parsing.BlockLocator")
            .GetResult();

        Assert.True(result.IsSuccessful, $"Retrieval depends on BlockLocator: {string.Join(", ", result.FailingTypeNames ?? [])}");
    }

    [Fact]
    public void QueryRouterAndHybridSearch_ShouldNotDependOnKnowledgeOrSoftwareKnowledgeDomain()
    {
        var allTypes = Types.InAssemblies(EnforcedAssemblies);
        var result = allTypes
            .That()
            .HaveNameStartingWith("RuleAndLlmQueryRouter")
            .Or()
            .HaveNameStartingWith("QueryRouterOptions")
            .Or()
            .HaveNameStartingWith("IQueryRouter")
            .Or()
            .HaveNameStartingWith("HybridSearchQueryHandler")
            .Or()
            .HaveNameStartingWith("QueryRoutingPlan")
            .ShouldNot()
            .HaveDependencyOnAny("Hemou.Domain.SoftwareKnowledge", "Hemou.Domain.Knowledge")
            .GetResult();

        Assert.True(result.IsSuccessful, $"Router/handler depends on Knowledge tables: {string.Join(", ", result.FailingTypeNames ?? [])}");
        Assert.NotEmpty(allTypes.That().HaveNameStartingWith("RuleAndLlmQueryRouter").GetTypes());
    }

    [Fact]
    public void Retrieval_ShouldReachServiceGraphOnlyThroughReadContract()
    {
        var allTypes = Types.InAssemblies(EnforcedAssemblies);
        var isolation = allTypes
            .That()
            .ResideInNamespaceStartingWith("Hemou.Application.Retrieval")
            .Or()
            .ResideInNamespaceStartingWith("Hemou.Infrastructure.Retrieval")
            .ShouldNot()
            .HaveDependencyOnAny(
                "Hemou.Domain.SoftwareKnowledge.Graph",
                "Hemou.Application.SoftwareKnowledge.Graph",
                "Hemou.Infrastructure.SoftwareKnowledge")
            .GetResult();

        Assert.True(isolation.IsSuccessful, $"Retrieval depends on service-graph internals: {string.Join(", ", isolation.FailingTypeNames ?? [])}");

        var expander = allTypes
            .That()
            .HaveName("GraphRagExpander")
            .Should()
            .HaveDependencyOn("Hemou.Application.SoftwareKnowledge.Contracts.IServiceGraphReadService")
            .GetResult();

        Assert.True(expander.IsSuccessful, $"GraphRagExpander must use IServiceGraphReadService: {string.Join(", ", expander.FailingTypeNames ?? [])}");
        Assert.NotEmpty(allTypes.That().HaveName("GraphRagExpander").GetTypes());
    }

    [Fact]
    public void Conversation_ShouldNeverDependOnWorkflowDomainOrInfrastructure()
    {
        var allTypes = Types.InAssemblies(EnforcedAssemblies);
        var result = allTypes
            .That()
            .ResideInNamespace("Hemou.Domain.Conversation")
            .Or()
            .ResideInNamespace("Hemou.Application.Conversation")
            .Or()
            .ResideInNamespace("Hemou.Infrastructure.Conversation")
            .ShouldNot()
            .HaveDependencyOnAny("Hemou.Domain.Workflow", "Hemou.Infrastructure.Workflow")
            .GetResult();

        Assert.True(result.IsSuccessful, $"Conversation depends on Workflow Domain/Infrastructure: {string.Join(", ", result.FailingTypeNames ?? [])}");
    }

    [Fact]
    public void Workflow_ShouldNeverDependOnKnowledgeOrRetrieval()
    {
        var allTypes = Types.InAssemblies(EnforcedAssemblies);
        var result = allTypes
            .That()
            .ResideInNamespace("Hemou.Domain.Workflow")
            .Or()
            .ResideInNamespace("Hemou.Application.Workflow")
            .Or()
            .ResideInNamespace("Hemou.Infrastructure.Workflow")
            .ShouldNot()
            .HaveDependencyOnAny(
                "Hemou.Domain.Knowledge",
                "Hemou.Application.Knowledge",
                "Hemou.Infrastructure.Knowledge",
                "Hemou.Domain.Retrieval",
                "Hemou.Application.Retrieval",
                "Hemou.Infrastructure.Retrieval")
            .GetResult();

        Assert.True(result.IsSuccessful, $"Workflow depends on Knowledge/Retrieval: {string.Join(", ", result.FailingTypeNames ?? [])}");
    }

    [Fact]
    public void SoftwareKnowledge_ShouldNeverDependOnRetrievalDomainOrInfrastructure()
    {
        var allTypes = Types.InAssemblies(EnforcedAssemblies);
        var result = allTypes
            .That()
            .ResideInNamespace("Hemou.Domain.SoftwareKnowledge")
            .Or()
            .ResideInNamespace("Hemou.Application.SoftwareKnowledge")
            .Or()
            .ResideInNamespace("Hemou.Infrastructure.SoftwareKnowledge")
            .ShouldNot()
            .HaveDependencyOnAny("Hemou.Domain.Retrieval", "Hemou.Infrastructure.Retrieval")
            .GetResult();

        Assert.True(
            result.IsSuccessful,
            $"SoftwareKnowledge depends on Retrieval Domain/Infrastructure: {string.Join(", ", result.FailingTypeNames ?? [])}");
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

    private static (bool IsSuccess, string FailureMessage) CheckContextPair(
        Types allTypes,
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

        var targetAppNs = $"Hemou.Application.{targetContext}";
        var allowedContractNs = $"Hemou.Application.{targetContext}.Contracts";

        var nonContractAppTypeNames = allTypes
            .That()
            .ResideInNamespace(targetAppNs)
            .GetTypes()
            .Where(t => !IsInNamespaceOrSubnamespace(t.Namespace, allowedContractNs))
            .Select(t => t.FullName!)
            .Where(name => !string.IsNullOrEmpty(name))
            .ToArray();

        foreach (var sourceNs in sourcePatterns)
        {
            var domainInfraResult = allTypes
                .That()
                .ResideInNamespace(sourceNs)
                .ShouldNot()
                .HaveDependencyOnAny(forbiddenTargets)
                .GetResult();

            if (!domainInfraResult.IsSuccessful)
            {
                return (
                    false,
                    $"Context '{sourceContext}' ({sourceNs}) illegally depends on '{targetContext}': {string.Join(", ", domainInfraResult.FailingTypeNames ?? [])}");
            }

            if (nonContractAppTypeNames.Length > 0)
            {
                var appResult = allTypes
                    .That()
                    .ResideInNamespace(sourceNs)
                    .ShouldNot()
                    .HaveDependencyOnAny(nonContractAppTypeNames)
                    .GetResult();

                if (!appResult.IsSuccessful)
                {
                    return (
                        false,
                        $"Context '{sourceContext}' ({sourceNs}) illegally depends on non-Contract '{targetContext}' Application types: {string.Join(", ", appResult.FailingTypeNames ?? [])}");
                }
            }
        }

        return (true, string.Empty);
    }

    private static bool IsInNamespaceOrSubnamespace(string? ns, string prefix) =>
        ns is not null &&
        (string.Equals(ns, prefix, StringComparison.Ordinal) ||
         ns.StartsWith(prefix + ".", StringComparison.Ordinal));
}
