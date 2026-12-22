using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using DBMSOnline.Application.DTOs;
using DBMSOnline.Application.Interfaces;
using DBMSOnline.Domain.Entities;
using DBMSOnline.Domain.Exceptions;
using DBMSOnline.Domain.Interfaces;

namespace DBMSOnline.Application.Services;

public class BridgeIntegrationAppService : IBridgeIntegrationAppService
{
    private readonly IBridgeIntegrationRepository _repo;
    private readonly IDatabaseBridgeRepository _bridgeRepo;
    private readonly IDatabaseBridgeAppService _bridgeService;
    private readonly IHttpClientFactory _httpClientFactory;

    private static readonly SemaphoreSlim SchedulerLock = new(1, 1);

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private static readonly Regex ParamTokenRegex = new(@"\{\{\s*([a-zA-Z_][a-zA-Z0-9_]*)\s*\}\}", RegexOptions.Compiled);
    private static readonly Regex SlugInvalidRegex = new(@"[^a-z0-9\-]+", RegexOptions.Compiled);

    public BridgeIntegrationAppService(
        IBridgeIntegrationRepository repo,
        IDatabaseBridgeRepository bridgeRepo,
        IDatabaseBridgeAppService bridgeService,
        IHttpClientFactory httpClientFactory)
    {
        _repo = repo;
        _bridgeRepo = bridgeRepo;
        _bridgeService = bridgeService;
        _httpClientFactory = httpClientFactory;
    }

    // =========================================================================
    // 1. VIRTUAL API ENDPOINTS + API KEY GATEWAY
    // =========================================================================

    public async Task<List<BridgeEndpointDto>> GetEndpointsAsync(Guid? bridgeId = null)
    {
        var endpoints = await _repo.GetEndpointsAsync(bridgeId);
        var bridges = await _bridgeRepo.GetAllAsync();
        var bridgeMap = bridges.ToDictionary(b => b.Id, b => b.Name);
        return endpoints.Select(e => MapEndpoint(e, bridgeMap)).ToList();
    }

    public async Task<BridgeEndpointDto> SaveEndpointAsync(SaveBridgeEndpointRequestDto request)
    {
        if (request.BridgeId == Guid.Empty)
            throw new DomainException("BridgeId is required.");
        if (string.IsNullOrWhiteSpace(request.Name))
            throw new DomainException("Endpoint name is required.");
        if (string.IsNullOrWhiteSpace(request.FederatedSql))
            throw new DomainException("Federated SQL query is required.");

        var bridge = await _bridgeRepo.GetByIdAsync(request.BridgeId)
            ?? throw new DomainException("Selected database bridge not found.");

        string rawSlug = string.IsNullOrWhiteSpace(request.Slug) ? request.Name : request.Slug;
        string slug = NormalizeSlug(rawSlug);
        if (string.IsNullOrWhiteSpace(slug))
            throw new DomainException("Provide a valid URL slug (letters, numbers, hyphens).");

        BridgeVirtualEndpoint entity;
        bool isUpdate = false;

        if (request.Id.HasValue && request.Id.Value != Guid.Empty)
        {
            var existing = await _repo.GetEndpointByIdAsync(request.Id.Value);
            if (existing != null)
            {
                entity = existing;
                isUpdate = true;
            }
            else
            {
                entity = new BridgeVirtualEndpoint { Id = request.Id.Value, ApiKey = GenerateApiKey() };
            }
        }
        else
        {
            entity = new BridgeVirtualEndpoint { ApiKey = GenerateApiKey() };
        }

        // Check slug uniqueness
        var slugOwner = await _repo.GetEndpointBySlugAsync(slug);
        if (slugOwner != null && slugOwner.Id != entity.Id)
            throw new DomainException($"Endpoint slug '{slug}' is already in use. Choose a unique slug.");

        entity.BridgeId = bridge.Id;
        entity.Name = request.Name.Trim();
        entity.Slug = slug;
        entity.Description = request.Description?.Trim() ?? string.Empty;
        entity.FederatedSql = request.FederatedSql.Trim();
        entity.MaxRows = Math.Clamp(request.MaxRows <= 0 ? 1000 : request.MaxRows, 1, 50000);
        entity.IsEnabled = request.IsEnabled;
        if (string.IsNullOrWhiteSpace(entity.ApiKey))
            entity.ApiKey = GenerateApiKey();

        if (isUpdate)
            await _repo.UpdateEndpointAsync(entity);
        else
            await _repo.AddEndpointAsync(entity);

        return MapEndpoint(entity, new Dictionary<Guid, string> { [bridge.Id] = bridge.Name });
    }

