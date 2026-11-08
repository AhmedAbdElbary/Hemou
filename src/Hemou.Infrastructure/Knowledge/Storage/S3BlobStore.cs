using System.Net;
using System.Security.Cryptography;
using Amazon.S3;
using Amazon.S3.Model;
using Hemou.Application.Knowledge;
using Hemou.Domain.Knowledge;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Knowledge.Storage;

public sealed class S3BlobStore : IBlobStore
{
    private readonly IAmazonS3 _s3Client;
    private readonly string _bucketName;

    public S3BlobStore(IAmazonS3 s3Client, IOptions<BlobStoreOptions> options)
    {
        _s3Client = s3Client;
        _bucketName = options.Value.S3?.BucketName
            ?? throw new InvalidOperationException("S3 BucketName is not configured.");
    }

    public async Task<BlobDescriptor> PutAsync(Stream content, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);

        var tempFile = Path.GetTempFileName();
        long totalBytes = 0;
        string hashHex;

        try
        {
            using (var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                await using (var fs = new FileStream(tempFile, FileMode.Create, FileAccess.Write, FileShare.None, 81_920, useAsync: true))
                {
                    var buffer = new byte[81_920];
                    int bytesRead;
                    while ((bytesRead = await content.ReadAsync(buffer, cancellationToken)) > 0)
                    {
                        hasher.AppendData(buffer, 0, bytesRead);
                        await fs.WriteAsync(buffer.AsMemory(0, bytesRead), cancellationToken);
                        totalBytes += bytesRead;
                    }
                }

                hashHex = Convert.ToHexStringLower(hasher.GetHashAndReset());
            }

            var hash = BlobHash.Parse(hashHex);
            var size = ByteSize.From(totalBytes);

            if (await ExistsAsync(hash, cancellationToken))
                return new BlobDescriptor(hash, size, AlreadyExisted: true);

            await using var uploadStream = new FileStream(tempFile, FileMode.Open, FileAccess.Read, FileShare.Read, 81_920, useAsync: true);
            await _s3Client.PutObjectAsync(new PutObjectRequest
            {
                BucketName = _bucketName,
                Key = hash.Value,
                InputStream = uploadStream,
                AutoCloseStream = false
            }, cancellationToken);

            return new BlobDescriptor(hash, size, AlreadyExisted: false);
        }
        finally
        {
            if (File.Exists(tempFile))
                File.Delete(tempFile);
        }
    }

    public async Task<Stream> OpenReadAsync(BlobHash hash, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(hash);
        var response = await _s3Client.GetObjectAsync(new GetObjectRequest
        {
            BucketName = _bucketName,
            Key = hash.Value
        }, cancellationToken);

        return new S3ResponseStream(response);
    }

    public async Task<bool> ExistsAsync(BlobHash hash, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(hash);
        try
        {
            await _s3Client.GetObjectMetadataAsync(new GetObjectMetadataRequest
            {
                BucketName = _bucketName,
                Key = hash.Value
            }, cancellationToken);
            return true;
        }
        catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            return false;
        }
    }

    public async Task DeleteAsync(BlobHash hash, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(hash);
        await _s3Client.DeleteObjectAsync(new DeleteObjectRequest
        {
            BucketName = _bucketName,
            Key = hash.Value
        }, cancellationToken);
    }

    private sealed class S3ResponseStream(GetObjectResponse response) : Stream
    {
        private readonly Stream _inner = response.ResponseStream;

        public override bool CanRead => _inner.CanRead;
        public override bool CanSeek => _inner.CanSeek;
        public override bool CanWrite => _inner.CanWrite;
        public override long Length => _inner.Length;
        public override long Position
        {
            get => _inner.Position;
            set => _inner.Position = value;
        }

        public override void Flush() => _inner.Flush();
        public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, count);
        public override long Seek(long offset, SeekOrigin origin) => _inner.Seek(offset, origin);
        public override void SetLength(long value) => _inner.SetLength(value);
        public override void Write(byte[] buffer, int offset, int count) => _inner.Write(buffer, offset, count);
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            _inner.ReadAsync(buffer, offset, count, cancellationToken);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            _inner.ReadAsync(buffer, cancellationToken);

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                response.Dispose();
            base.Dispose(disposing);
        }

        public override async ValueTask DisposeAsync()
        {
            await _inner.DisposeAsync();
            response.Dispose();
            await base.DisposeAsync();
        }
    }
}
