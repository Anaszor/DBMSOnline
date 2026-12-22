using System;
using System.Collections.Generic;
using DBMSOnline.Domain.Enums;

namespace DBMSOnline.Application.DTOs;

public class ConnectionRequestDto
{
    public Guid? Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public DatabaseType DatabaseType { get; set; }
    public AuthType AuthType { get; set; } = AuthType.BasicPassword;
    public string Host { get; set; } = "localhost";
    public int Port { get; set; }
    public string DatabaseName { get; set; } = string.Empty;
    public string Username { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public string CustomConnectionString { get; set; } = string.Empty;
    public bool IsReadOnly { get; set; } = false;
    public bool EnforceSsl { get; set; } = true;
}

public class ConnectionResponseDto
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public DatabaseType DatabaseType { get; set; }
    public AuthType AuthType { get; set; }
    public string Host { get; set; } = string.Empty;
    public int Port { get; set; }
    public string DatabaseName { get; set; } = string.Empty;
    public string Username { get; set; } = string.Empty;
    public string CustomConnectionString { get; set; } = string.Empty;
    public bool IsReadOnly { get; set; }
    public bool EnforceSsl { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class DatabaseSchemaDto
{
    public List<string> Databases { get; set; } = new();
    public string ActiveDatabase { get; set; } = string.Empty;
}

public class TableSchemaDto
{
    public string TableName { get; set; } = string.Empty;
    public string SchemaName { get; set; } = string.Empty;
    public string TableType { get; set; } = "TABLE"; // TABLE, VIEW, COLLECTION
    public long ApproxRowCount { get; set; }
}

public class ColumnSchemaDto
{
    public string ColumnName { get; set; } = string.Empty;
    public string DataType { get; set; } = string.Empty;
    public bool IsNullable { get; set; }
    public bool IsPrimaryKey { get; set; }
    public bool IsForeignKey { get; set; }
    public bool IsAutoIncrement { get; set; }
    public string DefaultValue { get; set; } = string.Empty;
    public int MaxLength { get; set; }
}

public class ProcedureParameterDto
{
    public string ParameterName { get; set; } = string.Empty;
    public string DataType { get; set; } = string.Empty;
    public string ParameterMode { get; set; } = "IN";
}

public class StoredProcedureDto
{
    public string ProcedureName { get; set; } = string.Empty;
    public string SchemaName { get; set; } = string.Empty;
    public string RoutineType { get; set; } = "PROCEDURE"; // PROCEDURE or FUNCTION
    public string Definition { get; set; } = string.Empty;
    public List<ProcedureParameterDto> Parameters { get; set; } = new();
}

public class TableRelationDto
{
    public string PKTable { get; set; } = string.Empty;
    public string PKColumn { get; set; } = string.Empty;
    public string FKTable { get; set; } = string.Empty;
    public string FKColumn { get; set; } = string.Empty;
    public string ConstraintName { get; set; } = string.Empty;
}

public class QueryRequestDto
{
    public Guid ConnectionId { get; set; }
    public string DatabaseName { get; set; } = string.Empty;
    public string QueryText { get; set; } = string.Empty;
    public int MaxRows { get; set; } = 1000;
    public int TimeoutSeconds { get; set; } = 30;
}

public class QueryResultDto
{
    public List<string> Columns { get; set; } = new();
    public List<Dictionary<string, object?>> Rows { get; set; } = new();
    public long RowsAffected { get; set; }
    public long ExecutionDurationMs { get; set; }
    public QueryRiskLevel RiskLevel { get; set; }
    public string WarningMessage { get; set; } = string.Empty;
    public bool IsTruncated { get; set; }
    public bool Success { get; set; } = true;
    public string ErrorMessage { get; set; } = string.Empty;
}

public class DataPageRequestDto
{
    public Guid ConnectionId { get; set; }
    public string DatabaseName { get; set; } = string.Empty;
    public string TableName { get; set; } = string.Empty;
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 50;
    public string? SortColumn { get; set; }
    public bool SortAscending { get; set; } = true;
    public string? FilterColumn { get; set; }
    public string? FilterValue { get; set; }
}

public class DataPageResultDto
{
    public List<ColumnSchemaDto> Columns { get; set; } = new();
    public List<Dictionary<string, object?>> Rows { get; set; } = new();
    public long TotalRows { get; set; }
    public int Page { get; set; }
    public int PageSize { get; set; }
    public int TotalPages => (int)Math.Ceiling((double)TotalRows / PageSize);
}

public class RowMutationRequestDto
{
    public Guid ConnectionId { get; set; }
    public string DatabaseName { get; set; } = string.Empty;
    public string TableName { get; set; } = string.Empty;
    public Dictionary<string, object?> PrimaryKey { get; set; } = new();
    public Dictionary<string, object?> Data { get; set; } = new();
}

public class UserDto
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public string Email { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public UserRole Role { get; set; }
    public string RoleName => Role.ToString();
    public bool IsActive { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class TenantDto
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Domain { get; set; } = string.Empty;
    public string PlanType { get; set; } = string.Empty;
    public bool IsActive { get; set; }
    public int UserCount { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class LoginRequestDto
{
    public string Email { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
}

public class LoginResponseDto
{
    public bool Success { get; set; }
    public string Message { get; set; } = string.Empty;
    public string Token { get; set; } = string.Empty;
    public UserDto? User { get; set; }
    public TenantDto? Tenant { get; set; }
}

public class CreateUserRequestDto
{
    public Guid TenantId { get; set; }
    public string Email { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public UserRole Role { get; set; } = UserRole.Developer;
}

public class CreateTenantRequestDto
{
    public string Name { get; set; } = string.Empty;
    public string Domain { get; set; } = string.Empty;
    public string PlanType { get; set; } = "Enterprise";
    public string AdminEmail { get; set; } = string.Empty;
    public string AdminPassword { get; set; } = string.Empty;
    public string AdminFullName { get; set; } = string.Empty;
}

// --- Import / Export DTOs ---
public class ExportTableRequestDto
{
    public Guid ConnectionId { get; set; }
    public string DatabaseName { get; set; } = string.Empty;
    public string TableName { get; set; } = string.Empty;
    public string Format { get; set; } = "sql"; // sql, csv, json
    public bool IncludeData { get; set; } = true;
    public bool IncludeSchema { get; set; } = true;
}

public class ExportDatabaseRequestDto
{
    public Guid ConnectionId { get; set; }
    public string DatabaseName { get; set; } = string.Empty;
    public string Format { get; set; } = "sql"; // sql, json
}

public class ExportResultDto
{
    public bool Success { get; set; }
    public string FileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = string.Empty;
    public string Content { get; set; } = string.Empty;
    public long FileSizeBytes { get; set; }
    public string Message { get; set; } = string.Empty;
}

public class ImportTableRequestDto
{
    public Guid ConnectionId { get; set; }
    public string DatabaseName { get; set; } = string.Empty;
    public string TableName { get; set; } = string.Empty;
    public string FileFormat { get; set; } = "csv"; // csv, json
    public string FileContent { get; set; } = string.Empty;
    public bool CreateTableIfNotExists { get; set; } = true;
}

public class ImportDatabaseRequestDto
{
    public Guid ConnectionId { get; set; }
    public string DatabaseName { get; set; } = string.Empty;
    public string SqlScript { get; set; } = string.Empty;
}

public class ImportResultDto
{
    public bool Success { get; set; }
    public int RowsImported { get; set; }
    public int StatementsExecuted { get; set; }
    public string Message { get; set; } = string.Empty;
    public List<string> Errors { get; set; } = new();
}

// --- BI Reporting & Telemetry DTOs ---
public class ChartDataPointDto
{
    public string Category { get; set; } = string.Empty;
    public double Value { get; set; }
    public string Group { get; set; } = string.Empty;
}

public class TelemetryMetricsDto
{
    public long TotalQueriesExecuted { get; set; }
    public double AverageExecutionTimeMs { get; set; }
    public double QuerySuccessRatePercentage { get; set; }
    public int ActiveConnectionsCount { get; set; }
    public int TotalTablesCount { get; set; }
    public List<ChartDataPointDto> LatencyTrends { get; set; } = new();
    public List<ChartDataPointDto> RiskLevelDistribution { get; set; } = new();
    public List<ChartDataPointDto> TableSizesDistribution { get; set; } = new();
}

public class DashboardAnalyticsDto
{
    public TelemetryMetricsDto Telemetry { get; set; } = new();
    public List<ReportDto> SavedReports { get; set; } = new();
}

public class ReportDto
{
    public Guid Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string QueryText { get; set; } = string.Empty;
    public string WidgetType { get; set; } = "BarChart"; // BarChart, LineChart, PieChart, KpiCard, DataTable
    public string CategoryColumn { get; set; } = string.Empty;
    public string MeasureColumn { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
}

public class CreateReportRequestDto
{
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string QueryText { get; set; } = string.Empty;
    public string WidgetType { get; set; } = "BarChart";
    public string CategoryColumn { get; set; } = string.Empty;
    public string MeasureColumn { get; set; } = string.Empty;
}

// --- Database Backup & Restore DTOs ---
public class CreateBackupRequestDto
{
    public Guid ConnectionId { get; set; }
    public string DatabaseName { get; set; } = string.Empty;
    public string BackupName { get; set; } = string.Empty;
}

public class RestoreDatabaseRequestDto
{
    public Guid ConnectionId { get; set; }
    public string TargetDatabaseName { get; set; } = string.Empty;
    public string BackupContentOrPath { get; set; } = string.Empty;
}

public class DatabaseBackupDto
{
    public Guid Id { get; set; }
    public Guid ConnectionId { get; set; }
    public string BackupName { get; set; } = string.Empty;
    public string DatabaseName { get; set; } = string.Empty;
    public DatabaseType DatabaseType { get; set; }
    public long FileSizeBytes { get; set; }
    public string FilePath { get; set; } = string.Empty;
    public string BackupContent { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
}

public class BackupResultDto
{
    public bool Success { get; set; }
    public DatabaseBackupDto? Backup { get; set; }
    public string BackupContent { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
}

public class RestoreResultDto
{
    public bool Success { get; set; }
    public int StatementsExecuted { get; set; }
    public string Message { get; set; } = string.Empty;
}

// --- Gemini AI Copilot DTOs ---
public class TableWithColumnsDto
{
    public string TableName { get; set; } = string.Empty;
    public string SchemaName { get; set; } = string.Empty;
    public string TableType { get; set; } = "TABLE";
    public List<ColumnSchemaDto> Columns { get; set; } = new();
}

public class CopilotFixRequestDto
{
    public Guid? ConnectionId { get; set; }
    public string DatabaseType { get; set; } = string.Empty;
    public string DatabaseName { get; set; } = string.Empty;
    public string TableName { get; set; } = string.Empty;
    public string FailedQuery { get; set; } = string.Empty;
    public string ErrorMessage { get; set; } = string.Empty;
    public List<ColumnSchemaDto>? AvailableColumns { get; set; }
    public List<string>? AvailableDatabases { get; set; }
    public List<TableWithColumnsDto>? SchemaTables { get; set; }
    public string? ApiKey { get; set; }
}

public class CopilotFixResponseDto
{
    public bool Success { get; set; }
    public string FixedQuery { get; set; } = string.Empty;
    public string Explanation { get; set; } = string.Empty;
    public string UsedEngine { get; set; } = "SchemaAwareCopilot";
    public string ActiveDatabase { get; set; } = string.Empty;
    public int TablesScanned { get; set; }
    public List<string> InspectedTables { get; set; } = new();
    public string? Error { get; set; }
}


public class CopilotGenerateRequestDto
{
    public Guid? ConnectionId { get; set; }
    public string DatabaseType { get; set; } = string.Empty;
    public string DatabaseName { get; set; } = string.Empty;
    public string TableName { get; set; } = string.Empty;
    public string NaturalLanguagePrompt { get; set; } = string.Empty;
    public List<ColumnSchemaDto>? AvailableColumns { get; set; }
    public List<string>? AvailableDatabases { get; set; }
    public List<TableWithColumnsDto>? SchemaTables { get; set; }
    public string? ApiKey { get; set; }
}

public class CopilotGenerateResponseDto
{
    public bool Success { get; set; }
    public string GeneratedQuery { get; set; } = string.Empty;
    public string Explanation { get; set; } = string.Empty;
    public string UsedEngine { get; set; } = "SchemaAwareCopilot";
    public string ActiveDatabase { get; set; } = string.Empty;
    public int TablesScanned { get; set; }
    public List<string> InspectedTables { get; set; } = new();
    public string? Error { get; set; }
}

public class CopilotSuggestRelationsRequestDto
{
    public Guid ConnectionId { get; set; }
    public string DatabaseName { get; set; } = string.Empty;
    public string DatabaseType { get; set; } = string.Empty;
    public string? ApiKey { get; set; }
}

public class SuggestedRelationDto
{
    public string FkTable { get; set; } = string.Empty;
    public string FkColumn { get; set; } = string.Empty;
    public string PkTable { get; set; } = string.Empty;
    public string PkColumn { get; set; } = string.Empty;
    public string ConstraintName { get; set; } = string.Empty;
    public string Cardinality { get; set; } = "1:N";
    public int Confidence { get; set; } = 90;
    public string Reason { get; set; } = string.Empty;
    public string DdlSql { get; set; } = string.Empty;
    public bool Selected { get; set; } = true;
}

public class CopilotSuggestRelationsResponseDto
{
    public bool Success { get; set; }
    public string UsedEngine { get; set; } = "SchemaAwareCopilot";
    public string ActiveDatabase { get; set; } = string.Empty;
    public int TablesScanned { get; set; }
    public int ExistingRelationsCount { get; set; }
    public List<SuggestedRelationDto> Suggestions { get; set; } = new();
    public string Summary { get; set; } = string.Empty;
    public string? Error { get; set; }
}

public class ApplyRelationsRequestDto
{
    public Guid ConnectionId { get; set; }
    public string DatabaseName { get; set; } = string.Empty;
    public List<SuggestedRelationDto> Relations { get; set; } = new();
}

public class ApplyRelationsResultDto
{
    public bool Success { get; set; }
    public int AppliedCount { get; set; }
    public int FailedCount { get; set; }
    public string Message { get; set; } = string.Empty;
    public List<string> Details { get; set; } = new();
}

// --- Cross-Database Bridge DTOs ---
public class BridgeTableMappingDto
{
    public string SourceTable { get; set; } = string.Empty;
    public string TargetTable { get; set; } = string.Empty;
    public string KeyColumn { get; set; } = string.Empty;
    public Dictionary<string, string> ColumnMappings { get; set; } = new();
}

public class CreateBridgeRequestDto
{
    public Guid? Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public Guid SourceConnectionId { get; set; }
    public string SourceDatabase { get; set; } = string.Empty;
    public Guid TargetConnectionId { get; set; }
    public string TargetDatabase { get; set; } = string.Empty;
    public string SyncDirection { get; set; } = "OneWay"; // OneWay, BiDirectional
    public List<BridgeTableMappingDto> TableMappings { get; set; } = new();
}

public class DatabaseBridgeDto
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public Guid SourceConnectionId { get; set; }
    public string SourceConnectionName { get; set; } = string.Empty;
    public DatabaseType SourceDatabaseType { get; set; }
    public string SourceDatabase { get; set; } = string.Empty;
    public Guid TargetConnectionId { get; set; }
    public string TargetConnectionName { get; set; } = string.Empty;
    public DatabaseType TargetDatabaseType { get; set; }
    public string TargetDatabase { get; set; } = string.Empty;
    public string SyncDirection { get; set; } = "OneWay";
    public List<BridgeTableMappingDto> TableMappings { get; set; } = new();
    public string Status { get; set; } = "Active";
    public DateTime? LastSyncedAt { get; set; }
    public long LastSyncRows { get; set; }
    public string LastSyncMessage { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
}

public class BridgeHealthResultDto
{
    public bool Success { get; set; }
    public bool SourceConnected { get; set; }
    public long SourceLatencyMs { get; set; }
    public int SourceTableCount { get; set; }
    public string SourceError { get; set; } = string.Empty;
    public bool TargetConnected { get; set; }
    public long TargetLatencyMs { get; set; }
    public int TargetTableCount { get; set; }
    public string TargetError { get; set; } = string.Empty;
    public string Summary { get; set; } = string.Empty;
}

public class BridgeVisualJoinDto
{
    public string SourceTable { get; set; } = string.Empty;
    public string TargetTable { get; set; } = string.Empty;
    public string SourceJoinColumn { get; set; } = string.Empty;
    public string TargetJoinColumn { get; set; } = string.Empty;
    public string JoinType { get; set; } = "INNER"; // INNER, LEFT, RIGHT, FULL
    public List<string>? SelectedColumns { get; set; }
    public string? WhereClause { get; set; }
}

public class BridgeFederatedQueryRequestDto
{
    public Guid? BridgeId { get; set; }
    public Guid? SourceConnectionId { get; set; }
    public string? SourceDatabase { get; set; }
    public Guid? TargetConnectionId { get; set; }
    public string? TargetDatabase { get; set; }
    public string FederatedSql { get; set; } = string.Empty;
    public BridgeVisualJoinDto? VisualJoin { get; set; }
    public int MaxRowsPerSide { get; set; } = 5000;
    public int ResultMaxRows { get; set; } = 1000;
}

public class BridgeFederatedQueryResultDto
{
    public bool Success { get; set; }
    public List<string> Columns { get; set; } = new();
    public List<Dictionary<string, object?>> Rows { get; set; } = new();
    public long RowsReturned { get; set; }
    public long SourceFetchMs { get; set; }
    public long TargetFetchMs { get; set; }
    public long FederationMs { get; set; }
    public long TotalDurationMs { get; set; }
    public string ExecutedFederatedSql { get; set; } = string.Empty;
    public string SourceEngine { get; set; } = string.Empty;
    public string TargetEngine { get; set; } = string.Empty;
    public List<string> LoadedSourceTables { get; set; } = new();
    public List<string> LoadedTargetTables { get; set; } = new();
    public string ErrorMessage { get; set; } = string.Empty;
}

public class BridgeSyncRequestDto
{
    public string SyncMode { get; set; } = "Append"; // Append, Overwrite, Upsert
    public string Direction { get; set; } = "Forward"; // Forward (Source->Target), Reverse (Target->Source)
    public List<BridgeTableMappingDto>? OverrideMappings { get; set; }
    public int BatchSize { get; set; } = 500;
}

public class BridgeSyncTableReportDto
{
    public string SourceTable { get; set; } = string.Empty;
    public string TargetTable { get; set; } = string.Empty;
    public long RowsRead { get; set; }
    public long RowsWritten { get; set; }
    public bool Success { get; set; }
    public string Message { get; set; } = string.Empty;
}

public class BridgeSyncResultDto
{
    public bool Success { get; set; }
    public long TotalRowsSynced { get; set; }
    public long DurationMs { get; set; }
    public string Message { get; set; } = string.Empty;
    public List<BridgeSyncTableReportDto> TableReports { get; set; } = new();
    public List<string> Errors { get; set; } = new();
}

public class BridgeNativeScriptRequestDto
{
    public Guid? BridgeId { get; set; }
    public Guid? SourceConnectionId { get; set; }
    public string? SourceDatabase { get; set; }
    public Guid? TargetConnectionId { get; set; }
    public string? TargetDatabase { get; set; }
}

public class BridgeNativeScriptResultDto
{
    public string ArchitectureTitle { get; set; } = string.Empty;
    public string Summary { get; set; } = string.Empty;
    public string PrimaryScriptTitle { get; set; } = string.Empty;
    public string PrimaryScript { get; set; } = string.Empty;
    public string AlternativeScriptTitle { get; set; } = string.Empty;
    public string AlternativeScript { get; set; } = string.Empty;
    public List<string> Prerequisites { get; set; } = new();
}

// --- Universal Data Migration DTOs ---
public class MigrationColumnMappingDto
{
    public string SourceColumn { get; set; } = string.Empty;
    public string TargetColumn { get; set; } = string.Empty;
    public string SourceDataType { get; set; } = string.Empty;
    public string TargetDataType { get; set; } = string.Empty;
    public string CanonicalType { get; set; } = string.Empty;
    public bool IsPrimaryKey { get; set; }
    public bool IsNullable { get; set; }
    public bool IsAutoIncrement { get; set; }
    public int MaxLength { get; set; }
    public string? Warning { get; set; }
}

public class MigrationTablePlanDto
{
    public string SourceTable { get; set; } = string.Empty;
    public string TargetTable { get; set; } = string.Empty;
    public bool Selected { get; set; } = true;
    public long EstimatedRows { get; set; }
    public List<MigrationColumnMappingDto> Columns { get; set; } = new();
    public string GeneratedTargetDdl { get; set; } = string.Empty;
    public List<string> Warnings { get; set; } = new();
}

public class MigrationPlanRequestDto
{
    public Guid SourceConnectionId { get; set; }
    public string SourceDatabase { get; set; } = string.Empty;
    public Guid TargetConnectionId { get; set; }
    public string TargetDatabase { get; set; } = string.Empty;
    public List<string>? SelectedTables { get; set; }
}

public class MigrationObjectPlanDto
{
    public string ObjectType { get; set; } = "View"; // View, Index, StoredProcedure, Function, Trigger
    public string Name { get; set; } = string.Empty;
    public string TargetName { get; set; } = string.Empty;
    public string ParentTable { get; set; } = string.Empty;
    public bool Selected { get; set; } = true;
    public string SourceDefinition { get; set; } = string.Empty;
    public string TranslatedTargetDdl { get; set; } = string.Empty;
    public string? Warning { get; set; }
}

public class MigrationObjectExecutionReportDto
{
    public string ObjectType { get; set; } = "View";
    public string Name { get; set; } = string.Empty;
    public string TargetName { get; set; } = string.Empty;
    public bool Success { get; set; }
    public long DurationMs { get; set; }
    public string Message { get; set; } = string.Empty;
    public string? Error { get; set; }
}

public class MigrationPlanResultDto
{
    public bool Success { get; set; }
    public string SourceEngine { get; set; } = string.Empty;
    public string TargetEngine { get; set; } = string.Empty;
    public string SourceDatabase { get; set; } = string.Empty;
    public string TargetDatabase { get; set; } = string.Empty;
    public int TotalTables { get; set; }
    public long TotalEstimatedRows { get; set; }
    public int ForeignKeysCount { get; set; }
    public int IndexesCount { get; set; }
    public int ViewsCount { get; set; }
    public int StoredProceduresCount { get; set; }
    public int FunctionsCount { get; set; }
    public int TriggersCount { get; set; }
    public List<MigrationTablePlanDto> Tables { get; set; } = new();
    public List<MigrationObjectPlanDto> Objects { get; set; } = new();
    public List<string> GlobalWarnings { get; set; } = new();
    public string FullMigrationScriptPreview { get; set; } = string.Empty;
    public string? ErrorMessage { get; set; }
}

public class ExecuteMigrationRequestDto
{
    public Guid SourceConnectionId { get; set; }
    public string SourceDatabase { get; set; } = string.Empty;
    public Guid TargetConnectionId { get; set; }
    public string TargetDatabase { get; set; } = string.Empty;
    public bool CreateTargetDatabaseIfNotExists { get; set; } = true;
    public bool MigrateSchema { get; set; } = true;
    public bool MigrateData { get; set; } = true;
    public bool MigrateForeignKeys { get; set; } = true;
    public bool MigrateIndexes { get; set; } = false;
    public bool MigrateViews { get; set; } = false;
    public bool MigrateStoredProcedures { get; set; } = false;
    public bool MigrateFunctions { get; set; } = false;
    public bool MigrateTriggers { get; set; } = false;
    public string ConflictMode { get; set; } = "CreateIfNotExists"; // CreateIfNotExists, DropAndRecreate, TruncateAndLoad, AppendOnly
    public int BatchSize { get; set; } = 500;
    public bool ContinueOnError { get; set; } = true;
    public List<MigrationTablePlanDto> Tables { get; set; } = new();
    public List<MigrationObjectPlanDto> Objects { get; set; } = new();
}

public class CreateTargetDatabaseRequestDto
{
    public Guid ConnectionId { get; set; }
    public string DatabaseName { get; set; } = string.Empty;
}

public class CreateTargetDatabaseResultDto
{
    public bool Success { get; set; }
    public string DatabaseName { get; set; } = string.Empty;
    public bool AlreadyExisted { get; set; }
    public string Message { get; set; } = string.Empty;
}

public class MigrationProgressDto
{
    public Guid JobId { get; set; }
    public string Status { get; set; } = "Running"; // Running, Completed, PartialSuccess, Failed, Cancelled
    public string SourceEngine { get; set; } = string.Empty;
    public string TargetEngine { get; set; } = string.Empty;
    public string SourceDatabase { get; set; } = string.Empty;
    public string TargetDatabase { get; set; } = string.Empty;
    public string CurrentTable { get; set; } = string.Empty;
    public int TablesCompleted { get; set; }
    public int TablesTotal { get; set; }
    public long RowsProcessed { get; set; }
    public long TotalEstimatedRows { get; set; }
    public double PercentComplete { get; set; }
    public long ElapsedMs { get; set; }
    public long? EstimatedRemainingMs { get; set; }
    public double RowsPerSecond { get; set; }
    public string Message { get; set; } = string.Empty;
    public ExecuteMigrationResultDto? Result { get; set; }
}

public class MigrationTableExecutionReportDto
{
    public string SourceTable { get; set; } = string.Empty;
    public string TargetTable { get; set; } = string.Empty;
    public bool SchemaCreated { get; set; }
    public long RowsRead { get; set; }
    public long RowsMigrated { get; set; }
    public long DurationMs { get; set; }
    public bool Success { get; set; }
    public string Message { get; set; } = string.Empty;
    public List<string> Errors { get; set; } = new();
}

public class ExecuteMigrationResultDto
{
    public Guid JobId { get; set; }
    public bool Success { get; set; }
    public string Status { get; set; } = "Completed";
    public string SourceEngine { get; set; } = string.Empty;
    public string TargetEngine { get; set; } = string.Empty;
    public int TablesTotal { get; set; }
    public int TablesSucceeded { get; set; }
    public int ObjectsTotal { get; set; }
    public int ObjectsSucceeded { get; set; }
    public long TotalRowsMigrated { get; set; }
    public long DurationMs { get; set; }
    public string Message { get; set; } = string.Empty;
    public List<MigrationTableExecutionReportDto> TableReports { get; set; } = new();
    public List<MigrationObjectExecutionReportDto> ObjectReports { get; set; } = new();
    public string GeneratedDdlScript { get; set; } = string.Empty;
    public List<string> Errors { get; set; } = new();
}

public class MigrationJobHistoryDto
{
    public Guid Id { get; set; }
    public string SourceConnectionName { get; set; } = string.Empty;
    public DatabaseType SourceDatabaseType { get; set; }
    public string SourceDatabase { get; set; } = string.Empty;
    public string TargetConnectionName { get; set; } = string.Empty;
    public DatabaseType TargetDatabaseType { get; set; }
    public string TargetDatabase { get; set; } = string.Empty;
    public string ConflictMode { get; set; } = string.Empty;
    public bool MigrateSchema { get; set; }
    public bool MigrateData { get; set; }
    public string Status { get; set; } = string.Empty;
    public int TablesTotal { get; set; }
    public int TablesSucceeded { get; set; }
    public long TotalRowsMigrated { get; set; }
    public long DurationMs { get; set; }
    public string ErrorLog { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public List<MigrationTableExecutionReportDto> TableReports { get; set; } = new();
}

public class FederatedDataset
{
    public string AliasTableName { get; set; } = string.Empty;
    public List<ColumnSchemaDto> Columns { get; set; } = new();
    public List<Dictionary<string, object?>> Rows { get; set; } = new();
}

// =========================================================================
// ENTERPRISE BRIDGE API GATEWAY, SCHEDULER & WEBHOOK DTOs
// =========================================================================

public class BridgeEndpointDto
{
    public Guid Id { get; set; }
    public Guid BridgeId { get; set; }
    public string BridgeName { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Slug { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string FederatedSql { get; set; } = string.Empty;
    public string ApiKey { get; set; } = string.Empty;
    public int MaxRows { get; set; } = 1000;
    public bool IsEnabled { get; set; } = true;
    public long HitCount { get; set; }
    public DateTime? LastCalledAt { get; set; }
    public long LastExecutionMs { get; set; }
    public DateTime CreatedAt { get; set; }
    public List<string> Parameters { get; set; } = new();
}

public class SaveBridgeEndpointRequestDto
{
    public Guid? Id { get; set; }
    public Guid BridgeId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Slug { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string FederatedSql { get; set; } = string.Empty;
    public int MaxRows { get; set; } = 1000;
    public bool IsEnabled { get; set; } = true;
}

public class BridgeGatewayInvokeBodyDto
{
    public Dictionary<string, string>? Params { get; set; }
    public int? Limit { get; set; }
}

public class BridgeGatewayResponseDto
{
    public bool Success { get; set; }
    public string Endpoint { get; set; } = string.Empty;
    public string EndpointName { get; set; } = string.Empty;
    public Guid BridgeId { get; set; }
    public string SourceEngine { get; set; } = string.Empty;
    public string TargetEngine { get; set; } = string.Empty;
    public long RowsReturned { get; set; }
    public long TotalDurationMs { get; set; }
    public List<string> Columns { get; set; } = new();
    public List<Dictionary<string, object?>> Data { get; set; } = new();
    public string? ErrorMessage { get; set; }
    public DateTime TimestampUtc { get; set; } = DateTime.UtcNow;
}

public class BridgeSyncScheduleDto
{
    public Guid Id { get; set; }
    public Guid BridgeId { get; set; }
    public string BridgeName { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Direction { get; set; } = "Forward";
    public string SyncMode { get; set; } = "Upsert";
    public List<BridgeTableMappingDto> TableMappings { get; set; } = new();
    public int IntervalMinutes { get; set; } = 15;
    public bool IsEnabled { get; set; } = true;
    public string WebhookUrl { get; set; } = string.Empty;
    public string WebhookSecret { get; set; } = string.Empty;
    public bool NotifyOnFailureOnly { get; set; }
    public DateTime NextRunAt { get; set; }
    public DateTime? LastRunAt { get; set; }
    public string LastRunStatus { get; set; } = "Pending";
    public long LastRowsSynced { get; set; }
    public long LastDurationMs { get; set; }
    public string LastError { get; set; } = string.Empty;
    public long TotalRuns { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class SaveBridgeSyncScheduleRequestDto
{
    public Guid? Id { get; set; }
    public Guid BridgeId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Direction { get; set; } = "Forward";
    public string SyncMode { get; set; } = "Upsert";
    public List<BridgeTableMappingDto> TableMappings { get; set; } = new();
    public int IntervalMinutes { get; set; } = 15;
    public bool IsEnabled { get; set; } = true;
    public string WebhookUrl { get; set; } = string.Empty;
    public string WebhookSecret { get; set; } = string.Empty;
    public bool NotifyOnFailureOnly { get; set; }
}

public class BridgeSyncRunLogDto
{
    public Guid Id { get; set; }
    public Guid ScheduleId { get; set; }
    public Guid BridgeId { get; set; }
    public string TriggerType { get; set; } = "Scheduled";
    public string Status { get; set; } = "Succeeded";
    public long RowsSynced { get; set; }
    public long DurationMs { get; set; }
    public string Message { get; set; } = string.Empty;
    public List<string> Errors { get; set; } = new();
    public bool WebhookSent { get; set; }
    public int? WebhookStatusCode { get; set; }
    public string WebhookMessage { get; set; } = string.Empty;
    public DateTime StartedAt { get; set; }
    public DateTime CompletedAt { get; set; }
}

public class TestWebhookRequestDto
{
    public string WebhookUrl { get; set; } = string.Empty;
    public string WebhookSecret { get; set; } = string.Empty;
    public Guid? BridgeId { get; set; }
    public string? ScheduleName { get; set; }
}

public class TestWebhookResultDto
{
    public bool Success { get; set; }
    public int? StatusCode { get; set; }
    public long DurationMs { get; set; }
    public string Message { get; set; } = string.Empty;
    public string ResponseSnippet { get; set; } = string.Empty;
}