    public async Task<BridgeEndpointDto> RotateEndpointApiKeyAsync(Guid endpointId)
    {
        var entity = await _repo.GetEndpointByIdAsync(endpointId)
            ?? throw new DomainException("Virtual endpoint not found.");
        entity.ApiKey = GenerateApiKey();
        await _repo.UpdateEndpointAsync(entity);

        var bridge = await _bridgeRepo.GetByIdAsync(entity.BridgeId);
        return MapEndpoint(entity, bridge != null ? new Dictionary<Guid, string> { [bridge.Id] = bridge.Name } : new());
    }

    public async Task<BridgeEndpointDto> ToggleEndpointAsync(Guid endpointId, bool enabled)
    {
        var entity = await _repo.GetEndpointByIdAsync(endpointId)
            ?? throw new DomainException("Virtual endpoint not found.");
        entity.IsEnabled = enabled;
        await _repo.UpdateEndpointAsync(entity);

        var bridge = await _bridgeRepo.GetByIdAsync(entity.BridgeId);
        return MapEndpoint(entity, bridge != null ? new Dictionary<Guid, string> { [bridge.Id] = bridge.Name } : new());
    }

    public async Task<bool> DeleteEndpointAsync(Guid endpointId)
    {
        var entity = await _repo.GetEndpointByIdAsync(endpointId);
        if (entity == null) return false;
        await _repo.DeleteEndpointAsync(entity);
        return true;
    }

    public async Task<(int statusCode, BridgeGatewayResponseDto body)> InvokeGatewayAsync(
        string slug,
        string? apiKey,
        Dictionary<string, string>? queryParams,
        int? limitOverride)
    {
        var endpoint = await _repo.GetEndpointBySlugAsync(slug);
        if (endpoint == null)
        {
            return (404, new BridgeGatewayResponseDto
            {
                Success = false,
                Endpoint = slug,
                ErrorMessage = $"Virtual bridge endpoint '{slug}' not found."
            });
        }

        if (!endpoint.IsEnabled)
        {
            return (403, new BridgeGatewayResponseDto
            {
                Success = false,
                Endpoint = endpoint.Slug,
                EndpointName = endpoint.Name,
                BridgeId = endpoint.BridgeId,
                ErrorMessage = "This bridge API endpoint is currently disabled."
            });
        }

        if (string.IsNullOrWhiteSpace(apiKey) || !ConstantTimeEquals(apiKey.Trim(), endpoint.ApiKey))
        {
            return (401, new BridgeGatewayResponseDto
            {
                Success = false,
                Endpoint = endpoint.Slug,
                EndpointName = endpoint.Name,
                BridgeId = endpoint.BridgeId,
                ErrorMessage = "Unauthorized. Provide a valid 'X-API-Key' header (or '?api_key=' query parameter)."
            });
        }

        // Safely substitute {{paramName}} tokens if defined in the SQL
        var resolvedSql = endpoint.FederatedSql;
        var requiredParams = ExtractParameters(resolvedSql);
        var normalizedParams = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (queryParams != null)
        {
            foreach (var kv in queryParams)
                normalizedParams[kv.Key] = kv.Value;
        }

        foreach (var paramName in requiredParams)
        {
            if (!normalizedParams.TryGetValue(paramName, out var rawVal))
            {
                return (400, new BridgeGatewayResponseDto
                {
                    Success = false,
                    Endpoint = endpoint.Slug,
                    EndpointName = endpoint.Name,
                    BridgeId = endpoint.BridgeId,
                    ErrorMessage = $"Missing required query parameter '{paramName}'."
                });
            }

            string safeVal = SanitizeSqlParamValue(rawVal);
            resolvedSql = Regex.Replace(
                resolvedSql,
                @"\{\{\s*" + Regex.Escape(paramName) + @"\s*\}\}",
                safeVal,
                RegexOptions.IgnoreCase);
        }

        int effectiveLimit = limitOverride.HasValue && limitOverride.Value > 0
            ? Math.Min(limitOverride.Value, endpoint.MaxRows)
            : endpoint.MaxRows;

        var fedResult = await _bridgeService.ExecuteFederatedQueryAsync(new BridgeFederatedQueryRequestDto
        {
            BridgeId = endpoint.BridgeId,
            FederatedSql = resolvedSql,
            MaxRowsPerSide = Math.Max(5000, effectiveLimit),
            ResultMaxRows = effectiveLimit
        });

        // Update endpoint telemetry
        endpoint.HitCount++;
        endpoint.LastCalledAt = DateTime.UtcNow;
        endpoint.LastExecutionMs = fedResult.TotalDurationMs;
        await _repo.UpdateEndpointAsync(endpoint);

        return (fedResult.Success ? 200 : 422, new BridgeGatewayResponseDto
        {
            Success = fedResult.Success,
            Endpoint = endpoint.Slug,
            EndpointName = endpoint.Name,
            BridgeId = endpoint.BridgeId,
            SourceEngine = fedResult.SourceEngine,
            TargetEngine = fedResult.TargetEngine,
            RowsReturned = fedResult.RowsReturned,
            TotalDurationMs = fedResult.TotalDurationMs,
            Columns = fedResult.Columns,
            Data = fedResult.Rows,
            ErrorMessage = fedResult.ErrorMessage,
            TimestampUtc = DateTime.UtcNow
        });
    }

