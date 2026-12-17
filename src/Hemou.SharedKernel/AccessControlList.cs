namespace Hemou.SharedKernel;

/// <summary>
/// Immutable, non-empty set of allowed principals enforcing deny-by-default access control.
/// </summary>
public sealed class AccessControlList
{
    private readonly HashSet<Principal> _allowed;

    private AccessControlList(IEnumerable<Principal> principals)
    {
        _allowed = new HashSet<Principal>(principals);
        if (_allowed.Count == 0)
            throw new ArgumentException("AccessControlList must contain at least one principal (deny-by-default).", nameof(principals));
    }

    public IReadOnlyCollection<Principal> AllowedPrincipals => _allowed;

    public static AccessControlList Create(IEnumerable<Principal> principals)
    {
        ArgumentNullException.ThrowIfNull(principals);
        return new AccessControlList(principals);
    }

    public bool IsAllowed(IEnumerable<Principal>? callerPrincipals)
    {
        if (callerPrincipals is null)
            return false;

        foreach (var principal in callerPrincipals)
        {
            if (_allowed.Contains(principal))
                return true;
        }

        return false;
    }
}
