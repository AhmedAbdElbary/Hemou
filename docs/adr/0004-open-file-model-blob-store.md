# ADR-0004: Open File-Type Model and Content-Addressed Blob Store

- **Status:** Accepted
- **Date:** 2026-11-30

## Context
Engineering organizations store diverse file formats (PDFs, Markdown, text, CAD, spreadsheets, legacy binaries). Unsupported or not-yet-implemented formats must never be lost, and identical files across folders should not duplicate storage.

## Decision
1. Store all ingested files as immutable bytes addressed by SHA-256 hash (`IBlobStore`), with `LocalFileSystemBlobStore` (default) and `S3BlobStore` (`AWSSDK.S3`, SeaweedFS Apache-2.0 compatible) providers, reference-counted by `StoredBlob`.
2. Sniff magic bytes (`MagicByteContentSniffer`) before format resolution (`ConfiguredFormatRegistry`); store denied/unknown/disabled types at `L0Stored` with status `Unsupported` so they remain searchable by name/ACL and re-processable from the blob store without re-fetching.
3. Never expose the blob store directly; stream downloads through the API after ACL checks with `nosniff` and sanitized `Content-Disposition`.

## Consequences
- Storage deduplication and safe handling of untrusted files.
- Re-processing after adding parsers or bumping parser versions reads directly from the blob store.
