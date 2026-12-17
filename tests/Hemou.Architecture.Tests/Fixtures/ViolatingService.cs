namespace Hemou.Application.Knowledge.ArchFixture;

public sealed class ViolatingService
{
    public string CallInternal()
    {
        var helper = new Hemou.Application.Retrieval.ArchFixture.InternalHelper();
        return helper.Ping();
    }
}
