using Hemou.Domain.SoftwareKnowledge;
using Hemou.SharedKernel;

namespace Hemou.Domain.Tests;

public sealed class ApiContractDomainTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly string HashA = new('a', 64);
    private static readonly string HashB = new('b', 64);

    [Fact]
    public void Create_RejectsDuplicateOperationIdentifiers()
    {
        var definition = Definition(Operation("listPets"), Operation("listPets"));

        Assert.Throws<ArgumentException>(() => CreateContract(definition));
    }

    [Fact]
    public void ReplaceDefinition_WithInvalidDefinition_KeepsPriorValidOperations()
    {
        var contract = CreateContract(Definition(Operation("listPets"), Operation("createPet")));
        var priorFingerprint = contract.DependencyFingerprint;

        Assert.Throws<ArgumentException>(() => contract.ReplaceDefinition(
            null,
            HashB,
            Fingerprint(HashB),
            Definition(Operation("dup"), Operation("dup")),
            Now.AddMinutes(1)));

        Assert.Equal(["listPets", "createPet"], contract.Operations.Select(o => o.Identifier));
        Assert.Equal(HashA, contract.FileHash);
        Assert.Equal(priorFingerprint, contract.DependencyFingerprint);
    }

    [Fact]
    public void RequiresReindex_DetectsFileHashOrDependencyFingerprintChange()
    {
        var contract = CreateContract(Definition(Operation("listPets")));

        Assert.False(contract.RequiresReindex(HashA, Fingerprint(HashA)));
        Assert.True(contract.RequiresReindex(HashB, Fingerprint(HashA)));
        Assert.True(contract.RequiresReindex(HashA, DependencyFingerprint.Compute(
            [new("api/openapi.yaml", HashA), new("api/schemas/pet.yaml", HashB)])));
    }

    [Fact]
    public void DependencyFingerprint_IsOrderIndependent_AndSensitiveToReferencedFiles()
    {
        var a = DependencyFingerprint.Compute([new("b.yaml", HashB), new("a.yaml", HashA)]);
        var b = DependencyFingerprint.Compute([new("a.yaml", HashA), new("b.yaml", HashB)]);
        var c = DependencyFingerprint.Compute([new("a.yaml", HashA), new("b.yaml", HashA)]);

        Assert.Equal(a, b);
        Assert.NotEqual(a, c);
    }

    [Fact]
    public void ApplyRepositoryAcl_InheritsRepositoryAcl_AndOnlyMovesAclVersionForward()
    {
        var contract = CreateContract(Definition(Operation("listPets")));
        var newAcl = AccessControlList.Create([Principal.Parse("role:ops")]);

        Assert.True(contract.ApplyRepositoryAcl(newAcl, 3, Now));
        Assert.Equal(3, contract.AclVersion);
        Assert.Equal(["role:ops"], contract.AccessControlList.AllowedPrincipals.Select(p => p.ToString()));

        var staleAcl = AccessControlList.Create([Principal.Parse("role:dev")]);
        Assert.False(contract.ApplyRepositoryAcl(staleAcl, 2, Now));
        Assert.False(contract.ApplyRepositoryAcl(staleAcl, 3, Now));
        Assert.Equal(3, contract.AclVersion);
        Assert.Equal(["role:ops"], contract.AccessControlList.AllowedPrincipals.Select(p => p.ToString()));
    }

    [Fact]
    public void EffectiveAuth_MissingAtOperationAndRoot_IsUnknown_NeverAnonymous()
    {
        var auth = EffectiveAuthRequirement.Resolve(null, null);

        Assert.Equal(AuthRequirementKind.Unknown, auth.Kind);
        Assert.False(auth.AllowsAnonymous);
    }

    [Fact]
    public void EffectiveAuth_AppliesInheritanceOverrideAndAnonymousRules()
    {
        IReadOnlyList<AuthRequirementAlternative> root = [Alt("bearer")];

        var inherited = EffectiveAuthRequirement.Resolve(null, root);
        Assert.Equal(AuthRequirementKind.Requirements, inherited.Kind);
        Assert.Equal("bearer", Assert.Single(Assert.Single(inherited.Alternatives).Schemes).SchemeName);

        var overridden = EffectiveAuthRequirement.Resolve([Alt("apiKey", "mtls")], root);
        Assert.Equal(["apiKey", "mtls"], Assert.Single(overridden.Alternatives).Schemes.Select(s => s.SchemeName));

        Assert.Equal(AuthRequirementKind.Anonymous, EffectiveAuthRequirement.Resolve([], root).Kind);
        Assert.Equal(AuthRequirementKind.Anonymous, EffectiveAuthRequirement.Resolve(null, []).Kind);

        var optional = EffectiveAuthRequirement.Resolve([Alt("bearer"), Alt()], null);
        Assert.Equal(AuthRequirementKind.Requirements, optional.Kind);
        Assert.True(optional.AllowsAnonymous);
    }

    private static AuthRequirementAlternative Alt(params string[] schemes) =>
        new(schemes.Select(s => new AuthSchemeRequirement(s)));

    private static ApiOperationDescriptor Operation(string identifier) =>
        new(ApiOperationKind.HttpEndpoint, identifier, "GET", "/pets", null, null, null, EffectiveAuthRequirement.Unknown);

    private static ApiContractDefinition Definition(params ApiOperationDescriptor[] operations) =>
        new(ContractKind.OpenApi, new ContractVersion("3.1.0", "1.0"), "Pets", [], operations);

    private static DependencyFingerprint Fingerprint(string mainHash) =>
        DependencyFingerprint.Compute([new("api/openapi.yaml", mainHash)]);

    private static ApiContract CreateContract(ApiContractDefinition definition) =>
        ApiContract.Create(
            ApiContractId.New(),
            RepoId.New(),
            "order-service",
            RelativePath.Parse("api/openapi.yaml"),
            CommitSha.Parse(new string('1', 40)),
            HashA,
            Fingerprint(HashA),
            definition,
            AccessControlList.Create([Principal.Parse("role:dev")]),
            1,
            Now);
}
