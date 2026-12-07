using LootHub.Application.Common;
using LootHub.Application.Contracts.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LootHub.WebApi.Controllers;

[Route("api/admin/stats")]
[Authorize(Roles = Roles.Admin)]
public class AdminStatsController(IStatsService service) : ApiControllerBase
{
    [HttpGet("sales")]
    public async Task<IActionResult> GetSales([FromQuery] int days = 30, CancellationToken ct = default)
    {
        return Ok(await service.GetSalesAsync(days, ct));
    }
}
