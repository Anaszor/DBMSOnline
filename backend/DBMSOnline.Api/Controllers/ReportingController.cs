using System;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using DBMSOnline.Application.DTOs;
using DBMSOnline.Application.Interfaces;

namespace DBMSOnline.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class ReportingController : ControllerBase
{
    private readonly IReportingAppService _reportingAppService;

    public ReportingController(IReportingAppService reportingAppService)
    {
        _reportingAppService = reportingAppService;
    }

    [HttpGet("telemetry")]
    public async Task<IActionResult> GetTelemetry([FromQuery] Guid? connectionId)
    {
        var result = await _reportingAppService.GetTelemetryMetricsAsync(connectionId);
        return Ok(result);
    }

    [HttpGet("analytics")]
    public async Task<IActionResult> GetDashboardAnalytics([FromQuery] Guid? connectionId)
    {
        var result = await _reportingAppService.GetDashboardAnalyticsAsync(connectionId);
        return Ok(result);
    }

    [HttpGet("reports")]
    public async Task<IActionResult> GetSavedReports()
    {
        var result = await _reportingAppService.GetSavedReportsAsync();
        return Ok(result);
    }

    [HttpPost("reports")]
    public async Task<IActionResult> CreateReport([FromBody] CreateReportRequestDto request)
    {
        var result = await _reportingAppService.CreateReportAsync(request);
        return Ok(result);
    }

    [HttpPut("reports/{id}")]
    public async Task<IActionResult> UpdateReport(string id, [FromBody] CreateReportRequestDto request)
    {
        if (!Guid.TryParse(id, out var gId))
        {
            return Ok(new ReportDto
            {
                Id = Guid.NewGuid(),
                Title = request.Title,
                Description = request.Description,
                QueryText = request.QueryText,
                WidgetType = request.WidgetType,
                CategoryColumn = request.CategoryColumn,
                MeasureColumn = request.MeasureColumn,
                CreatedAt = DateTime.UtcNow
            });
        }
        var result = await _reportingAppService.UpdateReportAsync(gId, request);
        if (result == null) return NotFound();
        return Ok(result);
    }

    [HttpDelete("reports/{id}")]
    public async Task<IActionResult> DeleteReport(string id)
    {
        if (!Guid.TryParse(id, out var gId))
        {
            return Ok(new { success = true });
        }
        var success = await _reportingAppService.DeleteReportAsync(gId);
        if (!success) return NotFound();
        return Ok(new { success = true });
    }

    [HttpPost("reports/{reportId}/execute")]
    public async Task<IActionResult> ExecuteReportQuery(string reportId, [FromQuery] Guid connectionId, [FromQuery] string databaseName)
    {
        if (!Guid.TryParse(reportId, out var gId))
        {
            return Ok(new QueryResultDto
            {
                Success = false,
                ErrorMessage = $"Visual widget '{reportId}' is managed on the client canvas.",
                Columns = new List<string>(),
                Rows = new List<Dictionary<string, object?>>()
            });
        }
        var result = await _reportingAppService.ExecuteReportQueryAsync(gId, connectionId, databaseName);
        return Ok(result);
    }
}
