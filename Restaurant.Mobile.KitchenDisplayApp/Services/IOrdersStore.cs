using Restaurant.Contracts.Orders.DTO;

namespace Restaurant.Mobile.KitchenDisplayApp.Services;

public interface IOrdersStore
{
    Task<IReadOnlyList<OrderDto>> GetActiveOrdersAsync(CancellationToken ct);
}
