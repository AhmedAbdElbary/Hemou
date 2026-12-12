extern alias ProtobufNetReflection;

using System.Text;
using ProtobufNetReflection::Google.Protobuf.Reflection;

namespace Hemou.Infrastructure.SoftwareKnowledge.Contracts;

/// <summary>
/// protobuf-net <see cref="IFileSystem"/> backed exclusively by the snapshot bundle through the resolver.
/// Policy violations are recorded (protobuf-net may swallow exceptions) and rethrown after processing.
/// </summary>
public sealed class BundleProtoFileSystem : IFileSystem
{
    private readonly ImmutableSnapshotRefResolver _resolver;

    public BundleProtoFileSystem(ImmutableSnapshotRefResolver resolver)
    {
        _resolver = resolver;
    }

    public ContractResolutionException? Violation { get; private set; }

    public bool Exists(string path)
    {
        try
        {
            return _resolver.Exists(_resolver.ResolvePath(string.Empty, path));
        }
        catch (ContractResolutionException ex)
        {
            Violation ??= ex;
            return false;
        }
    }

    public TextReader OpenText(string path)
    {
        try
        {
            var file = _resolver.Load(_resolver.ResolvePath(string.Empty, path));
            return new StringReader(Encoding.UTF8.GetString(file.Content.Span).TrimStart('\uFEFF'));
        }
        catch (ContractResolutionException ex)
        {
            Violation ??= ex;
            throw;
        }
    }
}