    // =========================================================================
    // 2. AUTOMATIC SCHEDULED SYNC (CRON / INTERVAL) + RUN HISTORY
    // =========================================================================

    public async Task<List<BridgeSyncScheduleDto>> GetSchedulesAsync(Guid? bridgeId = null)
    {
        var schedules = await _repo.GetSchedulesAsync(bridgeId);
        var bridges = await _bridgeRepo.GetAllAsync();
        var bridgeMap = bridges.ToDictionary(b => b.Id, b => b.Name);
        return schedules.Select(s => MapSchedule(s, bridgeMap)).ToList();
    }

    public async Task<BridgeSyncScheduleDto> SaveScheduleAsync(SaveBridgeSyncScheduleRequestDto request)
    {
        if (request.BridgeId == Guid.Empty)
            throw new DomainException("BridgeId is required.");
        if (string.IsNullOrWhiteSpace(request.Name))
            throw new DomainException("Schedule name is required.");

        var bridge = await _bridgeRepo.GetByIdAsync(request.BridgeId)
            ?? throw new DomainException("Selected database bridge not found.");

        int interval = Math.Clamp(request.IntervalMinutes <= 0 ? 15 : request.IntervalMinutes, 1, 43200);

        BridgeSyncSchedule entity;
        bool isUpdate = false;

        if (request.Id.HasValue && request.Id.Value != Guid.Empty)
        {
            var existing = await _repo.GetScheduleByIdAsync(request.Id.Value);
            if (existing != null)
            {
                entity = existing;
                isUpdate = true;
            }
            else
            {
                entity = new BridgeSyncSchedule { Id = request.Id.Value };
            }
        }
        else
        {
            entity = new BridgeSyncSchedule();
        }

        entity.BridgeId = bridge.Id;
        entity.Name = request.Name.Trim();
        entity.Direction = string.Equals(request.Direction, "Reverse", StringComparison.OrdinalIgnoreCase) ? "Reverse" : "Forward";
        entity.SyncMode = request.SyncMode is "Overwrite" or "Append" or "Upsert" ? request.SyncMode : "Upsert";
        entity.TableMappingsJson = JsonSerializer.Serialize(request.TableMappings ?? new List<BridgeTableMappingDto>(), JsonOpts);
        entity.IntervalMinutes = interval;
        entity.IsEnabled = request.IsEnabled;
        entity.WebhookUrl = request.WebhookUrl?.Trim() ?? string.Empty;
        entity.WebhookSecret = request.WebhookSecret?.Trim() ?? string.Empty;
        entity.NotifyOnFailureOnly = request.NotifyOnFailureOnly;
        entity.NextRunAt = DateTime.UtcNow.AddMinutes(interval);

        if (isUpdate)
            await _repo.UpdateScheduleAsync(entity);
        else
            await _repo.AddScheduleAsync(entity);

        return MapSchedule(entity, new Dictionary<Guid, string> { [bridge.Id] = bridge.Name });
    }

    public async Task<BridgeSyncScheduleDto> ToggleScheduleAsync(Guid scheduleId, bool enabled)
    {
        var entity = await _repo.GetScheduleByIdAsync(scheduleId)
            ?? throw new DomainException("Sync schedule not found.");
        entity.IsEnabled = enabled;
        if (enabled && entity.NextRunAt <= DateTime.UtcNow)
            entity.NextRunAt = DateTime.UtcNow.AddMinutes(Math.Max(1, entity.IntervalMinutes));
        await _repo.UpdateScheduleAsync(entity);

        var bridge = await _bridgeRepo.GetByIdAsync(entity.BridgeId);
        return MapSchedule(entity, bridge != null ? new Dictionary<Guid, string> { [bridge.Id] = bridge.Name } : new());
    }

