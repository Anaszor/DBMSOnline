using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using DBMSOnline.Application.DTOs;
using DBMSOnline.Application.Interfaces;

namespace DBMSOnline.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class BridgeController : ControllerBase
{
    private readonly IDatabaseBridgeAppService _bridgeService;
    private readonly IBridgeIntegrationAppService _integrationService;

    public BridgeController(
        IDatabaseBridgeAppService bridgeService,
        IBridgeIntegrationAppService integrationService)
    {
        _bridgeService = bridgeService;
        _integrationService = integrationService;
    }

    [HttpGet]
    public async Task<ActionResult<List<DatabaseBridgeDto>>> GetAll()
    {
        return Ok(await _bridgeService.GetAllBridgesAsync());
    }

    [HttpPost]
    public async Task<ActionResult<DatabaseBridgeDto>> Save([FromBody] CreateBridgeRequestDto request)
    {
        return Ok(await _bridgeService.SaveBridgeAsync(request));
    }

    [HttpDelete("{id:guid}")]
    public async Task<ActionResult<bool>> Delete(Guid id)
    {
        return Ok(await _bridgeService.DeleteBridgeAsync(id));
    }

    [HttpPost("{id:guid}/test")]
    public async Task<ActionResult<BridgeHealthResultDto>> TestHealth(Guid id)
    {
        return Ok(await _bridgeService.TestBridgeHealthAsync(id));
    }

    [HttpPost("federated-query")]
    public async Task<ActionResult<BridgeFederatedQueryResultDto>> ExecuteFederatedQuery([FromBody] BridgeFederatedQueryRequestDto request)
    {
        return Ok(await _bridgeService.ExecuteFederatedQueryAsync(request));
    }

    [HttpPost("{id:guid}/sync")]
    public async Task<ActionResult<BridgeSyncResultDto>> Sync(Guid id, [FromBody] BridgeSyncRequestDto request)
    {
        return Ok(await _bridgeService.SyncBridgeAsync(id, request));
    }

    [HttpPost("native-script")]
    public async Task<ActionResult<BridgeNativeScriptResultDto>> GenerateNativeScript([FromBody] BridgeNativeScriptRequestDto request)
    {
        return Ok(await _bridgeService.GenerateNativeBridgeScriptAsync(request));
    }

    // =========================================================================
    // ENTERPRISE VIRTUAL API ENDPOINTS + GATEWAY (X-API-Key)
    // =========================================================================

    [HttpGet("endpoints")]
    public async Task<ActionResult<List<BridgeEndpointDto>>> GetEndpoints([FromQuery] Guid? bridgeId = null)
    {
        return Ok(await _integrationService.GetEndpointsAsync(bridgeId));
    }

    [HttpPost("endpoints")]
    public async Task<ActionResult<BridgeEndpointDto>> SaveEndpoint([FromBody] SaveBridgeEndpointRequestDto request)
    {
        return Ok(await _integrationService.SaveEndpointAsync(request));
    }

    [HttpPost("endpoints/{id:guid}/rotate-key")]
    public async Task<ActionResult<BridgeEndpointDto>> RotateEndpointKey(Guid id)
    {
        return Ok(await _integrationService.RotateEndpointApiKeyAsync(id));
    }

    [HttpPost("endpoints/{id:guid}/toggle")]
    public async Task<ActionResult<BridgeEndpointDto>> ToggleEndpoint(Guid id, [FromQuery] bool enabled = true)
    {
        return Ok(await _integrationService.ToggleEndpointAsync(id, enabled));
    }

    [HttpDelete("endpoints/{id:guid}")]
    public async Task<ActionResult<bool>> DeleteEndpoint(Guid id)
    {
        return Ok(await _integrationService.DeleteEndpointAsync(id));
    }

