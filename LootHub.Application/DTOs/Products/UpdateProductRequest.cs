namespace LootHub.Application.DTOs.Products;

public sealed record UpdateProductRequest(
    string Name,
    string Description,
    decimal Price,
    string? ImageUrl,
    Guid BrandId,
    Guid CategoryId,
    IReadOnlyList<ProductPropertyRequest> Properties
    );
