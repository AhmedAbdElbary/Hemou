namespace Hemou.Domain.SoftwareKnowledge.Graph;

/// <summary>Edge transport protocol. Persisted lowercase (<c>http</c>, <c>grpc</c>, ...).</summary>
public enum GraphProtocol
{
    Http,
    Grpc,
    Amqp,
    Kafka,
    Sql,
    Other
}