    public async Task<bool> DeleteScheduleAsync(Guid scheduleId)
    {
        var entity = await _repo.GetScheduleByIdAsync(scheduleId);
        if (entity == null) return false;
        await _repo.DeleteScheduleAsync(entity);
        return true;
    }

    public async Task<List<BridgeSyncRunLogDto>> GetRunLogsAsync(Guid? bridgeId = null, Guid? scheduleId = null, int take = 50)
    {
        var logs = await _repo.GetRunLogsAsync(bridgeId, scheduleId, take);
        return logs.Select(MapRunLog).ToList();
    }

    public async Task<BridgeSyncRunLogDto> ExecuteScheduleNowAsync(
        Guid scheduleId,
        string triggerType = "Manual",
        CancellationToken cancellationToken = default)
    {
        var schedule = await _repo.GetScheduleByIdAsync(scheduleId)
            ?? throw new DomainException("Sync schedule not found.");

        var startedAt = DateTime.UtcNow;
        var sw = Stopwatch.StartNew();

        string status;
        long rowsSynced = 0;
        string message;
        var errors = new List<string>();

        try
        {
            var mappings = DeserializeMappings(schedule.TableMappingsJson);
            var syncResult = await _bridgeService.SyncBridgeAsync(schedule.BridgeId, new BridgeSyncRequestDto
            {
                Direction = schedule.Direction,
                SyncMode = schedule.SyncMode,
                OverrideMappings = mappings.Count > 0 ? mappings : null,
                BatchSize = 500
            });

            rowsSynced = syncResult.TotalRowsSynced;
            errors = syncResult.Errors ?? new List<string>();
            if (syncResult.Success && errors.Count == 0)
                status = "Succeeded";
            else if (syncResult.TableReports.Any(t => t.Success))
                status = "PartialSuccess";
            else
                status = "Failed";

            message = syncResult.Message;
        }
        catch (Exception ex)
        {
            status = "Failed";
            message = $"Sync execution failed: {ex.Message}";
            errors.Add(ex.Message);
        }

        sw.Stop();
        var completedAt = DateTime.UtcNow;

        // Dispatch webhook if configured
        bool webhookSent = false;
        int? webhookStatusCode = null;
        string webhookMessage = string.Empty;

        bool shouldNotify = !string.IsNullOrWhiteSpace(schedule.WebhookUrl)
            && (!schedule.NotifyOnFailureOnly || status != "Succeeded");

        if (shouldNotify)
        {
            string eventName = status == "Failed" ? "bridge.sync.failed" : "bridge.sync.completed";
            var payload = new
            {
                @event = eventName,
                scheduleId = schedule.Id,
                scheduleName = schedule.Name,
                bridgeId = schedule.BridgeId,
                triggerType,
                direction = schedule.Direction,
                syncMode = schedule.SyncMode,
                status,
                rowsSynced,
                durationMs = sw.ElapsedMilliseconds,
                message,
                errors,
                startedAtUtc = startedAt,
                completedAtUtc = completedAt
            };

            var whResult = await SendWebhookAsync(schedule.WebhookUrl, schedule.WebhookSecret, eventName, payload, cancellationToken);
            webhookSent = whResult.sent;
            webhookStatusCode = whResult.statusCode;
            webhookMessage = whResult.message;
        }

        // Persist run log
        var runLog = new BridgeSyncRunLog
        {
            ScheduleId = schedule.Id,
            BridgeId = schedule.BridgeId,
            TriggerType = triggerType,
            Status = status,
            RowsSynced = rowsSynced,
            DurationMs = sw.ElapsedMilliseconds,
            Message = message,
            ErrorsJson = JsonSerializer.Serialize(errors, JsonOpts),
            WebhookSent = webhookSent,
            WebhookStatusCode = webhookStatusCode,
            WebhookMessage = webhookMessage,
            StartedAt = startedAt,
            CompletedAt = completedAt
        };
        await _repo.AddRunLogAsync(runLog);

        // Update schedule metadata & next run time
        schedule.LastRunAt = completedAt;
        schedule.NextRunAt = DateTime.UtcNow.AddMinutes(Math.Max(1, schedule.IntervalMinutes));
        schedule.LastRunStatus = status;
        schedule.LastRowsSynced = rowsSynced;
        schedule.LastDurationMs = sw.ElapsedMilliseconds;
        schedule.LastError = errors.FirstOrDefault() ?? string.Empty;
        schedule.TotalRuns++;
        await _repo.UpdateScheduleAsync(schedule);

        return MapRunLog(runLog);
    }

