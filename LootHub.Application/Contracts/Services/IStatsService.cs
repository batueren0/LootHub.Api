using LootHub.Application.DTOs.Stats;

namespace LootHub.Application.Contracts.Services;

public interface IStatsService
{
    Task<SalesStatsResponse> GetSalesAsync(int days, CancellationToken ct = default);
}
