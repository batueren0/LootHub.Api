using FluentValidation;
using LootHub.Application.Contracts.Services;
using LootHub.Application.Features;
using Microsoft.Extensions.DependencyInjection;
using System.Globalization;

namespace LootHub.Application;

public static class ServiceRegistration
{
    private static readonly Dictionary<string, string> DisplayNames = new()
    {
        ["Action"] = "İşlem", ["AddressId"] = "Adres", ["BrandId"] = "Marka", ["CategoryId"] = "Kategori",
        ["City"] = "Şehir", ["Country"] = "Ülke", ["Description"] = "Açıklama", ["Details"] = "Adres detayı",
        ["Email"] = "E-posta", ["FirstName"] = "Ad", ["ImageUrl"] = "Görsel adresi", ["Items"] = "Ürünler",
        ["LastName"] = "Soyad", ["Name"] = "Ad", ["Password"] = "Şifre", ["PhoneNumber"] = "Telefon",
        ["Price"] = "Fiyat", ["ProductId"] = "Ürün", ["Properties"] = "Özellikler", ["PropertyId"] = "Özellik",
        ["Quantity"] = "Adet", ["Status"] = "Durum", ["Stock"] = "Stok", ["Title"] = "Başlık", ["Value"] = "Değer",
    };

    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddValidatorsFromAssembly(typeof(ServiceRegistration).Assembly);

        ValidatorOptions.Global.LanguageManager.Culture = new CultureInfo("tr");
        ValidatorOptions.Global.DisplayNameResolver = (_, member, _) =>
            member is not null && DisplayNames.TryGetValue(member.Name, out var name) ? name : member?.Name;

        services.AddScoped<ICategoryService, CategoryService>();
        services.AddScoped<IBrandService, BrandService>();
        services.AddScoped<IPropertyService, PropertyService>();
        services.AddScoped<IProductService, ProductService>();
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<IAddressService, AddressService>();
        services.AddScoped<IOrderService, OrderService>();
        services.AddScoped<IStatsService, StatsService>();

        return services;
    }
}
