using LootHub.Infrastructure.Persistence.Context;
using Microsoft.EntityFrameworkCore;

namespace LootHub.WebApi.Seeding;

/// <summary>
/// Development ortamında demo ürünlerine Pexels'ten ücretsiz lisanslı fotoğraf adresi ekler (https://www.pexels.com/license/).
/// Fotoğraflar ürünün birebir modeli değil, aynı türden ürünlerdir.
/// Sadece görseli boş olan ürünlere dokunur; admin panelinden değiştirilen görsel korunur.
/// </summary>
public static class ProductImageSeeder
{
    private static readonly Dictionary<string, int> PexelsPhotoIds = new()
    {
        ["logitech-g-pro-x-superlight"] = 33490580,
        ["razer-deathadder-v3-pro"] = 2115256,
        ["logitech-g502-x-plus"] = 35623109,
        ["steelseries-rival-3"] = 7091923,
        ["hyperx-pulsefire-haste-2"] = 32890143,
        ["logitech-g-pro"] = 671629,
        ["logitech-g-pro-x-tkl"] = 7915211,
        ["corsair-k70-rgb-pro"] = 32755757,
        ["razer-blackwidow-v4"] = 28842075,
        ["steelseries-apex-pro-tkl"] = 38475089,
        ["hyperx-alloy-origins-core"] = 3812048,
        ["hyperx-cloud-iii"] = 18441496,
        ["logitech-g-pro-x-2-lightspeed"] = 2046807,
        ["razer-blackshark-v2-x"] = 28993064,
        ["steelseries-arctis-nova-7"] = 3165335,
        ["asus-rog-swift-pg27aqdm"] = 30469972,
        ["corsair-xeneon-27qhd240"] = 20213722,
        ["razer-gigantus-v2-xxl"] = 28779687,
        ["steelseries-qck-heavy-xxl"] = 30265373,
    };

    private static string PhotoUrl(int id) =>
        $"https://images.pexels.com/photos/{id}/pexels-photo-{id}.jpeg?auto=compress&cs=tinysrgb&w=800";

    public static async Task SeedAsync(IServiceProvider services, CancellationToken ct = default)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var slugs = PexelsPhotoIds.Keys.ToList();
        var products = await db.Products
            .Where(p => slugs.Contains(p.Slug) && p.ImageUrl == null)
            .ToListAsync(ct);

        foreach (var product in products)
            product.ImageUrl = PhotoUrl(PexelsPhotoIds[product.Slug]);

        if (products.Count > 0)
            await db.SaveChangesAsync(ct);
    }
}
