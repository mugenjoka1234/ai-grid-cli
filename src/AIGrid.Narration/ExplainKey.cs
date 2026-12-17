namespace AIGrid.Narration
{
    /// <summary>Tags a FeedEvent with the rule it explains, so a future "Why?" browser (a later phase)
    /// and the shared-narration layer can point at one canonical reason. Covers the
    /// events that are genuine rule explanations, not self-evident market/receipt data — see
    /// the file-structure scoping note.</summary>
    public enum ExplainKey
    {
        Purge,
        RotationToReserve,
        Step2Begins,
        Step3Begins,
        ForcedScrap,
        IncomeFloor,
    }
}
