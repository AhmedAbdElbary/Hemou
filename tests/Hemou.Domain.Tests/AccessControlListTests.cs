using Hemou.SharedKernel;

namespace Hemou.Domain.Tests;

public sealed class AccessControlListTests
{
    [Fact]
    public void Create_EmptyPrincipals_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() => AccessControlList.Create([]));
    }

    [Fact]
    public void IsAllowed_NullOrUnmatchedPrincipals_ReturnsFalse_DenyByDefault()
    {
        var acl = AccessControlList.Create([new Principal(PrincipalKind.Role, "Engineer")]);

        Assert.False(acl.IsAllowed(null));
        Assert.False(acl.IsAllowed([]));
        Assert.False(acl.IsAllowed([new Principal(PrincipalKind.Role, "Reader")]));
    }

    [Fact]
    public void IsAllowed_MatchingPrincipal_ReturnsTrue()
    {
        var engineer = new Principal(PrincipalKind.Role, "Engineer");
        var acl = AccessControlList.Create([engineer]);

        Assert.True(acl.IsAllowed([new Principal(PrincipalKind.Role, "Reader"), engineer]));
    }
}
