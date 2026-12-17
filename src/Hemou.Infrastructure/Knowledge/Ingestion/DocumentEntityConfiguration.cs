using System.Text.Json;
using Hemou.Domain.Knowledge;
using Hemou.Domain.Knowledge.Classification;
using Hemou.Domain.Knowledge.Revisions;
using Hemou.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Hemou.Infrastructure.Knowledge.Ingestion;

public sealed class DocumentEntityConfiguration : IEntityTypeConfiguration<Document>
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public void Configure(EntityTypeBuilder<Document> builder)
    {
        builder.ToTable("documents", "knowledge");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(x => x.Source).HasColumnName("source").IsRequired();
        builder.Property(x => x.ExternalId).HasColumnName("external_id").IsRequired();
        builder.Property(x => x.Title).HasColumnName("title").IsRequired();
        builder.Property(x => x.FileName).HasColumnName("file_name").IsRequired();
        builder.Property(x => x.Extension).HasColumnName("extension").IsRequired();
        builder.Property(x => x.DeclaredMimeType).HasColumnName("declared_mime_type").IsRequired();

        builder.Property(x => x.DetectedMimeType)
            .HasColumnName("detected_mime_type")
            .HasConversion(m => m.Value, v => MimeType.Parse(v))
            .IsRequired();

        builder.Property(x => x.Size)
            .HasColumnName("size_bytes")
            .HasConversion(s => s.Value, v => ByteSize.From(v))
            .IsRequired();

        builder.Property(x => x.BlobHash)
            .HasColumnName("blob_hash")
            .HasColumnType("char(64)")
            .HasConversion(h => h.Value, v => BlobHash.Parse(v.TrimEnd()))
            .IsRequired();

        builder.Property(x => x.ContentHash)
            .HasColumnName("content_hash")
            .HasColumnType("char(64)")
            .HasConversion(h => h.Value, v => ContentHash.Parse(v.TrimEnd()))
            .IsRequired();

        builder.Property(x => x.Level)
            .HasColumnName("level")
            .HasConversion(l => l.ToString(), v => Enum.Parse<ProcessingLevel>(v))
            .IsRequired();

        builder.Property(x => x.Status)
            .HasColumnName("status")
            .HasConversion(s => s.ToString(), v => Enum.Parse<DocumentStatus>(v))
            .IsRequired();

        builder.Property(x => x.DocumentType).HasColumnName("document_type").IsRequired();

        builder.Property<Dictionary<string, string>>("_metadata")
            .HasColumnName("metadata")
            .HasColumnType("jsonb")
            .HasConversion(
                d => JsonSerializer.Serialize(d, JsonOptions),
                s => JsonSerializer.Deserialize<Dictionary<string, string>>(s, JsonOptions) ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
                new ValueComparer<Dictionary<string, string>>(
                    (a, b) => a != null && b != null && a.Count == b.Count && !a.Except(b).Any(),
                    d => d.Aggregate(0, (h, kv) => HashCode.Combine(h, kv.Key, kv.Value)),
                    d => new Dictionary<string, string>(d, StringComparer.OrdinalIgnoreCase)))
            .IsRequired();
        builder.Ignore(x => x.Metadata);

        builder.Property<List<string>>("_warnings")
            .HasColumnName("warnings")
            .HasColumnType("jsonb")
            .HasConversion(
                w => JsonSerializer.Serialize(w, JsonOptions),
                s => JsonSerializer.Deserialize<List<string>>(s, JsonOptions) ?? new List<string>(),
                new ValueComparer<List<string>>(
                    (a, b) => a != null && b != null && a.SequenceEqual(b),
                    w => w.Aggregate(0, (h, s) => HashCode.Combine(h, s)),
                    w => w.ToList()))
            .IsRequired();
        builder.Ignore(x => x.Warnings);

        builder.Property(x => x.Acl)
            .HasColumnName("allowed_principals")
            .HasColumnType("text[]")
            .HasConversion(
                acl => acl.AllowedPrincipals.Select(p => p.ToString()).ToArray(),
                arr => AccessControlList.Create(arr.Select(Principal.Parse)),
                new ValueComparer<AccessControlList>(
                    (a, b) => a != null && b != null && a.AllowedPrincipals.ToHashSet().SetEquals(b.AllowedPrincipals),
                    acl => acl.AllowedPrincipals.Aggregate(0, (h, p) => HashCode.Combine(h, p)),
                    acl => AccessControlList.Create(acl.AllowedPrincipals)))
            .IsRequired();

        builder.Property(x => x.IsAclOverridden).HasColumnName("acl_overridden").IsRequired();
        builder.Property(x => x.AclOverriddenBy).HasColumnName("acl_overridden_by");
        builder.Property(x => x.AclOverriddenAtUtc).HasColumnName("acl_overridden_at");
        builder.Property(x => x.ParserName).HasColumnName("parser_name");
        builder.Property(x => x.ParserVersion).HasColumnName("parser_version");
        builder.Property(x => x.ClassificationConfidence).HasColumnName("classification_confidence");
        builder.Property(x => x.ClassificationMethod)
            .HasColumnName("classification_method")
            .HasConversion(
                m => m.HasValue ? m.Value.ToString() : null,
                v => string.IsNullOrWhiteSpace(v) ? null : Enum.Parse<ClassificationMethod>(v));
        builder.Property(x => x.ClassifierVersion).HasColumnName("classifier_version");
        builder.Property(x => x.ExtractorVersion).HasColumnName("extractor_version");
        builder.Property(x => x.RevisionGroupId).HasColumnName("revision_group_id");
        builder.Property(x => x.RevisionLabel).HasColumnName("revision_label");
        builder.Property(x => x.IsCurrentRevision).HasColumnName("is_current_revision").IsRequired();
        builder.Property(x => x.ParentDocumentId).HasColumnName("parent_document_id");
        builder.Property(x => x.EmbeddingModel).HasColumnName("embedding_model");
        builder.Property(x => x.IndexProfile).HasColumnName("index_profile");
        builder.Property(x => x.IsOutdated).HasColumnName("is_outdated").IsRequired();
        builder.Property(x => x.ErrorMessage).HasColumnName("error_message");
        builder.Property(x => x.CreatedAtUtc).HasColumnName("created_at").IsRequired();
        builder.Property(x => x.UpdatedAtUtc).HasColumnName("updated_at").IsRequired();
        builder.Property(x => x.Version).HasColumnName("version").IsConcurrencyToken().IsRequired();

        builder.HasMany(x => x.ExtractedFields)
            .WithOne()
            .HasForeignKey(x => x.DocumentId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(x => x.ExtractedFields).UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.HasOne<RevisionGroup>()
            .WithMany()
            .HasForeignKey(x => x.RevisionGroupId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasOne<Document>()
            .WithMany()
            .HasForeignKey(x => x.ParentDocumentId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.Ignore(x => x.DomainEvents);
    }
}
