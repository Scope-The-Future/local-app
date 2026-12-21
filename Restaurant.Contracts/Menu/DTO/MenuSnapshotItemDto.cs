using Restaurant.Domain;
namespace Restaurant.Contracts.Menu.DTO;

/// <summary>
/// Позиция снапшота меню для облака (MenuSnapshot.payload.items): поля каталога
/// (те же, что у DishFullDto) + точечный слой доступности, который menu-service
/// кладёт в снапшот as-is и на который ориентируется сайт/заказы:
/// is_available / local_price / stop_list / modifier_options / image_key.
/// Без них сайт видел бы весь каталог доступным по базовым ценам.
/// </summary>
public sealed record MenuSnapshotItemDto(
    Guid DishId,
    string Code,
    string Name,
    string? NameEn,
    string? Description,
    MenuItemType ItemType,
    string Category,
    Station Station,
    PublicationStatus Status,
    decimal BasePrice,
    VatRate VatRate,
    PaymentSubject PaymentSubject,
    int AgeRestriction,
    decimal? AbvPercent,
    int? CookTimeMin,
    string? ImageKey,
    IReadOnlyList<string> Allergens,
    IReadOnlyList<string> MayContain,
    IReadOnlyList<string> Additives,
    IReadOnlyList<string> Tags,
    bool ContainsGmo,
    bool IsChildrenMenu,
    bool CanDeliver,
    int Version,
    DateTime UpdatedAt,
    IReadOnlyList<Guid> ModifierGroupIds,

    // Точечный слой (menu-service: normalize_snapshot добавляет их в item как есть):
    bool IsAvailable,                       // MenuOverride == null || IsAvailable
    decimal? LocalPrice,                    // MenuOverride?.LocalPrice (null = BasePrice)
    bool StopList,                          // есть строка в StopList
    IReadOnlyList<MenuSnapshotModifierOptionDto> ModifierOptions
);

/// <summary>
/// Опция модификатора в снапшоте: menu-service нормализует option_id/price_delta,
/// остальные поля (group_id, name, adds_allergens) проходят как есть — сайт рисует
/// выбор модификаторов без отдельного запроса.
/// </summary>
public sealed record MenuSnapshotModifierOptionDto(
    Guid OptionId,
    Guid GroupId,
    string Name,
    decimal PriceDelta,
    IReadOnlyList<string> AddsAllergens
);
