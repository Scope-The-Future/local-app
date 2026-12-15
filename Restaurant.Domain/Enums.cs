namespace Restaurant.Domain;

public enum Comparison { LessThanOrEqual, GreaterThanOrEqual }


[AttributeUsage(AttributeTargets.Field)]
public sealed class DbCodeAttribute : Attribute
{
    public string Code { get; }
    public DbCodeAttribute(string code) => Code = code;
}

// Статус публикации меню/блюда.
public enum PublicationStatus
{
    [DbCode("draft")] Draft,
    [DbCode("approved")] Approved,
    [DbCode("archived")] Archived,
}

// Тип ингредиента.
public enum IngredientKind
{
    [DbCode("raw")] Raw,
    [DbCode("semi_finished")] SemiFinished,
}

// Единица измерения массы/объёма.
public enum Unit
{
    [DbCode("g")] Gram,
    [DbCode("ml")] Milliliter,
}

// Тип позиции меню.
public enum MenuItemType
{
    [DbCode("dish")] Dish,
    [DbCode("beverage")] Beverage,
    [DbCode("alcohol")] Alcohol,
}

// Цех приготовления.
public enum Station
{
    [DbCode("kitchen")] Kitchen,
    [DbCode("bar")] Bar,
    [DbCode("pastry")] Pastry,
}

// Ставка НДС. Коды — строки, чтобы совпадать со справочником.
public enum VatRate
{
    [DbCode("none")] None,
    [DbCode("0")] Zero,
    [DbCode("5")] Five,
    [DbCode("7")] Seven,
    [DbCode("10")] Ten,
    [DbCode("22")] TwentyTwo,
}

// Предмет расчёта (для маркировки алкоголя / ЕГАИС-подобных интеграций).
public enum PaymentSubject
{
    [DbCode("commodity")] Commodity,
    [DbCode("excise_commodity")] ExciseCommodity,
}

public enum OrderType
{
    [DbCode("dine_in")] DineIn,
    [DbCode("takeaway")] Takeaway,
    [DbCode("delivery")] Delivery,
}

// Статус заказа в очереди: New -> Accepted -> Cooking -> Ready -> Served -> Paid (или Cancelled)
public enum OrderStatus
{
    [DbCode("new")] New,
    [DbCode("accepted")] Accepted,
    [DbCode("cooking")] Cooking,
    [DbCode("ready")] Ready,
    [DbCode("served")] Served,
    [DbCode("paid")] Paid,
    [DbCode("cancelled")] Cancelled,
}

public enum OrderItemStatus
{
    [DbCode("accepted")] Accepted,
    [DbCode("in_progress")] InProgress,
    [DbCode("ready")] Ready,
    [DbCode("served")] Served,
    [DbCode("cancelled")] Cancelled,
}


public enum OrderSource
{
    [DbCode("hall")] Hall,
    [DbCode("online")] Online,
}

public enum OutboxStatus
{
    Pending = 0,
    Sent = 1,
    Failed = 2
}

public enum ReservationStatus
{
    /// <summary>Бронь подтверждена, стол занят на окно [StartsAt, EndsAt).</summary>
    Confirmed = 0,

    /// <summary>Гости сели (стол физически занят сейчас). Переход из Confirmed.</summary>
    Seated = 1,

    /// <summary>Визит завершён, стол свободен. Переход из Seated.</summary>
    Completed = 2,

    /// <summary>Гости не пришли, стол свободен. Переход из Confirmed.</summary>
    NoShow = 3,

    /// <summary>Бронь отменена (до прихода гостей), стол свободен. Через POST .../cancel.</summary>
    Cancelled = 4,
}

public enum TableOccupancy
{
    Free = 0,
    Reserved = 1,
    Seated = 2,
}