    public async Task<int> ProcessDueSchedulesAsync(CancellationToken cancellationToken = default)
    {
        if (!await SchedulerLock.WaitAsync(0, cancellationToken))
            return 0;

        try
        {
            var due = await _repo.GetDueSchedulesAsync(DateTime.UtcNow);
            int executed = 0;
            foreach (var schedule in due)
            {
                if (cancellationToken.IsCancellationRequested) break;
                try
                {
                    await ExecuteScheduleNowAsync(schedule.Id, "Scheduled", cancellationToken);
                    executed++;
                }
                catch
                {
                    // Errors are captured inside ExecuteScheduleNowAsync; continue remaining schedules
                }
            }
            return executed;
        }
        finally
        {
            SchedulerLock.Release();
        }
    }

    // =========================================================================
    // 3. WEBHOOK DISPATCH & TESTER (WITH HMAC-SHA256 SIGNATURE)
    // =========================================================================

    public async Task<TestWebhookResultDto> TestWebhookAsync(TestWebhookRequestDto request, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.WebhookUrl))
        {
            return new TestWebhookResultDto
            {
                Success = false,
                Message = "Webhook URL is required."
            };
        }

        var sw = Stopwatch.StartNew();
        var samplePayload = new
        {
            @event = "bridge.webhook.test",
            bridgeId = request.BridgeId ?? Guid.Empty,
            scheduleName = string.IsNullOrWhiteSpace(request.ScheduleName) ? "Enterprise Bridge Sync" : request.ScheduleName,
            status = "Succeeded",
            rowsSynced = 42,
            durationMs = 128,
            message = "Test webhook event from DBMSOnline Enterprise Bridge.",
            timestampUtc = DateTime.UtcNow
        };

        var result = await SendWebhookAsync(request.WebhookUrl.Trim(), request.WebhookSecret?.Trim() ?? string.Empty, "bridge.webhook.test", samplePayload, cancellationToken);
        sw.Stop();

        return new TestWebhookResultDto
        {
            Success = result.sent,
            StatusCode = result.statusCode,
            DurationMs = sw.ElapsedMilliseconds,
            Message = result.message,
            ResponseSnippet = result.snippet
        };
    }

    private async Task<(bool sent, int? statusCode, string message, string snippet)> SendWebhookAsync(
        string webhookUrl,
        string secret,
        string eventName,
        object payload,
        CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(webhookUrl, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return (false, null, "Invalid webhook URL (must start with http:// or https://).", string.Empty);
        }

        try
        {
            var json = JsonSerializer.Serialize(payload, JsonOpts);
            using var client = _httpClientFactory.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(15);

            using var req = new HttpRequestMessage(HttpMethod.Post, uri);
            req.Content = new StringContent(json, Encoding.UTF8, "application/json");
            req.Headers.Add("User-Agent", "DBMSOnline-Enterprise-Bridge/1.0");
            req.Headers.Add("X-DBMSOnline-Event", eventName);

            if (!string.IsNullOrWhiteSpace(secret))
            {
                using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
                var hash = hmac.ComputeHash(Encoding.UTF8.GetBytes(json));
                req.Headers.Add("X-DBMSOnline-Signature", $"sha256={Convert.ToHexString(hash).ToLowerInvariant()}");
            }

            using var resp = await client.SendAsync(req, cancellationToken);
            int code = (int)resp.StatusCode;
            string bodyText = string.Empty;
            try
            {
                bodyText = await resp.Content.ReadAsStringAsync(cancellationToken);
                if (bodyText.Length > 400) bodyText = bodyText[..400] + "...";
            }
            catch { }

            bool ok = resp.IsSuccessStatusCode;
            return (ok, code, ok ? $"Delivered (HTTP {code})" : $"Remote returned HTTP {code}", bodyText);
        }
        catch (Exception ex)
        {
            return (false, null, $"Webhook delivery failed: {ex.Message}", string.Empty);
        }
    }

    // =========================================================================
    // HELPERS
    // =========================================================================

    private static string GenerateApiKey()
    {
        byte[] bytes = RandomNumberGenerator.GetBytes(24);
        return "dbms_br_" + Convert.ToHexString(bytes).ToLowerInvariant();
    }

    private static string NormalizeSlug(string input)
    {
        string lower = (input ?? string.Empty).Trim().ToLowerInvariant();
        lower = Regex.Replace(lower, @"[\s_]+", "-");
        lower = SlugInvalidRegex.Replace(lower, string.Empty);
        lower = Regex.Replace(lower, @"-{2,}", "-").Trim('-');
        return lower.Length > 64 ? lower[..64].Trim('-') : lower;
    }

    private static bool ConstantTimeEquals(string a, string b)
    {
        byte[] hashA = SHA256.HashData(Encoding.UTF8.GetBytes(a));
        byte[] hashB = SHA256.HashData(Encoding.UTF8.GetBytes(b));
        return CryptographicOperations.FixedTimeEquals(hashA, hashB);
    }

    private static List<string> ExtractParameters(string sql)
    {
        return ParamTokenRegex.Matches(sql ?? string.Empty)
            .Select(m => m.Groups[1].Value)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static string SanitizeSqlParamValue(string raw)
    {
        string cleaned = (raw ?? string.Empty)
            .Replace("\0", string.Empty)
            .Replace(";", string.Empty)
            .Replace("--", string.Empty)
            .Replace("/*", string.Empty)
            .Replace("*/", string.Empty)
            .Replace("'", "''");
        return cleaned;
    }

    private static List<BridgeTableMappingDto> DeserializeMappings(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<List<BridgeTableMappingDto>>(json, JsonOpts) ?? new();
        }
        catch
        {
            return new();
        }
    }

    private static BridgeEndpointDto MapEndpoint(BridgeVirtualEndpoint e, Dictionary<Guid, string> bridgeMap) => new()
    {
        Id = e.Id,
        BridgeId = e.BridgeId,
        BridgeName = bridgeMap.TryGetValue(e.BridgeId, out var bn) ? bn : string.Empty,
        Name = e.Name,
        Slug = e.Slug,
        Description = e.Description,
        FederatedSql = e.FederatedSql,
        ApiKey = e.ApiKey,
        MaxRows = e.MaxRows,
        IsEnabled = e.IsEnabled,
        HitCount = e.HitCount,
        LastCalledAt = e.LastCalledAt,
        LastExecutionMs = e.LastExecutionMs,
        CreatedAt = e.CreatedAt,
        Parameters = ExtractParameters(e.FederatedSql)
    };

    private static BridgeSyncScheduleDto MapSchedule(BridgeSyncSchedule s, Dictionary<Guid, string> bridgeMap) => new()
    {
        Id = s.Id,
        BridgeId = s.BridgeId,
        BridgeName = bridgeMap.TryGetValue(s.BridgeId, out var bn) ? bn : string.Empty,
        Name = s.Name,
        Direction = s.Direction,
        SyncMode = s.SyncMode,
        TableMappings = DeserializeMappings(s.TableMappingsJson),
        IntervalMinutes = s.IntervalMinutes,
        IsEnabled = s.IsEnabled,
        WebhookUrl = s.WebhookUrl,
        WebhookSecret = s.WebhookSecret,
        NotifyOnFailureOnly = s.NotifyOnFailureOnly,
        NextRunAt = s.NextRunAt,
        LastRunAt = s.LastRunAt,
        LastRunStatus = s.LastRunStatus,
        LastRowsSynced = s.LastRowsSynced,
        LastDurationMs = s.LastDurationMs,
        LastError = s.LastError,
        TotalRuns = s.TotalRuns,
        CreatedAt = s.CreatedAt
    };

    private static BridgeSyncRunLogDto MapRunLog(BridgeSyncRunLog r)
    {
        List<string> errs;
        try { errs = JsonSerializer.Deserialize<List<string>>(r.ErrorsJson, JsonOpts) ?? new(); }
        catch { errs = new(); }

        return new BridgeSyncRunLogDto
        {
            Id = r.Id,
            ScheduleId = r.ScheduleId,
            BridgeId = r.BridgeId,
            TriggerType = r.TriggerType,
            Status = r.Status,
            RowsSynced = r.RowsSynced,
            DurationMs = r.DurationMs,
            Message = r.Message,
            Errors = errs,
            WebhookSent = r.WebhookSent,
            WebhookStatusCode = r.WebhookStatusCode,
            WebhookMessage = r.WebhookMessage,
            StartedAt = r.StartedAt,
            CompletedAt = r.CompletedAt
        };
    }
}
