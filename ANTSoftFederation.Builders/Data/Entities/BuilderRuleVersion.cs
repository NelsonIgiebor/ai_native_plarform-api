using SorteFederation.Builders.Data.Domain;

namespace SorteFederation.Builders.Data.Entities;

/// <summary>An immutable tenant-scoped snapshot of a business rule revision.</summary>
public sealed class BuilderRuleVersion : BuilderEntity
{
    public required Guid RuleId { get; set; }
    public required Guid ApplicationId { get; set; }
    public required int Revision { get; set; }
    public required string Key { get; set; }
    public required string Name { get; set; }
    public required string DefinitionJson { get; set; }
    public bool Enabled { get; set; }
    public required string ChangeType { get; set; }
}
