using Restaurant.Contracts.Orders.DTO;
using Restaurant.Contracts.Orders.Refit;
using Restaurant.Domain;
using System;
using System.Collections.Generic;
using System.Text;

namespace Restaurant.Mobile.KitchenDisplayApp.Services;

public sealed class ApiOrdersStore : IOrdersStore
{
    private readonly IOrderApi _api;

    public ApiOrdersStore(IOrderApi api) => _api = api;

    public async Task<IReadOnlyList<OrderDto>> GetActiveOrdersAsync(CancellationToken ct)
    {
        var listResp = await _api.ListAsync(null, null, ct);
        if (!listResp.IsSuccessStatusCode || listResp.Content is null)
            return Array.Empty<OrderDto>();

        var active = listResp.Content
            .Where(s => s.Status is OrderStatus.Accepted or OrderStatus.Cooking or OrderStatus.Ready)
            .ToList();

        var orders = new List<OrderDto>(active.Count);
        foreach (var s in active)
        {
            ct.ThrowIfCancellationRequested();
            var r = await _api.GetAsync(s.OrderId, ct);
            if (r.IsSuccessStatusCode && r.Content is { } o)
                orders.Add(o);
        }
        return orders;
    }
}
