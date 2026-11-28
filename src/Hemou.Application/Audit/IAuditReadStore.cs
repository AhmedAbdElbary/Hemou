using Hemou.Domain.Audit;

namespace Hemou.Application.Audit;

public interface IAuditReadStore
{
    Task<IReadOnlyList<AuditEntryDto>> ListAsync(AuditFilter filter, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<AuditVerificationEntry>> GetAllForVerificationAsync(CancellationToken cancellationToken = default);
}
