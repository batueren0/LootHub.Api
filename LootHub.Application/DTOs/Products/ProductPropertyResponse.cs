namespace LootHub.Application.DTOs.Products;

public sealed record ProductPropertyResponse(
    Guid PropertyId,
    string Name,
    string Value
    );
