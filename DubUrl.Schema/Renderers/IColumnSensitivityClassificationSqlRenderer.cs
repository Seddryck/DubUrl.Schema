using DubUrl.Querying.Dialects;

namespace DubUrl.Schema.Renderers;

/// <summary>Optional provider capability for applying column sensitivity classifications.</summary>
public interface IColumnSensitivityClassificationSqlRenderer
{
    bool SupportsColumnSensitivityClassifications(IDialect dialect);

    IReadOnlyList<SchemaSqlCommand> PlanColumnSensitivityClassifications(IDialect dialect, DatabaseObjectName table,
        IReadOnlyDictionary<string, ColumnSensitivityClassification> classifications);
}
