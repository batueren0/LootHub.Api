namespace LootHub.Application.DTOs.Stats;

public sealed record DailySalesResponse(
    DateOnly Date,
    decimal Revenue,
    int OrderCount
    );
