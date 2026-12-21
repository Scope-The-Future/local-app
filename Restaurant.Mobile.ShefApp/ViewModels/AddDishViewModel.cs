using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Restaurant.Domain;
using Restaurant.Mobile.ShefApp.Services;

namespace Restaurant.Mobile.ShefApp.ViewModels;

public sealed partial class AddDishViewModel : ObservableObject
{
    private readonly IDishEditorService _editor;
    private readonly IDialogService _dialogs;

    public IDishEditorService Editor => _editor;

    // Списки для Picker'ов.
    public IReadOnlyList<EnumOption<MenuItemType>> ItemTypes { get; } = EnumOptions.For<MenuItemType>();
    public IReadOnlyList<EnumOption<Station>> Stations { get; } = EnumOptions.For<Station>();
    public IReadOnlyList<EnumOption<VatRate>> VatRates { get; } = EnumOptions.For<VatRate>();
    public IReadOnlyList<EnumOption<PaymentSubject>> PaymentSubjects { get; } = EnumOptions.For<PaymentSubject>();

    // Выбранные элементы Picker'ов (двусторонняя привязка).
    [ObservableProperty] public partial EnumOption<MenuItemType>? SelectedItemType { get; set; }
    [ObservableProperty] public partial EnumOption<Station>? SelectedStation { get; set; }
    [ObservableProperty] public partial EnumOption<VatRate>? SelectedVatRate { get; set; }
    [ObservableProperty] public partial EnumOption<PaymentSubject>? SelectedPaymentSubject { get; set; }

    // Текстовые поля формы — прокси к черновику (двусторонняя привязка через VM).
    public string Code { get => _editor.Code; set => SetProperty(_editor.Code, value, v => _editor.Code = v); }
    public string Name { get => _editor.Name; set => SetProperty(_editor.Name, value, v => _editor.Name = v); }
    public string? NameEn { get => _editor.NameEn; set => SetProperty(_editor.NameEn, value, v => _editor.NameEn = v); }
    public string? Description { get => _editor.Description; set => SetProperty(_editor.Description, value, v => _editor.Description = v); }
    public string Category { get => _editor.Category; set => SetProperty(_editor.Category, value, v => _editor.Category = v); }
    public string PriceText { get => _editor.BasePrice.ToString("0"); set => ParsePrice(value); }
    public string AgeText { get => _editor.AgeRestriction.ToString(); set => ParseAge(value); }
    public string? AbvText { get => _editor.AbvPercent?.ToString("0.0"); set => ParseAbv(value); }
    public string? CookText { get => _editor.CookTimeMin?.ToString(); set => ParseCook(value); }
    public string AllergensText { get => _editor.AllergensText; set => SetProperty(_editor.AllergensText, value, v => _editor.AllergensText = v); }
    public string TagsText { get => _editor.TagsText; set => SetProperty(_editor.TagsText, value, v => _editor.TagsText = v); }
    public bool ContainsGmo { get => _editor.ContainsGmo; set => SetProperty(_editor.ContainsGmo, value, v => _editor.ContainsGmo = v); }
    public bool IsChildrenMenu { get => _editor.IsChildrenMenu; set => SetProperty(_editor.IsChildrenMenu, value, v => _editor.IsChildrenMenu = v); }
    public bool CanDeliver { get => _editor.CanDeliver; set => SetProperty(_editor.CanDeliver, value, v => _editor.CanDeliver = v); }

    /// <summary>Есть ли фото (для видимости превью / кнопки «Убрать»).</summary>
    public bool HasImage => _editor.ImageBytes is { Length: > 0 };

    /// <summary>Превью фото как ImageSource (для отображения).</summary>
    public ImageSource? ImagePreview => _editor.ImageBytes is { Length: > 0 } b
        ? ImageSource.FromStream(() => new MemoryStream(b))
        : null;

    /// <summary>Сводка техкарты: «3 ингредиента» / «нет».</summary>
    public string RecipeSummary => _editor.RecipeLines.Count == 0
        ? "нет"
        : $"{_editor.RecipeLines.Count} ингр.";

    /// <summary>Сводка групп модификаторов: «2 группы» / «нет».</summary>
    public string ModifiersSummary => _editor.SelectedModifierGroupIds.Count == 0
        ? "нет"
        : $"{_editor.SelectedModifierGroupIds.Count} групп";

