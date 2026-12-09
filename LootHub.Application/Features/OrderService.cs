using FluentValidation;
using LootHub.Application.Common;
using LootHub.Application.Contracts.Services;
using LootHub.Application.DTOs.Order;
using LootHub.Domain.Entities;
using LootHub.Domain.Enums;
using LootHub.Domain.ValueObjects;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace LootHub.Application.Features;

public class OrderService(IUnitOfWork uow,
    UserManager<AppUser> userManager,
    IValidator<CreateOrderRequest> createOrderValidator,
    IValidator<UpdateOrderStatusRequest> updateStatusValidator,
    IPaymentGateway paymentGateway
    ) : IOrderService
{
    public async Task<Result<OrderDetailResponse>> CreateAsync(Guid userId, CreateOrderRequest request, CancellationToken ct = default)
    {
        var validationResult = await createOrderValidator.ValidateAsync(request, ct);
        if (!validationResult.IsValid)
            return Result<OrderDetailResponse>.Failure(ErrorType.Validation, string.Join(", ", validationResult.Errors.Select(e => e.ErrorMessage)));

        var address = await uow.UserAddresses.GetAsync(new QueryOptions<UserAddress>
        {
            Predicate = a => a.UserId == userId && a.Id == request.AddressId
        }, ct);
        if (address is null)
            return Result<OrderDetailResponse>.Failure(ErrorType.NotFound, "Adres bulunamadı.");

        var customer = await userManager.FindByIdAsync(userId.ToString());
        if (customer is null)
            return Result<OrderDetailResponse>.Failure(ErrorType.NotFound, "Kullanıcı bulunamadı.");

        var productsIds = request.Items.Select(i => i.ProductId).ToList();
        var products = await uow.Products.GetListAsync(new QueryOptions<Product>
        {
            Predicate = p => productsIds.Contains(p.Id)
        }, ct);
        if (products.Count() != productsIds.Count)
            return Result<OrderDetailResponse>.Failure(ErrorType.NotFound, "Ürünlerden biri ya da birkaçı artık mevcut değil.");

        var productsById = products.ToDictionary(p => p.Id);

        foreach (var item in request.Items)
        {
            var product = productsById[item.ProductId];

            if (product.Stock < item.Quantity)
                return Result<OrderDetailResponse>.Failure(ErrorType.Conflict, $"{product.Name} için yeterli stok yok. Mevcut: {product.Stock}.");
        }

        var items = request.Items.Select(i =>
        {
            var product = productsById[i.ProductId];
            return new OrderItem
            {
                ProductId = product.Id,
                ProductName = product.Name,
                UnitPrice = Money.TRY(product.UnitPrice.Amount),
                Quantity = i.Quantity
            };
        }).ToList();

        var order = new Order
        {
            UserId = userId,
            OrderNumber = GenerateOrderNumber(),
            CustomerName = $"{customer.FirstName} {customer.LastName}",
            CustomerEmail = customer.Email!,
            Phone = customer.PhoneNumber ?? string.Empty,
            Address = Address.Create(address.Title, address.Details, address.City, address.Country),
            TotalAmount = Money.TRY(items.Sum(i => i.TotalAmount.Amount)),
            Status = OrderStatus.PendingPayment,
            Items = items
        };

        await uow.Orders.AddAsync(order, ct);
        await uow.SaveChangesAsync(ct);

        return Result<OrderDetailResponse>.Success(ToDetailResponse(order));

    }

    public async Task<Result<OrderDetailResponse>> GetByOrderNumberAsync(Guid userId, string orderNumber, CancellationToken ct = default)
    {
        var order = await uow.Orders.GetAsync(new QueryOptions<Order>
        {
            Predicate = o => o.UserId == userId && o.OrderNumber == orderNumber,
            Include = q => q.Include(o => o.Items)
        }, ct);
        if (order is null)
            return Result<OrderDetailResponse>.Failure(ErrorType.NotFound, "Sipariş bulunamadı.");

        return Result<OrderDetailResponse>.Success(ToDetailResponse(order));
    }

    public async Task<IReadOnlyList<OrderSummaryResponse>> GetMyOrdersAsync(Guid userId, CancellationToken ct = default)
    {
        var orders = await uow.Orders.GetListAsync(new QueryOptions<Order>
        {
            Predicate = o => o.UserId == userId,
            OrderBy = o => o.OrderByDescending(o => o.CreatedAtUtc),
            Include = q => q.Include(o => o.Items)
        }, ct);

        return orders.Select(ToSummaryResponse).ToList();
    }

    public async Task<Result<StartPaymentResponse>> StartPaymentAsync(Guid userId, string orderNumber, CancellationToken ct = default)
    {
        var order = await uow.Orders.GetAsync(new QueryOptions<Order>
        {
            Predicate = q => q.UserId == userId && q.OrderNumber == orderNumber,
            Include = q => q.Include(o => o.Items)
        }, ct);
        if (order is null)
            return Result<StartPaymentResponse>.Failure(ErrorType.NotFound, "Sipariş bulunamadı.");

        if (order.Status != OrderStatus.PendingPayment)
            return Result<StartPaymentResponse>.Failure(ErrorType.Conflict, "Sadece ödeme bekleyen siparişler ödenebilir.");

        var result = await paymentGateway.InitializeAsync(order, ct);
        if (!result.IsSuccess)
            return Result<StartPaymentResponse>.Failure(ErrorType.Conflict, result.ErrorMessage ?? "Ödeme başlatılamadı.");

        var payment = new Payment
        {
            OrderId = order.Id,
            Amount = Money.TRY(order.TotalAmount.Amount),
            Status = PaymentStatus.Pending,
            ProviderToken = result.Token
        };

        await uow.Payments.AddAsync(payment, ct);
        await uow.SaveChangesAsync(ct);

        return Result<StartPaymentResponse>.Success(new StartPaymentResponse(result.Token!, result.PaymentPageUrl!));
    }

    public async Task<Result<OrderDetailResponse>> VerifyPaymentAsync(Guid userId, string orderNumber, string token, CancellationToken ct = default)
    {
        var payment = await uow.Payments.GetAsync(new QueryOptions<Payment>
        {
            Predicate = p => p.ProviderToken == token
                && p.Order!.UserId == userId
                && p.Order.OrderNumber == orderNumber,
            Include = q => q.Include(p => p.Order).ThenInclude(o => o!.Items),
            IsTracking = true
        }, ct);
        if (payment is null)
            return Result<OrderDetailResponse>.Failure(ErrorType.NotFound, "Ödeme bulunamadı.");

        var order = payment.Order!;

        if (payment.Status != PaymentStatus.Pending)
            return Result<OrderDetailResponse>.Failure(ErrorType.Conflict, "Bu ödeme zaten işlenmiş.");

        var result = await paymentGateway.VerifyAsync(token, ct);
        if (!result.IsSuccess)
        {
            payment.Status = PaymentStatus.Failed;
            payment.FailureReason = result.FailureReason;
            await uow.SaveChangesAsync(ct);
            return Result<OrderDetailResponse>.Failure(ErrorType.PaymentRequired, result.FailureReason ?? "Ödeme başarısız oldu.");
        }

        if (order.Status != OrderStatus.PendingPayment)
            return await RefundCapturedPaymentAsync(payment, result.ProviderPaymentId, "Bu sipariş artık ödenemez.", ct);

        var productsIds = order.Items.Select(i => i.ProductId).ToList();
        var products = await uow.Products.GetListAsync(new QueryOptions<Product>
        {
            Predicate = p => productsIds.Contains(p.Id),
            IsTracking = true
        }, ct);
        if (products.Count() != productsIds.Count)
            return await RefundCapturedPaymentAsync(payment, result.ProviderPaymentId, "Siparişteki ürünlerden biri ya da birkaçı artık satışta değil.", ct);


        var productsById = products.ToDictionary(p => p.Id);

        foreach (var item in order.Items)
        {
            var product = productsById[item.ProductId];

            if (product.Stock < item.Quantity)
                return await RefundCapturedPaymentAsync(payment, result.ProviderPaymentId, "Ürün stokta kalmadı.", ct);
        }

        foreach (var item in order.Items)
        {
            var product = productsById[item.ProductId];

            product.Stock -= item.Quantity;
        }

        payment.Status = PaymentStatus.Completed;
        payment.ProviderPaymentId = result.ProviderPaymentId;
        payment.PaidAtUtc = DateTimeOffset.UtcNow;
        order.Status = OrderStatus.Paid;

        try
        {
            await uow.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            var refund = await paymentGateway.RefundAsync(payment, ct); 
            return Result<OrderDetailResponse>.Failure(ErrorType.Conflict, refund.IsSuccess
                ? "Ödeme sırasında stok değişti. Ödemen iade edildi."
                : "Ödeme sırasında stok değişti. Ödemen elle iade edilecek.");
        }
        return Result<OrderDetailResponse>.Success(ToDetailResponse(order));

    }

    public async Task<Result> CancelAsync(Guid userId, string orderNumber, CancellationToken ct = default)
    {
        var order = await uow.Orders.GetAsync(new QueryOptions<Order>
        {
            Predicate = o => o.UserId == userId && o.OrderNumber == orderNumber,
            IsTracking = true
        }, ct);
        if (order is null)
            return Result.Failure(ErrorType.NotFound, "Sipariş bulunamadı.");

        if (order.Status != OrderStatus.PendingPayment)
            return Result.Failure(ErrorType.Conflict, "Sadece ödeme bekleyen siparişler iptal edilebilir.");

        order.Status = OrderStatus.Cancelled;
        await uow.SaveChangesAsync(ct);

        return Result.Success();
    }

    public async Task<PagedResult<OrderSummaryResponse>> GetPagedForAdminAsync(AdminOrderQuery query, CancellationToken ct = default)
    {
        query = query with
        {
            Page = Math.Max(query.Page, 1),
            PageSize = Math.Clamp(query.PageSize, 1, 50)
        };

        var paged = await uow.Orders.GetPagedAsync(query, ct);

        return new PagedResult<OrderSummaryResponse>
        {
            Items = paged.Items.Select(ToSummaryResponse).ToList(),
            Page = paged.Page,
            PageSize = paged.PageSize,
            TotalCount = paged.TotalCount
        };
    }

    public async Task<Result<OrderDetailResponse>> GetByOrderNumberForAdminAsync(string orderNumber, CancellationToken ct = default)
    {
        var order = await uow.Orders.GetAsync(new QueryOptions<Order>
        {
            Predicate = o => o.OrderNumber == orderNumber,
            Include = q => q.Include(o => o.Items)
        }, ct);
        if (order is null)
            return Result<OrderDetailResponse>.Failure(ErrorType.NotFound, "Sipariş bulunamadı.");

        return Result<OrderDetailResponse>.Success(ToDetailResponse(order));
    }

    public async Task<Result> UpdateStatusAsync(string orderNumber, UpdateOrderStatusRequest request, CancellationToken ct = default)
    {
        var validationResult = await updateStatusValidator.ValidateAsync(request, ct);
        if (!validationResult.IsValid)
            return Result.Failure(ErrorType.Validation, string.Join(", ", validationResult.Errors.Select(e => e.ErrorMessage)));

        var order = await uow.Orders.GetAsync(new QueryOptions<Order>
        {
            Predicate = o => o.OrderNumber == orderNumber,
            IsTracking = true
        }, ct);
        if (order is null)
            return Result.Failure(ErrorType.NotFound, "Sipariş bulunamadı.");

        if (!CanTransition(order.Status, request.Status))
            return Result.Failure(ErrorType.Conflict, $"{order.Status} durumundaki sipariş {request.Status} durumuna geçirilemez.");

        order.Status = request.Status;
        uow.Orders.Update(order);
        await uow.SaveChangesAsync(ct);

        return Result.Success();
    }

    public async Task<Result> CancelByAdminAsync(string orderNumber, CancellationToken ct = default)
    {
        var order = await uow.Orders.GetAsync(new QueryOptions<Order>
        {
            Predicate = o => o.OrderNumber == orderNumber,
            Include = q => q.Include(o => o.Items).Include(o => o.Payments),
            IsTracking = true
        },ct);
        if (order is null)
            return Result.Failure(ErrorType.NotFound, "Sipariş bulunamadı.");

        if(order.Status == OrderStatus.PendingPayment)
        {
            order.Status = OrderStatus.Cancelled;
            await uow.SaveChangesAsync(ct);
            return Result.Success();
        }
        if (order.Status == OrderStatus.Paid)
            return await RestockAndRefundAsync(order, OrderStatus.Cancelled, "Sipariş yönetici tarafından iptal edildi.", ct);


        return Result.Failure(ErrorType.Conflict, "Bu sipariş iptal edilemez.");
    }

    public async Task<Result> ReturnAsync(string orderNumber, CancellationToken ct = default)
    {
        var order = await uow.Orders.GetAsync(new QueryOptions<Order>
        {
            Predicate = o => o.OrderNumber == orderNumber,
            Include = q => q.Include(o => o.Items).Include(o => o.Payments),
            IsTracking = true
        }, ct);
        if (order is null)
            return Result.Failure(ErrorType.NotFound, "Sipariş bulunamadı.");

        if (order.Status != OrderStatus.Delivered)
            return Result.Failure(ErrorType.Conflict, "Sadece teslim edilmiş siparişler iade alınabilir.");

        return await RestockAndRefundAsync(order, OrderStatus.Returned, "Sipariş yönetici tarafından iade alındı.", ct);

    }


    private async Task<Result> RestockAndRefundAsync(Order order, OrderStatus newStatus, string reason, CancellationToken ct)
    {
        var payment = order.Payments.FirstOrDefault(p => p.Status == PaymentStatus.Completed);
        if (payment is null)
            return Result.Failure(ErrorType.Conflict, "Bu sipariş için tamamlanmış bir ödeme bulunamadı.");

        var refund = await paymentGateway.RefundAsync(payment, ct);
        if (!refund.IsSuccess)
            return Result.Failure(ErrorType.Conflict, refund.FailureReason ?? "İade başarısız oldu.");

        var productsIds = order.Items.Select(i => i.ProductId).ToList();
        var products = await uow.Products.GetListAsync(new QueryOptions<Product>
        {
            Predicate = p => productsIds.Contains(p.Id),
            IsTracking = true
        }, ct);

        var productsById = products.ToDictionary(p => p.Id);

        foreach (var item in order.Items)
        {
            if (productsById.TryGetValue(item.ProductId, out var product))
                product.Stock += item.Quantity;
        }

        payment.Status = PaymentStatus.Refunded;
        payment.FailureReason = reason;
        order.Status = newStatus;


        await uow.SaveChangesAsync(ct);

        return Result.Success();

    }
    private static bool CanTransition(OrderStatus from, OrderStatus to) => (from, to) switch
    {
        (OrderStatus.Paid, OrderStatus.Shipped) => true,
        (OrderStatus.Shipped, OrderStatus.Delivered) => true,
        _ => false
    };
    private static string GenerateOrderNumber() => $"LH-{DateTime.UtcNow:yyyyMMdd}-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}";
    private static OrderDetailResponse ToDetailResponse(Order order) => new(
    order.Id,
    order.OrderNumber,
    order.CreatedAtUtc,
    order.TotalAmount.Amount,
    order.Status,
    order.Items.Count,
    order.Address.ToString(),
    order.CustomerName,
    order.Phone,
    order.Items.Select(i => new OrderItemResponse(
        i.ProductId, i.ProductName, i.UnitPrice.Amount, i.Quantity, i.TotalAmount.Amount)).ToList());
    private static OrderSummaryResponse ToSummaryResponse(Order order) => new(
        order.Id,
        order.OrderNumber,
        order.CustomerName,
        order.CreatedAtUtc,
        order.TotalAmount.Amount,
        order.Status,
        order.Items.Count
        );
    private async Task<Result<OrderDetailResponse>> RefundCapturedPaymentAsync(Payment payment, string? providerPaymentId, string reason, CancellationToken ct)
    {
        payment.ProviderPaymentId = providerPaymentId;

        var refund = await paymentGateway.RefundAsync(payment, ct);
        if (refund.IsSuccess)
        {
            payment.Status = PaymentStatus.Refunded;
            payment.FailureReason = reason;
            await uow.SaveChangesAsync(ct);
            return Result<OrderDetailResponse>.Failure(ErrorType.Conflict, $"{reason} Ödemen iade edildi.");
        }

        payment.Status = PaymentStatus.Completed;
        payment.FailureReason = $"{reason} Otomatik iade başarısız: {refund.FailureReason}. Elle iade gerekiyor.";
        await uow.SaveChangesAsync(ct);
        return Result<OrderDetailResponse>.Failure(ErrorType.Conflict, $"{reason} Ödemen elle iade edilecek.");
    }


}
