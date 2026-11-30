using System.Text.Json;

namespace SorteFederation.Execution.Contracts;
 
public sealed record RuleRequestV1(int SchemaVersion, JsonElement Expression, JsonElement Record, JsonElement Input);
public sealed record RuleContextV1(JsonElement Record, JsonElement Input, Guid UserId, Guid? TenantId);
public sealed record RuleErrorV1(string Path, string Code, string Message);
public sealed record RuleResultV1(bool Succeeded, JsonElement? Value, RuleErrorV1? Error);
public sealed record RuleJobV1(int SchemaVersion, Guid TenantId, Guid UserId, string CorrelationId, RuleRequestV1 Request, string? TraceParent = null, Guid? ScheduleId = null, int? ScheduleRevision = null);
public sealed record JobAcceptedV1(string JobId, string StatusUrl);
public sealed record JobStatusV1(string JobId, string State, RuleResultV1? Result);
public sealed record FieldMappingV1(string SourcePath, string TargetField, bool Required = true);
public sealed record MapRequestV1(int SchemaVersion, JsonElement Source, FieldMappingV1[] Mappings);
public sealed record ConnectorManifestV1(string Id, string Version, string Name, string[] Operations, bool RequiresConnection);
