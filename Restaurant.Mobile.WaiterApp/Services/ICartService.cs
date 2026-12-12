namespace Restaurant.Mobile.WaiterApp.Services;

public interface ICartService
{
    void Add(Guid dishId, int qty);
}