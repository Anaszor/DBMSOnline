using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using DBMSOnline.Application.DTOs;
using DBMSOnline.Application.Interfaces;

namespace DBMSOnline.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class MigrationController : ControllerBase
{
    private readonly IDataMigrationAppService _migrationService;

    public MigrationController(IDataMigrationAppService migrationService)
    {
        _migrationService = migrationService;
    }

    [HttpPost("plan")]
    public async Task<ActionResult<MigrationPlanResultDto>> CreatePlan([FromBody] MigrationPlanRequestDto request)
    {
        return Ok(await _migrationService.CreateMigrationPlanAsync(request));
    }

    [HttpPost("execute")]
    public async Task<ActionResult<ExecuteMigrationResultDto>> Execute([FromBody] ExecuteMigrationRequestDto request)
    {
        return Ok(await _migrationService.ExecuteMigrationAsync(request));
    }

    [HttpPost("start")]
    public async Task<ActionResult<MigrationProgressDto>> Start([FromBody] ExecuteMigrationRequestDto request)
    {
        return Ok(await _migrationService.StartMigrationJobAsync(request));
    }

    [HttpGet("progress/{jobId:guid}")]
    public ActionResult<MigrationProgressDto> GetProgress(Guid jobId)
    {
        var progress = _migrationService.GetMigrationProgress(jobId);
        if (progress == null) return NotFound(new { message = "Migration job not found." });
        return Ok(progress);
    }

    [HttpPost("cancel/{jobId:guid}")]
    public ActionResult<object> Cancel(Guid jobId)
    {
        bool cancelled = _migrationService.CancelMigrationJob(jobId);
        return Ok(new { cancelled, jobId });
    }

    [HttpGet("history")]
    public async Task<ActionResult<List<MigrationJobHistoryDto>>> GetHistory()
    {
        return Ok(await _migrationService.GetMigrationHistoryAsync());
    }

    [HttpPost("create-database")]
    public async Task<ActionResult<CreateTargetDatabaseResultDto>> CreateTargetDatabase([FromBody] CreateTargetDatabaseRequestDto request)
    {
        return Ok(await _migrationService.CreateTargetDatabaseAsync(request));
    }
}
