namespace Hemou.SharedKernel;

/// <summary>
/// Persisted actor and ACL columns store a data subject either as the raw OIDC subject or as the canonical
/// <c>user:&lt;subject&gt;</c> principal, so DSR export and deletion must match both forms.
/// </summary>
public static class DataSubjectPrincipals
{
    public static string[] ForSubject(string subjectId)
    {
        if (string.IsNullOrWhiteSpace(subjectId))
            throw new ArgumentException("Subject identifier cannot be empty.", nameof(subjectId));

        var trimmed = subjectId.Trim();
        var principal = Principal.Parse(trimmed);
        var raw = principal.Kind == PrincipalKind.User ? principal.Identifier : trimmed;
        var canonical = new Principal(PrincipalKind.User, raw).ToString();

        return string.Equals(raw, canonical, StringComparison.Ordinal) ? [raw] : [raw, canonical];
    }
}
