using Restaurant.Contracts.Menu.DTO;
using Restaurant.Domain;
using Restaurant.Mobile.ShefApp.Models;
using System.Collections.ObjectModel;

namespace Restaurant.Mobile.ShefApp.Services;

public interface IDishEditorService
{
    // поля основной формы
    string Code { get; set; }
    string Name { get; set; }
    string? NameEn { get; set; }
    string? Description { get; set; }
    MenuItemType ItemType { get; set; }
    string Category { get; set; }
    Station Station { get; set; }
    decimal BasePrice { get; set; }
    VatRate VatRate { get; set; }
    PaymentSubject PaymentSubject { get; set; }
    int AgeRestriction { get; set; }
    decimal? AbvPercent { get; set; }
    int? CookTimeMin { get; set; }
    string AllergensText { get; set; }       // «глютен, молоко» → split по запятой
    string TagsText { get; set; }            // «острое, хит» → split
    bool ContainsGmo { get; set; }
    bool IsChildrenMenu { get; set; }
    bool CanDeliver { get; set; }

    // фото
    byte[]? ImageBytes { get; set; }
    string? ImageContentType { get; set; }

    // техкарта (RecipePage)
    ObservableCollection<DraftRecipeLine> RecipeLines { get; }

    // группы модификаторов (ModifierGroupsPage)
    ObservableCollection<ModifierGroupPick> ModifierGroups { get; }
    IReadOnlyList<Guid> SelectedModifierGroupIds { get; }

    // операции
    /// <summary>Создать блюдо (multipart). Возвращает созданный DTO или null + сообщение об ошибке.</summary>
    Task<(DishFullDto? Dish, string? Error)> CreateAsync();

    /// <summary>Сбросить черновик (после успеха или кнопкой «Очистить»).</summary>
    void Reset();

    bool IsBusy { get; }
}