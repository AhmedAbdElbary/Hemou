namespace Hemou.Domain.SoftwareKnowledge.Graph;

public static class GraphConfidence
{
    public static double Validate(double confidence)
    {
        if (double.IsNaN(confidence) || confidence < 0 || confidence > 1)
            throw new ArgumentOutOfRangeException(nameof(confidence), confidence, "Confidence must be within [0, 1].");

        return confidence;
    }

    /// <summary>Higher is stronger: declared over inferred over unresolved.</summary>
    public static int Rank(GraphProvenance provenance) => provenance switch
    {
        GraphProvenance.Declared => 2,
        GraphProvenance.Inferred => 1,
        _ => 0
    };
}