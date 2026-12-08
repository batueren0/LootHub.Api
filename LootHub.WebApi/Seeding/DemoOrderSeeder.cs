using LootHub.Domain.Entities;
using LootHub.Domain.Enums;
using LootHub.Domain.ValueObjects;
using LootHub.Infrastructure.Persistence.Context;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace LootHub.WebApi.Seeding;

/// <summary>
/// Development ortamında panel, grafik ve sipariş listeleri dolu görünsün diye demo müşteri ve son 30 güne yayılmış siparişler ekler.
/// Bir kez çalışır: demo müşterilerinden biri varsa hiçbir şey yapmaz. Sabit tohumlu Random ile her bilgisayarda aynı veri oluşur.
/// Demo müşterileri şifresizdir (giriş yapamaz). Demo siparişlerinin gerçek iyzico ödemesi yoktur; iptal/iade demosu gerçek bir siparişle yapılır.
/// Ürün stoklarına dokunmaz.
/// </summary>
public static class DemoOrderSeeder
{
    private const string DemoEmailDomain = "@demo.loothub.test";
    private const int Days = 30;

    private sealed record DemoCustomer(string FirstName, string LastName, string Email, string Phone, string City, string Details);

    private static readonly DemoCustomer[] Customers =
    [
        new("Ayşe", "Yılmaz", "ayse.yilmaz" + DemoEmailDomain, "5321112233", "İstanbul", "Moda Cad. No: 12 D: 4, Kadıköy"),
        new("Mehmet", "Kaya", "mehmet.kaya" + DemoEmailDomain, "5332223344", "Ankara", "Tunalı Hilmi Cad. No: 45 D: 7, Çankaya"),
        new("Elif", "Demir", "elif.demir" + DemoEmailDomain, "5343334455", "İzmir", "Kıbrıs Şehitleri Cad. No: 88, Alsancak"),
        new("Can", "Öztürk", "can.ozturk" + DemoEmailDomain, "5354445566", "Bursa", "Atatürk Cad. No: 21 D: 3, Osmangazi"),
        new("Zeynep", "Arslan", "zeynep.arslan" + DemoEmailDomain, "5365556677", "Antalya", "Işıklar Cad. No: 9 D: 2, Muratpaşa"),
    ];

    public static async Task SeedAsync(IServiceProvider services, CancellationToken ct = default)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();

        if (await userManager.FindByEmailAsync(Customers[0].Email) is not null)
            return;

        var products = await db.Products
            .Where(p => p.IsActive)
            .OrderBy(p => p.Name)
            .Select(p => new { p.Id, p.Name, Price = p.UnitPrice.Amount })
            .ToListAsync(ct);
        if (products.Count == 0)
            return;

        var users = new List<(AppUser User, DemoCustomer Info)>();
        foreach (var info in Customers)
        {
            var user = new AppUser
            {
                FirstName = info.FirstName,
                LastName = info.LastName,
                UserName = info.Email,
                Email = info.Email,
                PhoneNumber = info.Phone,
            };

            var result = await userManager.CreateAsync(user);
            if (!result.Succeeded)
                throw new InvalidOperationException(string.Join(", ", result.Errors.Select(e => e.Description)));

            db.Set<UserAddress>().Add(new UserAddress
            {
                UserId = user.Id,
                Title = "Ev",
                Details = info.Details,
                City = info.City,
                Country = "Türkiye",
            });
            users.Add((user, info));
        }

        var random = new Random(42);
        var turkeyOffset = TimeSpan.FromHours(3);
        var today = DateTimeOffset.UtcNow.ToOffset(turkeyOffset).Date;
        var usedNumbers = new HashSet<string>();

        for (var daysAgo = Days - 1; daysAgo >= 0; daysAgo--)
        {
            var day = today.AddDays(-daysAgo);
            var isWeekend = day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
            var orderCount = random.Next(isWeekend ? 1 : 0, isWeekend ? 4 : 3);

            for (var n = 0; n < orderCount; n++)
            {
                var (user, info) = users[random.Next(users.Count)];
                var createdAt = new DateTimeOffset(day.AddHours(random.Next(9, 24)).AddMinutes(random.Next(60)), turkeyOffset).ToUniversalTime();
                var status = PickStatus(daysAgo, random);

                var items = products
                    .OrderBy(_ => random.Next())
                    .Take(random.Next(1, 4))
                    .Select(p => new OrderItem
                    {
                        ProductId = p.Id,
                        ProductName = p.Name,
                        Quantity = random.Next(1, 3),
                        UnitPrice = Money.TRY(p.Price),
                        CreatedAtUtc = createdAt,
                        LastModifiedAtUtc = createdAt,
                    })
                    .ToList();
                var total = items.Sum(i => i.UnitPrice.Amount * i.Quantity);

                string orderNumber;
                do orderNumber = $"LH-{createdAt.ToOffset(turkeyOffset):yyyyMMdd}-{random.Next(0x1000000):X6}";
                while (!usedNumbers.Add(orderNumber));

                var order = new Order
                {
                    UserId = user.Id,
                    OrderNumber = orderNumber,
                    CustomerName = $"{info.FirstName} {info.LastName}",
                    CustomerEmail = info.Email,
                    Phone = info.Phone,
                    TotalAmount = Money.TRY(total),
                    Address = Address.Create("Ev", info.Details, info.City, "Türkiye"),
                    Status = status,
                    Items = items,
                    CreatedAtUtc = createdAt,
                    LastModifiedAtUtc = createdAt,
                };

                if (status is not OrderStatus.PendingPayment and not OrderStatus.Cancelled)
                {
                    order.Payments.Add(new Payment
                    {
                        Amount = Money.TRY(total),
                        Method = PaymentMethod.CreditCard,
                        Status = status == OrderStatus.Returned ? PaymentStatus.Refunded : PaymentStatus.Completed,
                        ProviderPaymentId = $"demo-{orderNumber}",
                        PaidAtUtc = createdAt.AddMinutes(2),
                        CreatedAtUtc = createdAt,
                        LastModifiedAtUtc = createdAt,
                    });
                }

                db.Orders.Add(order);
            }
        }

        await db.SaveChangesAsync(ct);
    }

    private static OrderStatus PickStatus(int daysAgo, Random random)
    {
        var roll = random.Next(100);
        return daysAgo switch
        {
            >= 7 => roll switch { < 80 => OrderStatus.Delivered, < 90 => OrderStatus.Returned, _ => OrderStatus.Cancelled },
            >= 3 => roll switch { < 70 => OrderStatus.Shipped, < 90 => OrderStatus.Delivered, _ => OrderStatus.Cancelled },
            _ => roll switch { < 70 => OrderStatus.Paid, < 90 => OrderStatus.PendingPayment, _ => OrderStatus.Cancelled },
        };
    }
}
