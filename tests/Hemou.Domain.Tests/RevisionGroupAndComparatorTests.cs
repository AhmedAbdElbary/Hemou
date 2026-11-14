using Hemou.Domain.Knowledge.Revisions;

namespace Hemou.Domain.Tests;

public sealed class RevisionGroupAndComparatorTests
{
    [Fact]
    public void RevisionComparator_OrdersNumericAlphabeticAndConfiguredSchemesCorrectly()
    {
        var comparator = new RevisionComparator([["P01", "P02", "C01", "C02"]]);

        Assert.True(comparator.Compare("10", "2") > 0);
        Assert.True(comparator.Compare("02", "1") > 0);
        Assert.True(comparator.Compare("AA", "Z") > 0);
        Assert.True(comparator.Compare("B", "A") > 0);
        Assert.True(comparator.Compare("C01", "P02") > 0);
        Assert.True(comparator.Compare("C02", "C01") > 0);
        Assert.True(comparator.Compare("P02", "P01") > 0);

        var bad = comparator.Parse("DRAFT-XYZ");
        Assert.False(bad.IsRecognized);
        Assert.True(comparator.Compare("DRAFT-XYZ", "A") < 0);
    }

    [Fact]
    public void RevisionGroup_AssignCurrent_UpdatesSingleSourceOfTruthAndRaisesEvent()
    {
        var group = RevisionGroup.Create(
            Guid.NewGuid(),
            new RevisionIdentityKey("DRAWING:1234-ME-DWG-001"),
            "Drawing");

        var doc1 = Guid.NewGuid();
        var doc2 = Guid.NewGuid();

        Assert.True(group.AssignCurrent(doc1));
        Assert.Equal(doc1, group.CurrentDocumentId);
        Assert.False(group.AssignCurrent(doc1));

        Assert.True(group.AssignCurrent(doc2));
        Assert.Equal(doc2, group.CurrentDocumentId);
        Assert.Equal(2, group.DomainEvents.Count);
        Assert.IsType<RevisionCurrentChanged>(group.DomainEvents.Last());
    }
}
