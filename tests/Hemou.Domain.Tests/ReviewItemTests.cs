using Hemou.Domain.Knowledge.Review;

namespace Hemou.Domain.Tests;

public sealed class ReviewItemTests
{
    [Fact]
    public void Resolve_TransitionsOnce_AndRejectsSecondResolution()
    {
        var item = ReviewItem.CreatePending(Guid.NewGuid(), Guid.NewGuid(), "revision", "Low confidence");

        item.Resolve(ReviewDecision.Accept, "user:controller", decisionNote: "Verified");

        Assert.Equal(ReviewStatus.Accepted, item.Status);
        Assert.Equal(ReviewDecision.Accept, item.Decision);
        Assert.Equal("user:controller", item.Reviewer);
        Assert.NotNull(item.ResolvedAtUtc);
        Assert.Equal(2, item.Version);

        Assert.Throws<InvalidOperationException>(() =>
            item.Resolve(ReviewDecision.Reject, "user:other"));
    }

    [Fact]
    public void Resolve_Correct_RequiresNonEmptyCorrectedValueAndReviewer()
    {
        var item = ReviewItem.CreatePending(Guid.NewGuid(), Guid.NewGuid(), "drawing_number", "Missing");

        Assert.Throws<ArgumentException>(() =>
            item.Resolve(ReviewDecision.Correct, "user:controller", correctedValue: "   "));

        Assert.Throws<ArgumentException>(() =>
            item.Resolve(ReviewDecision.Correct, "   ", correctedValue: "1234-ME-DWG-001"));

        item.Resolve(ReviewDecision.Correct, "user:controller", correctedValue: "1234-ME-DWG-001");
        Assert.Equal(ReviewStatus.Corrected, item.Status);
        Assert.Equal("1234-ME-DWG-001", item.CorrectedValue);
    }
}