    /// <summary>
    /// Enterprise External App Gateway (GET): Call with X-API-Key header or ?api_key=...
    /// Supports optional ?limit=100 and custom {{param}} query string parameters.
    /// </summary>
    [HttpGet("gateway/{slug}")]
    public async Task<IActionResult> InvokeGatewayGet(string slug)
    {
        string? apiKey = Request.Headers["X-API-Key"].FirstOrDefault()
            ?? Request.Query["api_key"].FirstOrDefault();

        int? limit = int.TryParse(Request.Query["limit"].FirstOrDefault(), out int parsedLimit)
            ? parsedLimit
            : null;

        var queryParams = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in Request.Query)
        {
            if (kv.Key.Equals("api_key", StringComparison.OrdinalIgnoreCase)
                || kv.Key.Equals("limit", StringComparison.OrdinalIgnoreCase))
                continue;
            queryParams[kv.Key] = kv.Value.FirstOrDefault() ?? string.Empty;
        }

        var (statusCode, body) = await _integrationService.InvokeGatewayAsync(slug, apiKey, queryParams, limit);
        return StatusCode(statusCode, body);
    }

    /// <summary>
    /// Enterprise External App Gateway (POST): Call with X-API-Key header + optional JSON params/limit.
    /// </summary>
    [HttpPost("gateway/{slug}")]
    public async Task<IActionResult> InvokeGatewayPost(string slug, [FromBody] BridgeGatewayInvokeBodyDto? bodyRequest)
    {
        string? apiKey = Request.Headers["X-API-Key"].FirstOrDefault()
            ?? Request.Query["api_key"].FirstOrDefault();

        var (statusCode, body) = await _integrationService.InvokeGatewayAsync(
            slug,
            apiKey,
            bodyRequest?.Params,
            bodyRequest?.Limit);
        return StatusCode(statusCode, body);
    }

    // =========================================================================
    // AUTOMATIC SCHEDULED SYNC (CRON / INTERVAL) & WEBHOOKS
    // =========================================================================

    [HttpGet("schedules")]
    public async Task<ActionResult<List<BridgeSyncScheduleDto>>> GetSchedules([FromQuery] Guid? bridgeId = null)
    {
        return Ok(await _integrationService.GetSchedulesAsync(bridgeId));
    }

    [HttpPost("schedules")]
    public async Task<ActionResult<BridgeSyncScheduleDto>> SaveSchedule([FromBody] SaveBridgeSyncScheduleRequestDto request)
    {
        return Ok(await _integrationService.SaveScheduleAsync(request));
    }

    [HttpPost("schedules/{id:guid}/toggle")]
    public async Task<ActionResult<BridgeSyncScheduleDto>> ToggleSchedule(Guid id, [FromQuery] bool enabled = true)
    {
        return Ok(await _integrationService.ToggleScheduleAsync(id, enabled));
    }

    [HttpPost("schedules/{id:guid}/run-now")]
    public async Task<ActionResult<BridgeSyncRunLogDto>> RunScheduleNow(Guid id, CancellationToken cancellationToken)
    {
        return Ok(await _integrationService.ExecuteScheduleNowAsync(id, "Manual", cancellationToken));
    }

    [HttpDelete("schedules/{id:guid}")]
    public async Task<ActionResult<bool>> DeleteSchedule(Guid id)
    {
        return Ok(await _integrationService.DeleteScheduleAsync(id));
    }

    [HttpGet("schedules/runs")]
    public async Task<ActionResult<List<BridgeSyncRunLogDto>>> GetScheduleRuns(
        [FromQuery] Guid? bridgeId = null,
        [FromQuery] Guid? scheduleId = null,
        [FromQuery] int take = 50)
    {
        return Ok(await _integrationService.GetRunLogsAsync(bridgeId, scheduleId, take));
    }

    [HttpPost("webhooks/test")]
    public async Task<ActionResult<TestWebhookResultDto>> TestWebhook(
        [FromBody] TestWebhookRequestDto request,
        CancellationToken cancellationToken)
    {
        return Ok(await _integrationService.TestWebhookAsync(request, cancellationToken));
    }

    /// <summary>
    /// Built-in local webhook receiver for instant testing without external tools.
    /// </summary>
    [HttpPost("webhooks/echo")]
    public IActionResult WebhookEcho([FromBody] object? payload)
    {
        return Ok(new
        {
            received = true,
            eventHeader = Request.Headers["X-DBMSOnline-Event"].FirstOrDefault() ?? "none",
            signaturePresent = !string.IsNullOrEmpty(Request.Headers["X-DBMSOnline-Signature"].FirstOrDefault()),
            receivedAtUtc = DateTime.UtcNow
        });
    }
}
