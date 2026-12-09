using LootHub.Application.Common;
using LootHub.Application.Contracts.Services;
using LootHub.Application.DTOs.Stats;
using LootHub.Domain.Entities;
using LootHub.Domain.Enums;

namespace LootHub.Application.Features;

public class StatsService(IUnitOfWork uow) : IStatsService
{
    private static readonly OrderStatus[] SoldStatuses = [OrderStatus.Paid, OrderStatus.Shipped, OrderStatus.Delivered];
    private static readonly TimeZoneInfo Turkey = TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul");
    public async Task<SalesStatsResponse> GetSalesAsync(int days, CancellationToken ct = default)
    {
        days = Math.Clamp(days, 1, 90);

        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Turkey).DateTime);
        var from = today.AddDays(-(days - 1));
        var fromUtc = new DateTimeOffset(from.ToDateTime(TimeOnly.MinValue), Turkey.BaseUtcOffset);

        var orders = await uow.Orders.GetListAsync(new QueryOptions<Order>
        {
            Predicate = o => o.CreatedAtUtc >= fromUtc && SoldStatuses.Contains(o.Status)
        }, ct);

        var byDay = orders
            .GroupBy(o => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(o.CreatedAtUtc, Turkey).DateTime))
            .ToDictionary(
            g => g.Key,
            g => (Revenue: g.Sum(o => o.TotalAmount.Amount), Count: g.Count()));

        var daily = Enumerable.Range(0, days)
            .Select(i => from.AddDays(i))
            .Select(day => byDay.TryGetValue(day, out var v)
            ? new DailySalesResponse(day, v.Revenue, v.Count)
            : new DailySalesResponse(day, 0, 0))
            .ToList();

        return new SalesStatsResponse(daily, daily.Sum(d => d.Revenue), daily.Sum(d => d.OrderCount));
    }
}
