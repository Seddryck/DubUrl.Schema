using DubUrl.Schema.Documents.V1;

namespace DubUrl.Schema.Documents;

internal static class SensitivityClassificationMapping
{
    internal static SensitivityClassificationDocument Export(ColumnSensitivityClassification classification)
        => new()
        {
            Label = classification.Label,
            LabelId = classification.LabelId,
            InformationType = classification.InformationType,
            InformationTypeId = classification.InformationTypeId,
            Rank = classification.Rank?.ToString().ToLowerInvariant()
        };

    internal static ColumnSensitivityClassification Map(SensitivityClassificationDocument document)
        => new(document.Label, document.LabelId, document.InformationType, document.InformationTypeId, ParseRank(document.Rank));

    internal static SensitivityRank? ParseRank(string? rank) => rank switch
    {
        "none" => SensitivityRank.None,
        "low" => SensitivityRank.Low,
        "medium" => SensitivityRank.Medium,
        "high" => SensitivityRank.High,
        "critical" => SensitivityRank.Critical,
        _ => null
    };
}
