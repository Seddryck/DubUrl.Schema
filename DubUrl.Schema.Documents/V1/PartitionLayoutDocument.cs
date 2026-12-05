namespace DubUrl.Schema.Documents.V1;

public sealed class PartitionLayoutDocument
{
    public string? Strategy { get; set; }
    public List<string> Keys { get; set; } = [];
    public List<TablePartitionDocument> Partitions { get; set; } = [];
    public List<PartitionSupportObjectDocument> SupportObjects { get; set; } = [];
}

public sealed class TablePartitionDocument
{
    public DatabaseObjectNameDocument? Identity { get; set; }
    public string? Kind { get; set; }
    public List<LiteralDocument>? Lower { get; set; }
    public List<LiteralDocument>? Upper { get; set; }
    public bool? LowerInclusive { get; set; }
    public bool? UpperInclusive { get; set; }
    public List<List<LiteralDocument>>? Values { get; set; }
    public int? Modulus { get; set; }
    public int? Remainder { get; set; }
}

public sealed class PartitionSupportObjectDocument
{
    public DatabaseObjectNameDocument? Identity { get; set; }
    public string? Kind { get; set; }
    public string? Ownership { get; set; }
}
