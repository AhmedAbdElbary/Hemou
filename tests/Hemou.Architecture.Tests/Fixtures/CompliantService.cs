namespace Hemou.Application.Conversation.ArchFixture;

public sealed class CompliantService
{
    public string CallContract()
    {
        var contract = new Hemou.Application.Retrieval.Contracts.ArchFixture.PublicContract();
        return contract.Ping();
    }
}
