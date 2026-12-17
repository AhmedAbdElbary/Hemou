using Hemou.Domain.Knowledge;
using Hemou.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Hemou.Infrastructure.Knowledge.Ingestion;

public sealed class EfDocumentRepository(HemouWriteDbContext dbContext) : IDocumentRepository
{
    public async Task<Document?> GetAsync(Guid id, CancellationToken cancellationToken = default) =>
        await dbContext.Set<Document>()
            .Include(d => d.ExtractedFields)
            .FirstOrDefaultAsync(d => d.Id == id, cancellationToken);

    public async Task<Document?> GetBySourceAndExternalIdAsync(
        string source,
        string externalId,
        CancellationToken cancellationToken = default) =>
        await dbContext.Set<Document>()
            .Include(d => d.ExtractedFields)
            .FirstOrDefaultAsync(d => d.Source == source && d.ExternalId == externalId, cancellationToken);

    public async Task<IReadOnlyList<Document>> ListBySourceAsync(
        string source,
        CancellationToken cancellationToken = default) =>
        await dbContext.Set<Document>()
            .Where(d => d.Source == source && d.Status != DocumentStatus.Deleted)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Document>> ListByRevisionGroupAsync(
        Guid revisionGroupId,
        CancellationToken cancellationToken = default)
    {
        var dbDocs = await dbContext.Set<Document>()
            .Where(d => d.RevisionGroupId == revisionGroupId && d.Status != DocumentStatus.Deleted)
            .ToListAsync(cancellationToken);

        var localDocs = dbContext.Set<Document>().Local
            .Where(d => d.RevisionGroupId == revisionGroupId && d.Status != DocumentStatus.Deleted);

        foreach (var local in localDocs)
        {
            if (dbDocs.All(d => d.Id != local.Id))
                dbDocs.Add(local);
        }

        return dbDocs;
    }

    public async Task<IReadOnlyList<Document>> ListChildrenAsync(
        Guid parentDocumentId,
        CancellationToken cancellationToken = default) =>
        await dbContext.Set<Document>()
            .Include(d => d.ExtractedFields)
            .Where(d => d.ParentDocumentId == parentDocumentId && d.Status != DocumentStatus.Deleted)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Document>> ListForReprocessAsync(
        string? source,
        bool onlyOutdated,
        CancellationToken cancellationToken = default)
    {
        var query = dbContext.Set<Document>()
            .Include(d => d.ExtractedFields)
            .Where(d => d.Status != DocumentStatus.Deleted);

        if (!string.IsNullOrWhiteSpace(source))
            query = query.Where(d => d.Source == source);

        if (onlyOutdated)
        {
            query = query.Where(d =>
                d.IsOutdated ||
                d.Status == DocumentStatus.Unsupported ||
                d.Status == DocumentStatus.NeedsOcr ||
                d.Status == DocumentStatus.Failed);
        }

        return await query.ToListAsync(cancellationToken);
    }

    public async Task<Document> ReloadFreshAsync(Document document, CancellationToken cancellationToken = default)
    {
        var entry = dbContext.Entry(document);
        if (entry.State == EntityState.Detached || entry.State == EntityState.Added)
            return document;

        foreach (var fieldEntry in dbContext.ChangeTracker.Entries<Domain.Knowledge.Extraction.ExtractedField>()
                     .Where(e => e.Entity.DocumentId == document.Id)
                     .ToList())
        {
            fieldEntry.State = EntityState.Detached;
        }

        entry.State = EntityState.Detached;

        var fresh = await dbContext.Set<Document>()
            .Include(d => d.ExtractedFields)
            .FirstOrDefaultAsync(d => d.Id == document.Id, cancellationToken);

        return fresh ?? document;
    }

    public void Add(Document document) =>
        dbContext.Set<Document>().Add(document);

    public void Remove(Document document) =>
        dbContext.Set<Document>().Remove(document);
}
