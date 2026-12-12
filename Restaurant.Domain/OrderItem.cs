using Restaurant.Domain.Validation;
using System.ComponentModel.DataAnnotations;

namespace Restaurant.Domain;

public class OrderItem
{
    public Guid OrderItemId { get; set; }
    public Guid OrderId { get; set; }
    public Guid MenuItemId { get; set; }                     // -> Dish.DishId (снапшот ссылки; Restrict)
    public short StationId { get; set; }                     // -> PreparationStation.Id (снапшот станции из меню; SMALLINT)

    public string? DishName { get; set; }
    [NonNegative] public decimal UnitPrice { get; set; }     // снапшот цены за единицу на момент заказа
    [Range(1, int.MaxValue)] public int Qty { get; set; }    // количество порций (>0); integer (не smallint)
    public int? Course { get; set; }                         // номер курса (1,2,3...); null = «подать сразу» (очередь сортируется по курсу)
    public short? Seat { get; set; }                         // номер места за столом для чек-сплита; null = к заказу в целом; SMALLINT
    [MaxLength(500)] public string? Notes { get; set; }      // «без лука» и т.п.

    public OrderItemStatus Status { get; set; } = OrderItemStatus.Accepted;   // рождается в Accepted

    public DateTime? AcceptedAt { get; set; }                // позиция -> InProgress (станция взяла в работу); SLA «сколько стояла в очереди»
    public DateTime? ReadyAt { get; set; }                   // -> Ready (сигнал «можно забирать»)
    public DateTime? ServedAt { get; set; }                  // -> Served (подача); аналитика «сколько готовое лежало»
    public DateTime? CancelledAt { get; set; }               // -> Cancelled (аудит)
    [MaxLength(500)] public string? CancelReason { get; set; }

    public DateTime CreatedAt { get; set; }                  // UTC
    public DateTime UpdatedAt { get; set; }                  // UTC
    public Guid? OperationId { get; set; }                   // идемпотентный ключ добавления позиции в отправленный заказ

    public Order Order { get; set; } = null!;
    public Dish MenuItem { get; set; } = null!;              // навигация к блюду (название, аналитика, валидация против стоп-листа)
    public PreparationStation Station { get; set; } = null!;
}
