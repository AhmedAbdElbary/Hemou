namespace Hemou.Application.Knowledge.Contracts;

public static class IngestionAiContext
{
    private static readonly AsyncLocal<IngestionAiContextData?> CurrentSlot = new();

    public static IngestionAiContextData? Current => CurrentSlot.Value;

    public static IDisposable BeginScope(string sourceName, string profileName, Guid? documentId = null)
    {
        var previous = CurrentSlot.Value;
        CurrentSlot.Value = new IngestionAiContextData(sourceName, profileName, documentId);
        return new IngestionAiContextScope(CurrentSlot, previous);
    }

    public static void SetDocumentId(Guid documentId)
    {
        var current = CurrentSlot.Value;
        if (current is not null)
            CurrentSlot.Value = current with { DocumentId = documentId };
    }
}
