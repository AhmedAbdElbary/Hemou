using Hemou.SharedKernel;

namespace Hemou.Domain.Tests;

public sealed class PayloadHasherTests
{
    [Fact]
    public void ComputeSha256Hex_IsIndependentOfObjectKeyOrder_AndPreservesArrayOrder()
    {
        var jsonA = """{"b":2,"a":1,"nested":{"y":"hello","x":[1,2,3]}}""";
        var jsonB = """{"nested":{"x":[1,2,3],"y":"hello"},"a":1,"b":2}""";
        var jsonDifferentArray = """{"nested":{"x":[3,2,1],"y":"hello"},"a":1,"b":2}""";

        var hashA = PayloadHasher.ComputeSha256Hex("update_work_order", "WO-1001", jsonA);
        var hashB = PayloadHasher.ComputeSha256Hex("update_work_order", "WO-1001", jsonB);
        var hashDiff = PayloadHasher.ComputeSha256Hex("update_work_order", "WO-1001", jsonDifferentArray);

        Assert.Equal(64, hashA.Length);
        Assert.Equal(hashA, hashB);
        Assert.NotEqual(hashA, hashDiff);
    }
}
