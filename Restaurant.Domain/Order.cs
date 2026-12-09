using System.ComponentModel.DataAnnotations;
using Restaurant.Domain.Validation;

namespace Restaurant.Domain;

public class Order
{
    public Guid OrderId { get; set; }

    [Positive] public int Number { get; set; }              // человекочитаемый номер на точке (per-point последовательность, e.g. 42)
    public Guid? TableId { get; set; }                       // null для навынос / онлайн
    public short? Covers { get; set; }                       // количество гостей за столом (аналитика «чек на гостя»); SMALLINT
    public OrderSource Source { get; set; } = OrderSource.Hall;   // Hall (зал, официант) | Online (сайт)
    public OrderStatus Status { get; set; } = OrderStatus.Accepted;   // в БД стартует с Accepted
    public Guid? CreatedBy { get; set; }                     // сотрудник-официант; null для онлайн-заказов (v1: заглушка employee_id)

    [NonNegative] public decimal TotalAmount { get; set; }  // денормализованная сумма; пересчитывается по позициям
    public Guid OperationId { get; set; }                    // идемпотентный ключ от планшета (защита от дублей создания)

    public DateTime CreatedAt { get; set; }                  // UTC

    [CompareProperty(nameof(CreatedAt), Comparison.GreaterThanOrEqual)]
    public DateTime? ClosedAt { get; set; }                  // UTC; заполняется и для Closed, и для Cancelled

    [MaxLength(500)] public string? CancelReason { get; set; }   // заполняется при Cancelled

    public RestaurantTable? Table { get; set; }
    public List<OrderItem> Items { get; set; } = new();
}