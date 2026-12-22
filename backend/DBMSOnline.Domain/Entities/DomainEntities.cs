using System;
using DBMSOnline.Domain.Enums;

namespace DBMSOnline.Domain.Entities;

public class Tenant
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
    public string Domain { get; set; } = string.Empty;
    public string PlanType { get; set; } = "Enterprise"; // Enterprise, Professional, Community
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class User
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public string Email { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public UserRole Role { get; set; } = UserRole.Developer;
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? LastLoginAt { get; set; }
}

public class RolePermission
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public UserRole Role { get; set; }
    public string PermissionKey { get; set; } = string.Empty; // e.g., "CanExecuteWrite", "CanManageConnections", "CanInviteUsers"
    public bool IsAllowed { get; set; } = true;
}

public class SavedConnection
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; } = Guid.Parse("00000000-0000-0000-0000-000000000001");
    public Guid CreatedByUserId { get; set; }
    public string Name { get; set; } = string.Empty;
    public DatabaseType DatabaseType { get; set; }
    public AuthType AuthType { get; set; } = AuthType.BasicPassword;
    public string Host { get; set; } = string.Empty;
    public int Port { get; set; }
    public string DatabaseName { get; set; } = string.Empty;
    public string Username { get; set; } = string.Empty;
    
    // Encrypted sensitive connection data (AES-256-GCM Payload)
    public string EncryptedPassword { get; set; } = string.Empty;
    public string EncryptedConnectionString { get; set; } = string.Empty;
    
    public bool IsReadOnly { get; set; } = false;
    public bool EnforceSsl { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

public class AuditLog
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; } = Guid.Parse("00000000-0000-0000-0000-000000000001");
    public Guid UserId { get; set; }
    public DateTime Timestamp { get; set; } = DateTime.UtcNow;
    public string ClientIp { get; set; } = "127.0.0.1";
    public string UserRole { get; set; } = "Admin";
    public string Action { get; set; } = string.Empty;
    public string ConnectionName { get; set; } = string.Empty;
    public DatabaseType DatabaseType { get; set; }
    public string TargetDatabase { get; set; } = string.Empty;
    public string QueryText { get; set; } = string.Empty;
    public string QueryHash { get; set; } = string.Empty;
    public long ExecutionDurationMs { get; set; }
    public long RowsAffected { get; set; }
    public QueryRiskLevel RiskLevel { get; set; } = QueryRiskLevel.Safe;
    public bool Success { get; set; } = true;
    public string ErrorMessage { get; set; } = string.Empty;
}

public class QueryHistory
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; } = Guid.Parse("00000000-0000-0000-0000-000000000001");
    public Guid ConnectionId { get; set; }
    public string DatabaseName { get; set; } = string.Empty;
    public string QueryText { get; set; } = string.Empty;
    public DateTime ExecutedAt { get; set; } = DateTime.UtcNow;
    public long ExecutionDurationMs { get; set; }
    public long RowsAffected { get; set; }
    public bool Success { get; set; } = true;
    public string ErrorMessage { get; set; } = string.Empty;
}

public class DatabaseBackup
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; } = Guid.Parse("00000000-0000-0000-0000-000000000001");
    public Guid ConnectionId { get; set; }
    public string BackupName { get; set; } = string.Empty;
    public string DatabaseName { get; set; } = string.Empty;
    public DatabaseType DatabaseType { get; set; }
    public long FileSizeBytes { get; set; }
    public string FilePath { get; set; } = string.Empty;
    public string BackupContent { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class SavedReport
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; } = Guid.Parse("00000000-0000-0000-0000-000000000001");
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string QueryText { get; set; } = string.Empty;
    public string WidgetType { get; set; } = "BarChart";
    public string CategoryColumn { get; set; } = string.Empty;
    public string MeasureColumn { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class DatabaseBridge
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; } = Guid.Parse("00000000-0000-0000-0000-000000000001");
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public Guid SourceConnectionId { get; set; }
    public string SourceDatabase { get; set; } = string.Empty;
    public Guid TargetConnectionId { get; set; }
    public string TargetDatabase { get; set; } = string.Empty;
    public string SyncDirection { get; set; } = "OneWay"; // OneWay, BiDirectional
    public string TableMappingsJson { get; set; } = "[]";
    public string Status { get; set; } = "Active"; // Active, Paused, Error
    public DateTime? LastSyncedAt { get; set; }
    public long LastSyncRows { get; set; }
    public string LastSyncMessage { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class MigrationJob
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; } = Guid.Parse("00000000-0000-0000-0000-000000000001");
    public Guid SourceConnectionId { get; set; }
    public string SourceConnectionName { get; set; } = string.Empty;
    public DatabaseType SourceDatabaseType { get; set; }
    public string SourceDatabase { get; set; } = string.Empty;
    public Guid TargetConnectionId { get; set; }
    public string TargetConnectionName { get; set; } = string.Empty;
    public DatabaseType TargetDatabaseType { get; set; }
    public string TargetDatabase { get; set; } = string.Empty;
    public string ConflictMode { get; set; } = "CreateIfNotExists"; // CreateIfNotExists, DropAndRecreate, TruncateAndLoad, AppendOnly
    public bool MigrateSchema { get; set; } = true;
    public bool MigrateData { get; set; } = true;
    public string Status { get; set; } = "Completed"; // Completed, PartialSuccess, Failed
    public int TablesTotal { get; set; }
    public int TablesSucceeded { get; set; }
    public long TotalRowsMigrated { get; set; }
    public long DurationMs { get; set; }
    public string SummaryJson { get; set; } = "[]";
    public string ErrorLog { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? CompletedAt { get; set; }
}

public class BridgeVirtualEndpoint
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; } = Guid.Parse("00000000-0000-0000-0000-000000000001");
    public Guid BridgeId { get; set; }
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
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class BridgeSyncSchedule
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; } = Guid.Parse("00000000-0000-0000-0000-000000000001");
    public Guid BridgeId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Direction { get; set; } = "Forward"; // Forward, Reverse
    public string SyncMode { get; set; } = "Upsert"; // Overwrite, Upsert, Append
    public string TableMappingsJson { get; set; } = "[]";
    public int IntervalMinutes { get; set; } = 15;
    public bool IsEnabled { get; set; } = true;
    public string WebhookUrl { get; set; } = string.Empty;
    public string WebhookSecret { get; set; } = string.Empty;
    public bool NotifyOnFailureOnly { get; set; }
    public DateTime NextRunAt { get; set; } = DateTime.UtcNow.AddMinutes(15);
    public DateTime? LastRunAt { get; set; }
    public string LastRunStatus { get; set; } = "Pending";
    public long LastRowsSynced { get; set; }
    public long LastDurationMs { get; set; }
    public string LastError { get; set; } = string.Empty;
    public long TotalRuns { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class BridgeSyncRunLog
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ScheduleId { get; set; }
    public Guid BridgeId { get; set; }
    public string TriggerType { get; set; } = "Scheduled"; // Scheduled, Manual
    public string Status { get; set; } = "Succeeded"; // Succeeded, PartialSuccess, Failed
    public long RowsSynced { get; set; }
    public long DurationMs { get; set; }
    public string Message { get; set; } = string.Empty;
    public string ErrorsJson { get; set; } = "[]";
    public bool WebhookSent { get; set; }
    public int? WebhookStatusCode { get; set; }
    public string WebhookMessage { get; set; } = string.Empty;
    public DateTime StartedAt { get; set; } = DateTime.UtcNow;
    public DateTime CompletedAt { get; set; } = DateTime.UtcNow;
}
