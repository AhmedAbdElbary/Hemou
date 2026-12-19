namespace Hemou.Infrastructure.Deployment;

public sealed class TlsOptions
{
    public const string SectionName = "Hemou:Tls";

    public TlsCertificateSource CertificateSource { get; init; } = TlsCertificateSource.Acme;
}