    public AddDishViewModel(IDishEditorService editor, IDialogService dialogs)
    {
        _editor = editor;
        _dialogs = dialogs;

        // Синхронизируем Picker'ы с черновиком.
        SelectedItemType = ItemTypes.FirstOrDefault(o => o.Value == _editor.ItemType) ?? ItemTypes[0];
        SelectedStation = Stations.FirstOrDefault(o => o.Value == _editor.Station) ?? Stations[0];
        SelectedVatRate = VatRates.FirstOrDefault(o => o.Value == _editor.VatRate) ?? VatRates[0];
        SelectedPaymentSubject = PaymentSubjects.FirstOrDefault(o => o.Value == _editor.PaymentSubject) ?? PaymentSubjects[0];
    }

    // команды навигации

    [RelayCommand]
    private Task OpenRecipeAsync() => Shell.Current.GoToAsync("recipe");

    [RelayCommand]
    private Task OpenModifiersAsync() => Shell.Current.GoToAsync("modifiergroups");

    // камера

    [RelayCommand]
    private async Task TakePhotoAsync()
    {
        try
        {
            if (!MediaPicker.IsCaptureSupported)
            {
                await _dialogs.AlertAsync("Камера", "Камера недоступна на этом устройстве.");
                return;
            }
            var photo = await MediaPicker.CapturePhotoAsync();
            if (photo is null) return;   // отмена

            using var stream = await photo.OpenReadAsync();
            using var mem = new MemoryStream();
            await stream.CopyToAsync(mem);
            _editor.ImageBytes = mem.ToArray();
            _editor.ImageContentType = "image/jpeg";
            OnPropertyChanged(nameof(HasImage));
            OnPropertyChanged(nameof(ImagePreview));
        }
        catch (Exception ex)
        {
            await _dialogs.AlertAsync("Камера", "Не удалось получить фото: " + ex.Message);
        }
    }

    [RelayCommand]
    private void RemovePhoto()
    {
        _editor.ImageBytes = null;
        _editor.ImageContentType = null;
        OnPropertyChanged(nameof(HasImage));
        OnPropertyChanged(nameof(ImagePreview));
    }

    // сброс / сохранение

    [RelayCommand]
    private async Task ClearAsync()
    {
        var ok = await _dialogs.ConfirmAsync("Очистить", "Сбросить все поля формы?", "Очистить", "Отмена");
        if (!ok) return;
        _editor.Reset();
        NotifyFormChanged();
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        // Валидация (сервер тоже проверит, но UI-фидбек быстрее).
        if (string.IsNullOrWhiteSpace(_editor.Code) || string.IsNullOrWhiteSpace(_editor.Name))
        {
            await _dialogs.AlertAsync("Проверьте форму", "Код и название обязательны.");
            return;
        }
        if (_editor.BasePrice <= 0)
        {
            await _dialogs.AlertAsync("Проверьте форму", "Цена должна быть больше нуля.");
            return;
        }

        var (dish, error) = await _editor.CreateAsync();
        if (dish is null)
        {
            await _dialogs.AlertAsync("Не сохранено", error ?? "Ошибка");
            return;
        }
        await _dialogs.AlertAsync("Готово", $"Блюдо «{dish.Name}» создано как черновик.");
        _editor.Reset();
        NotifyFormChanged();
    }

    // реакция на возврат с вложенных страниц (техкарта/модификаторы)

    /// <summary>Вызывается из OnAppearing страницы: освежить сводки техкарты/модификаторов/фото
    /// (могли измениться на вложенных страницах).</summary>
    public void OnPageAppearing()
    {
        OnPropertyChanged(nameof(RecipeSummary));
        OnPropertyChanged(nameof(ModifiersSummary));
        OnPropertyChanged(nameof(HasImage));
        OnPropertyChanged(nameof(ImagePreview));
    }

    // синхронизация Picker → черновик

