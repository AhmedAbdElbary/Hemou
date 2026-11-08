using System.Net;
using System.Reflection;
using Amazon.S3;
using Amazon.S3.Model;

namespace Hemou.Infrastructure.Tests;

public class FakeAmazonS3Proxy : DispatchProxy
{
    public Dictionary<string, byte[]> Objects { get; } = [];
    public int PutCount { get; private set; }

    public static IAmazonS3 Create(out FakeAmazonS3Proxy state)
    {
        var proxy = Create<IAmazonS3, FakeAmazonS3Proxy>();
        state = (FakeAmazonS3Proxy)(object)proxy;
        return proxy;
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
        targetMethod?.Name switch
        {
            nameof(IAmazonS3.GetObjectMetadataAsync) => HandleGetMetadata((GetObjectMetadataRequest)args![0]!),
            nameof(IAmazonS3.PutObjectAsync) => HandlePut((PutObjectRequest)args![0]!),
            nameof(IAmazonS3.GetObjectAsync) => HandleGet((GetObjectRequest)args![0]!),
            nameof(IAmazonS3.DeleteObjectAsync) => HandleDelete((DeleteObjectRequest)args![0]!),
            _ => throw new NotImplementedException($"Unexpected IAmazonS3 call: {targetMethod?.Name}")
        };

    private Task<GetObjectMetadataResponse> HandleGetMetadata(GetObjectMetadataRequest request)
    {
        if (!Objects.ContainsKey(request.Key))
            throw new AmazonS3Exception("Not Found") { StatusCode = HttpStatusCode.NotFound };

        return Task.FromResult(new GetObjectMetadataResponse { HttpStatusCode = HttpStatusCode.OK });
    }

    private Task<PutObjectResponse> HandlePut(PutObjectRequest request)
    {
        PutCount++;
        using var ms = new MemoryStream();
        request.InputStream.CopyTo(ms);
        Objects[request.Key] = ms.ToArray();
        return Task.FromResult(new PutObjectResponse { HttpStatusCode = HttpStatusCode.OK });
    }

    private Task<GetObjectResponse> HandleGet(GetObjectRequest request)
    {
        if (!Objects.TryGetValue(request.Key, out var bytes))
            throw new AmazonS3Exception("Not Found") { StatusCode = HttpStatusCode.NotFound };

        return Task.FromResult(new GetObjectResponse
        {
            ResponseStream = new MemoryStream(bytes),
            HttpStatusCode = HttpStatusCode.OK
        });
    }

    private Task<DeleteObjectResponse> HandleDelete(DeleteObjectRequest request)
    {
        Objects.Remove(request.Key);
        return Task.FromResult(new DeleteObjectResponse { HttpStatusCode = HttpStatusCode.NoContent });
    }
}
