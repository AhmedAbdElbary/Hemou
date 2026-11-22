namespace Hemou.Domain.Knowledge.Extraction;

public sealed record BoundingBox(
    double Left,
    double Bottom,
    double Right,
    double Top,
    double PageWidthPdfUnits,
    double PageHeightPdfUnits)
{
    public static BoundingBox Create(
        double left,
        double bottom,
        double right,
        double top,
        double pageWidthPdfUnits,
        double pageHeightPdfUnits)
    {
        if (pageWidthPdfUnits <= 0)
            throw new ArgumentOutOfRangeException(nameof(pageWidthPdfUnits), "Page width must be positive.");
        if (pageHeightPdfUnits <= 0)
            throw new ArgumentOutOfRangeException(nameof(pageHeightPdfUnits), "Page height must be positive.");

        return new BoundingBox(
            Math.Clamp(left, 0.0, 1.0),
            Math.Clamp(bottom, 0.0, 1.0),
            Math.Clamp(right, 0.0, 1.0),
            Math.Clamp(top, 0.0, 1.0),
            pageWidthPdfUnits,
            pageHeightPdfUnits);
    }
}
