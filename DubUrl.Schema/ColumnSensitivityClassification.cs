namespace DubUrl.Schema;

/// <summary>Describes the sensitivity of a column and the kind of information it contains.</summary>
public sealed record ColumnSensitivityClassification
{
    public string? Label { get; }
    public string? LabelId { get; }
    public string? InformationType { get; }
    public string? InformationTypeId { get; }
    public SensitivityRank? Rank { get; }

    public ColumnSensitivityClassification(string? label = null, string? labelId = null, string? informationType = null,
        string? informationTypeId = null, SensitivityRank? rank = null)
    {
        if (label is null && labelId is null && informationType is null && informationTypeId is null && rank is null)
            throw new ArgumentException("A sensitivity classification requires at least one field.");
        if (rank is { } value && !Enum.IsDefined(value))
            throw new ArgumentOutOfRangeException(nameof(rank));
        Label = label;
        LabelId = labelId;
        InformationType = informationType;
        InformationTypeId = informationTypeId;
        Rank = rank;
    }
}

public enum SensitivityRank
{
    None,
    Low,
    Medium,
    High,
    Critical
}
