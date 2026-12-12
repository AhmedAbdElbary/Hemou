namespace Hemou.Domain.SoftwareKnowledge;

public enum SecuritySchemeType
{
    ApiKey,
    HttpBasic,
    HttpBearer,
    HttpOther,
    OAuth2,
    OpenIdConnect,
    MutualTls,
    UserPassword,
    Sasl,
    Encryption,
    Other
}