    partial void OnSelectedItemTypeChanged(EnumOption<MenuItemType>? value)
        => _editor.ItemType = value?.Value ?? MenuItemType.Dish;
    partial void OnSelectedStationChanged(EnumOption<Station>? value)
        => _editor.Station = value?.Value ?? Station.Kitchen;
    partial void OnSelectedVatRateChanged(EnumOption<VatRate>? value)
        => _editor.VatRate = value?.Value ?? VatRate.None;
    partial void OnSelectedPaymentSubjectChanged(EnumOption<PaymentSubject>? value)
        => _editor.PaymentSubject = value?.Value ?? PaymentSubject.Commodity;

    // парсинг числовых полей (мягкий: пусто = 0/null, не парсится = игнор)

    private void ParsePrice(string? text)
    {
        if (decimal.TryParse((text ?? "").Trim(), out var v)) _editor.BasePrice = v;
        OnPropertyChanged(nameof(PriceText));
    }
    private void ParseAge(string? text)
    {
        if (int.TryParse((text ?? "").Trim(), out var v)) _editor.AgeRestriction = Math.Clamp(v, 0, 18);
        OnPropertyChanged(nameof(AgeText));
    }
    private void ParseAbv(string? text)
    {
        _editor.AbvPercent = decimal.TryParse((text ?? "").Trim(), out var v) ? v : null;
        OnPropertyChanged(nameof(AbvText));
    }
    private void ParseCook(string? text)
    {
        _editor.CookTimeMin = int.TryParse((text ?? "").Trim(), out var v) ? v : null;
        OnPropertyChanged(nameof(CookText));
    }

    private void NotifyFormChanged()
    {
        // Синхронизируем Picker'ы после Reset.
        SelectedItemType = ItemTypes.FirstOrDefault(o => o.Value == _editor.ItemType) ?? ItemTypes[0];
        SelectedStation = Stations.FirstOrDefault(o => o.Value == _editor.Station) ?? Stations[0];
        SelectedVatRate = VatRates.FirstOrDefault(o => o.Value == _editor.VatRate) ?? VatRates[0];
        SelectedPaymentSubject = PaymentSubjects.FirstOrDefault(o => o.Value == _editor.PaymentSubject) ?? PaymentSubjects[0];

        OnPropertyChanged(nameof(Code)); OnPropertyChanged(nameof(Name)); OnPropertyChanged(nameof(NameEn));
        OnPropertyChanged(nameof(Description)); OnPropertyChanged(nameof(Category));
        OnPropertyChanged(nameof(PriceText)); OnPropertyChanged(nameof(AgeText));
        OnPropertyChanged(nameof(AbvText)); OnPropertyChanged(nameof(CookText));
        OnPropertyChanged(nameof(AllergensText)); OnPropertyChanged(nameof(TagsText));
        OnPropertyChanged(nameof(ContainsGmo)); OnPropertyChanged(nameof(IsChildrenMenu)); OnPropertyChanged(nameof(CanDeliver));
        OnPropertyChanged(nameof(RecipeSummary)); OnPropertyChanged(nameof(ModifiersSummary));
        OnPropertyChanged(nameof(HasImage)); OnPropertyChanged(nameof(ImagePreview));
    }
}

/// <summary>Опция enum'а для Picker: значение + русская метка.</summary>
public sealed record EnumOption<T>(T Value, string Label) where T : struct, Enum
{
    public override string ToString() => Label;
}

public static class EnumOptions
{
    public static IReadOnlyList<EnumOption<T>> For<T>() where T : struct, Enum
        => Enum.GetValues<T>().Select(v => new EnumOption<T>(v, LabelFor(v))).ToList();

    private static string LabelFor<T>(T v) where T : struct, Enum => v switch
    {
        MenuItemType.Dish => "Блюдо",
        MenuItemType.Beverage => "Напиток",
        MenuItemType.Alcohol => "Алкоголь",
        Station.Kitchen => "Кухня",
        Station.Bar => "Бар",
        Station.Pastry => "Кондитерский",
        VatRate.None => "Без НДС",
        VatRate.Zero => "0%",
        VatRate.Five => "5%",
        VatRate.Seven => "7%",
        VatRate.Ten => "10%",
        VatRate.TwentyTwo => "22%",
        PaymentSubject.Commodity => "Товар",
        PaymentSubject.ExciseCommodity => "Подакцизный",
        _ => v.ToString(),
    };
}