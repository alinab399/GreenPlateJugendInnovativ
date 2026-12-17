using System.Globalization;

namespace GreenPlate;

// Dashboard für Kantinen-Mitarbeiter/innen (nur Rolle "canteen").
// Drei Bereiche:
//   1. Bestellübersicht     – aktive Bestellungen nach Tag und Gericht (GET /canteen/orders)
//   2. Speiseplan verwalten – Gerichte anlegen, bearbeiten, löschen
//   3. Einstellungen        – Bestellfrist (Datum + Uhrzeit) für die Woche
//
// Das Backend speichert die Bestellfrist pro Gericht. "Die" Bestellfrist einer Woche
// wird deshalb auf alle Gerichte dieser Woche geschrieben (PATCH .../deadline).
public partial class CanteenDashboardPage : ContentPage
{
    // 0 = nächste Woche (die Woche, für die bestellt wird), -1 = aktuelle Woche, ...
    private int _weekOffset;
    private List<Meal> _meals = [];
    private List<MealOrderSummary> _summary = [];
    private readonly Dictionary<int, CheckBox> _allergenBoxes = [];

    // Frist für Wochen, in denen es noch keine Gerichte gibt (gilt für neue Gerichte)
    private readonly Dictionary<int, DateTime> _pendingDeadlines = [];

    // Gericht, das gerade bearbeitet wird (null = neues Gericht anlegen)
    private Meal? _editing;

    public CanteenDashboardPage()
    {
        InitializeComponent();
        ShowTab(OrdersSection);
        FillWeekdayPicker();
        ResetForm();
    }

    private IReadOnlyList<DateOnly> WeekDays =>
        OrderService.GetOrderableDays().Select(d => d.AddDays(7 * _weekOffset)).ToList();

    // ---------- Laden ----------

    protected override async void OnAppearing()
    {
        base.OnAppearing();

        // Nur für Accounts mit Kantinen-Rechten – Rolle beim Backend prüfen (GET /me)
        if (!ApiClient.IsLoggedIn && !await ApiClient.RestoreSessionAsync())
        {
            await GoToLoginAsync("Please log in first");
            return;
        }

        try
        {
            var user = await ApiClient.GetMeAsync();
            if (user is null)
            {
                await GoToLoginAsync("Your session has expired. Please log in again.");
                return;
            }

            if (user.Role != "canteen")
            {
                await DisplayAlertAsync("Kein Zugriff", "Das Dashboard ist nur für die Kantine.", "Ok");
                await Shell.Current.GoToAsync("..");
                return;
            }

            UserLabel.Text = $"Angemeldet als {user.Email}";

            if (_allergenBoxes.Count == 0)
                BuildAllergenBoxes(await CanteenService.GetAllergensAsync());
        }
        catch (SessionExpiredException ex)
        {
            await GoToLoginAsync(ex.Message);
            return;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            UserLabel.Text = $"Server could not be reached ({ApiClient.BackendUrl})";
            return;
        }

        OrderService.OrdersChanged -= OnOrdersChanged; // nie doppelt anmelden
        OrderService.OrdersChanged += OnOrdersChanged;

        await LoadAsync();
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        OrderService.OrdersChanged -= OnOrdersChanged;
    }

    private void OnOrdersChanged(object? sender, EventArgs e) =>
        MainThread.BeginInvokeOnMainThread(async () => await LoadAsync());

    // Speiseplan und Bestellzahlen der gewählten Woche laden
    private async Task LoadAsync()
    {
        var days = WeekDays;
        string name = _weekOffset switch { 0 => "Nächste Woche", -1 => "Diese Woche", _ => "Woche" };
        WeekLabel.Text = $"{name}: {days[0]:dd.MM.} – {days[^1]:dd.MM.yyyy}";

        LoadingIndicator.IsRunning = true;
        RefreshButton.IsEnabled = false;
        try
        {
            _meals = await OrderService.GetMenuAsync(days[0], days[^1]);
            _summary = await OrderService.GetOrderSummaryAsync(days[0], days[^1]);
            SummaryEmptyLabel.Text = MealEmptyLabel.Text = "Keine Gerichte in dieser Woche.";
        }
        catch (SessionExpiredException ex)
        {
            await GoToLoginAsync(ex.Message);
            return;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            _meals = [];
            _summary = [];
            SummaryEmptyLabel.Text = MealEmptyLabel.Text = $"Daten konnten nicht geladen werden ({ex.Message}).";
        }
        finally
        {
            LoadingIndicator.IsRunning = false;
            RefreshButton.IsEnabled = true;
        }

        ShowOrders();
        ShowMeals();
        ShowDeadline();
    }

    // ---------- 1. Bestellübersicht ----------

    // "ordered" vom Backend zählt nur aktive Bestellungen – stornierte sind nicht enthalten.
    private void ShowOrders()
    {
        SummaryTable.ItemsSource = _summary
            .GroupBy(s => s.Date)
            .OrderBy(g => g.Key)
            .Select(g => new DayOrderGroup(g.Key, g.OrderByDescending(s => s.Ordered).ThenBy(s => s.MealName)))
            .ToList();

        OrdersTotalLabel.Text = $"{_summary.Sum(s => s.Ordered)} aktive Bestellungen in dieser Woche " +
                                $"(ohne Stornierungen) · Stand {DateTime.Now:HH:mm:ss}";
    }

    private async void OnRefreshClicked(object? sender, EventArgs e) => await LoadAsync();

    // ---------- 2. Speiseplan verwalten ----------

    private void ShowMeals()
    {
        MealTable.ItemsSource = _meals
            .Select(m => new CanteenMealRow(m, _summary.FirstOrDefault(s => s.MealId == m.Id)))
            .ToList();
    }

    private void FillWeekdayPicker()
    {
        int index = WeekdayPicker.SelectedIndex;
        WeekdayPicker.Items.Clear();
        foreach (var day in WeekDays)
            WeekdayPicker.Items.Add(day.ToString("dddd, dd.MM.yyyy"));
        WeekdayPicker.SelectedIndex = Math.Max(index, 0);
    }

    private void BuildAllergenBoxes(List<Allergen> allergens)
    {
        AllergenBoxes.Children.Clear();
        _allergenBoxes.Clear();

        if (allergens.Count == 0)
        {
            AllergenBoxes.Children.Add(new Label
            {
                Text = "Keine Allergene vorhanden – bitte das Backend neu starten.",
                TextColor = Colors.Gray,
                FontSize = 14,
            });
            return;
        }

        foreach (var allergen in allergens)
        {
            var box = new CheckBox { Color = Color.FromArgb("#4CAF50") };
            _allergenBoxes[allergen.Id] = box;

            var label = new Label { Text = allergen.Title, FontSize = 14, LineBreakMode = LineBreakMode.WordWrap };
            // Klick auf den Text schaltet die Checkbox ebenfalls um
            var tap = new TapGestureRecognizer();
            tap.Tapped += (_, _) => box.IsChecked = !box.IsChecked;
            label.GestureRecognizers.Add(tap);

            var item = new HorizontalStackLayout
            {
                WidthRequest = 250,
                Margin = new Thickness(0, 0, 8, 2),
                Children = { box, label },
            };
            ToolTipProperties.SetText(item, allergen.Description ?? allergen.Name);
            AllergenBoxes.Children.Add(item);
        }
    }

    private void OnEditMealClicked(object? sender, EventArgs e)
    {
        if (sender is not Button { BindingContext: CanteenMealRow row })
            return;

        // Backend lässt Gerichte mit aktiven Bestellungen nicht verändern (409)
        if (row.Ordered > 0)
        {
            ShowInfo($"„{row.Meal.Name}“ wurde bereits {row.Ordered}× bestellt und kann nicht mehr " +
                     "bearbeitet werden.", success: false);
            return;
        }
        if (row.Meal.IsDeadlinePassed)
        {
            ShowInfo($"Die Bestellfrist für „{row.Meal.Name}“ ist abgelaufen – das Gericht kann nicht mehr " +
                     "bearbeitet werden.", success: false);
            return;
        }

        _editing = row.Meal;

        FormTitle.Text = $"Gericht bearbeiten: {row.Meal.Name}";
        NameEntry.Text = row.Meal.Name;
        DescriptionEntry.Text = row.Meal.Description;
        PriceEntry.Text = row.Meal.Price?.ToString("0.00", CultureInfo.GetCultureInfo("de-AT"));
        WeekdayPicker.SelectedIndex = Math.Max(WeekDays.ToList().IndexOf(row.Meal.Date), 0);

        var selected = row.Meal.Allergens.Select(a => a.Id).ToHashSet();
        foreach (var (id, box) in _allergenBoxes)
            box.IsChecked = selected.Contains(id);

        SaveMealButton.Text = "Änderungen speichern";
        CancelEditButton.IsVisible = true;
        InfoBanner.IsVisible = false;
        NameEntry.Focus();
    }

    private void OnCancelEditClicked(object? sender, EventArgs e) => ResetForm();

    private void ResetForm()
    {
        _editing = null;
        FormTitle.Text = "Neues Gericht";
        NameEntry.Text = DescriptionEntry.Text = PriceEntry.Text = string.Empty;
        foreach (var box in _allergenBoxes.Values)
            box.IsChecked = false;
        SaveMealButton.Text = "Gericht anlegen";
        CancelEditButton.IsVisible = false;
    }

    // POST /canteen/meals bzw. PUT /canteen/meals/{id}
    private async void OnSaveMealClicked(object? sender, EventArgs e)
    {
        string name = NameEntry.Text?.Trim() ?? "";
        if (string.IsNullOrEmpty(name))
        {
            ShowInfo("Bitte einen Namen für das Gericht eingeben.", success: false);
            return;
        }

        if (WeekdayPicker.SelectedIndex < 0)
        {
            ShowInfo("Bitte einen Wochentag auswählen.", success: false);
            return;
        }
        var mealDate = WeekDays[WeekdayPicker.SelectedIndex];

        decimal? price = null;
        if (!string.IsNullOrWhiteSpace(PriceEntry.Text))
        {
            if (!decimal.TryParse(PriceEntry.Text.Trim().Replace(',', '.'), NumberStyles.Number,
                    CultureInfo.InvariantCulture, out var parsed) || parsed < 0 || parsed > 1000)
            {
                ShowInfo("Bitte einen gültigen Preis eingeben (z.B. 4,50).", success: false);
                return;
            }
            price = Math.Round(parsed, 2);
        }

        // Bearbeiten: Frist des Gerichts bleibt. Neu: Bestellfrist der Woche (siehe Einstellungen).
        DateTime? deadline = _editing?.OrderDeadline ?? WeekDeadlineForNewMeals();
        if (deadline is null)
        {
            ShowInfo("Für diese Woche ist noch keine Bestellfrist festgelegt. " +
                     "Bitte zuerst unter „Einstellungen“ eine Frist speichern.", success: false);
            return;
        }
        if (deadline <= DateTime.Now)
        {
            ShowInfo($"Die Bestellfrist ({deadline:dd.MM.yyyy HH:mm}) ist bereits abgelaufen. " +
                     "Bitte unter „Einstellungen“ eine neue Frist festlegen.", success: false);
            return;
        }
        if (DateOnly.FromDateTime(deadline.Value) > mealDate)
        {
            ShowInfo($"Die Bestellfrist ({deadline:dd.MM.yyyy HH:mm}) liegt nach {mealDate:dddd, dd.MM.} – " +
                     "bitte einen späteren Tag wählen oder die Frist anpassen.", success: false);
            return;
        }

        var input = new MealInput
        {
            Name = name,
            Description = string.IsNullOrWhiteSpace(DescriptionEntry.Text) ? null : DescriptionEntry.Text.Trim(),
            Date = mealDate,
            OrderDeadline = CanteenService.ToLocal(deadline.Value),
            Price = price,
            AllergenIds = _allergenBoxes.Where(kv => kv.Value.IsChecked).Select(kv => kv.Key).ToList(),
        };

        SaveMealButton.IsEnabled = false;
        try
        {
            bool isNew = _editing is null;
            var result = isNew
                ? await CanteenService.CreateMealAsync(input)
                : await CanteenService.UpdateMealAsync(_editing!.Id, input);

            if (!result.Success)
            {
                ShowInfo(result.Error ?? "Speichern fehlgeschlagen.", success: false);
                return;
            }

            ShowInfo(isNew ? $"✔ „{name}“ für {mealDate:dddd, dd.MM.yyyy} angelegt."
                           : $"✔ „{name}“ gespeichert.", success: true);
            ResetForm();
            await LoadAsync();
        }
        catch (SessionExpiredException ex)
        {
            await GoToLoginAsync(ex.Message);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            ShowInfo($"Speichern fehlgeschlagen: {ex.Message}", success: false);
        }
        finally
        {
            SaveMealButton.IsEnabled = true;
        }
    }

    // DELETE /canteen/meals/{id}
    private async void OnDeleteMealClicked(object? sender, EventArgs e)
    {
        if (sender is not Button { BindingContext: CanteenMealRow row })
            return;

        bool confirm = await DisplayAlertAsync("Gericht löschen",
            $"„{row.Meal.Name}“ ({row.DateText}) wirklich löschen?", "Löschen", "Abbrechen");
        if (!confirm)
            return;

        try
        {
            var result = await CanteenService.DeleteMealAsync(row.Meal.Id);
            if (!result.Success)
            {
                ShowInfo(result.Error ?? "Löschen fehlgeschlagen.", success: false);
                return;
            }

            if (_editing?.Id == row.Meal.Id)
                ResetForm();

            ShowInfo($"✔ „{row.Meal.Name}“ gelöscht.", success: true);
            await LoadAsync();
        }
        catch (SessionExpiredException ex)
        {
            await GoToLoginAsync(ex.Message);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            ShowInfo($"Löschen fehlgeschlagen: {ex.Message}", success: false);
        }
    }

    // ---------- 3. Einstellungen: Bestellfrist ----------

    // Frist, die für neue Gerichte der Woche verwendet wird:
    // früheste Frist der vorhandenen Gerichte, sonst die gespeicherte Frist für die leere Woche.
    private DateTime? WeekDeadlineForNewMeals() =>
        _meals.Count > 0 ? _meals.Min(m => m.OrderDeadline)
        : _pendingDeadlines.TryGetValue(_weekOffset, out var pending) ? pending
        : null;

    // Aktuell eingestellte Frist anzeigen und Felder in den Einstellungen damit vorbelegen
    private void ShowDeadline()
    {
        var deadlines = _meals.Select(m => m.OrderDeadline).Distinct().OrderBy(d => d).ToList();
        DateTime? current = WeekDeadlineForNewMeals();

        if (deadlines.Count > 1)
        {
            CurrentDeadlineLabel.Text =
                $"Bestellfrist: je nach Tag unterschiedlich ({deadlines[0]:ddd dd.MM. HH:mm} – " +
                $"{deadlines[^1]:ddd dd.MM. HH:mm} Uhr). Unter „Einstellungen“ kann eine Frist für die " +
                "ganze Woche gespeichert werden.";
        }
        else if (current is { } d)
        {
            CurrentDeadlineLabel.Text =
                $"Aktuelle Bestellfrist: {d:dddd, dd.MM.yyyy} um {d:HH:mm} Uhr" +
                (d <= DateTime.Now ? " – abgelaufen" : "") +
                (_meals.Count == 0 ? " (gilt für neu angelegte Gerichte)" : "");
        }
        else
        {
            CurrentDeadlineLabel.Text = "Für diese Woche ist noch keine Bestellfrist festgelegt.";
        }

        CurrentDeadlineLabel.TextColor = current is { } c && c > DateTime.Now ? Colors.White : Color.FromArgb("#FFC107");

        // Vorbelegung: aktuelle Frist, sonst Freitag vor der Woche um 12:00
        var value = current ?? WeekDays[0].AddDays(-3).ToDateTime(new TimeOnly(12, 0));
        DeadlineDatePicker.Date = value.Date;
        DeadlineTimePicker.Time = value.TimeOfDay;
    }

    // Bestellfrist für alle Gerichte der Woche speichern (PATCH /canteen/meals/{id}/deadline)
    private async void OnSaveDeadlineClicked(object? sender, EventArgs e)
    {
        var deadline = CanteenService.ToLocal(
            (DeadlineDatePicker.Date ?? DateTime.Today).Date + (DeadlineTimePicker.Time ?? TimeSpan.Zero));

        if (deadline <= DateTime.Now)
        {
            ShowInfo("Die Bestellfrist muss in der Zukunft liegen.", success: false);
            return;
        }
        if (_meals.Count > 0 && DateOnly.FromDateTime(deadline) > _meals.Min(m => m.Date))
        {
            ShowInfo($"Die Bestellfrist darf nicht nach dem ersten Essenstag der Woche " +
                     $"({_meals.Min(m => m.Date):dddd, dd.MM.}) liegen.", success: false);
            return;
        }

        // Noch keine Gerichte: Frist merken, sie wird für neue Gerichte dieser Woche verwendet
        if (_meals.Count == 0)
        {
            _pendingDeadlines[_weekOffset] = deadline;
            ShowInfo($"✔ Bestellfrist {deadline:dd.MM.yyyy HH:mm} gespeichert – sie gilt für alle Gerichte, " +
                     "die für diese Woche angelegt werden.", success: true);
            ShowDeadline();
            return;
        }

        SaveDeadlineButton.IsEnabled = false;
        var errors = new List<string>();
        try
        {
            foreach (var meal in _meals)
            {
                var result = await CanteenService.UpdateDeadlineAsync(meal.Id, deadline);
                if (!result.Success)
                    errors.Add($"{meal.Date:ddd dd.MM.} {meal.Name}: {result.Error}");
            }
        }
        catch (SessionExpiredException ex)
        {
            await GoToLoginAsync(ex.Message);
            return;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            errors.Add(ex.Message);
        }
        finally
        {
            SaveDeadlineButton.IsEnabled = true;
        }

        if (errors.Count == 0)
            ShowInfo($"✔ Bestellfrist auf {deadline:dddd, dd.MM.yyyy} um {deadline:HH:mm} Uhr gesetzt " +
                     $"({_meals.Count} Gerichte).", success: true);
        else
            ShowInfo("Bestellfrist konnte nicht für alle Gerichte gespeichert werden:\n" +
                     string.Join("\n", errors), success: false);

        await LoadAsync();
    }

    // ---------- Navigation ----------

    private void OnOrdersTabClicked(object? sender, EventArgs e) => ShowTab(OrdersSection);
    private void OnMenuTabClicked(object? sender, EventArgs e) => ShowTab(MenuSection);
    private void OnSettingsTabClicked(object? sender, EventArgs e) => ShowTab(SettingsSection);

    private void ShowTab(VisualElement section)
    {
        (VisualElement Section, Button Tab)[] tabs =
        [
            (OrdersSection, OrdersTabButton),
            (MenuSection, MenuTabButton),
            (SettingsSection, SettingsTabButton),
        ];

        // Aktiver Tab grün, die anderen dunkelgrau – Schrift immer weiß, damit sie lesbar bleibt
        foreach (var (s, tab) in tabs)
        {
            s.IsVisible = s == section;
            tab.BackgroundColor = Color.FromArgb(s == section ? "#2E7D32" : "#3A3A3A");
            tab.TextColor = s == section ? Colors.White : Color.FromArgb("#DDDDDD");
            tab.FontAttributes = s == section ? FontAttributes.Bold : FontAttributes.None;
        }
        InfoBanner.IsVisible = false;
    }

    private async void OnPrevWeekClicked(object? sender, EventArgs e) => await ChangeWeekAsync(-1);
    private async void OnNextWeekClicked(object? sender, EventArgs e) => await ChangeWeekAsync(+1);

    private async Task ChangeWeekAsync(int delta)
    {
        _weekOffset += delta;
        InfoBanner.IsVisible = false;
        ResetForm();
        FillWeekdayPicker();
        await LoadAsync();
    }

    private void ShowInfo(string text, bool success)
    {
        InfoLabel.Text = text;
        InfoBanner.BackgroundColor = success ? Color.FromArgb("#2E7D32") : Color.FromArgb("#8D6E00");
        InfoBanner.IsVisible = true;
    }

    private async void OnLogoutClicked(object? sender, EventArgs e)
    {
        LogoutButton.IsEnabled = false;
        await ApiClient.LogoutAsync();
        LogoutButton.IsEnabled = true;
        await Shell.Current.GoToAsync("//MainPage");
    }

    private async Task GoToLoginAsync(string message)
    {
        await DisplayAlertAsync("Login", message, "Ok");
        await Shell.Current.GoToAsync("//MainPage");
    }
}

// Bestellübersicht: alle Gerichte eines Tages mit Gesamtzahl der aktiven Bestellungen
public sealed class DayOrderGroup(DateOnly date, IEnumerable<MealOrderSummary> meals)
    : List<MealOrderSummary>(meals)
{
    public DateOnly Date { get; } = date;
    public int Total => this.Sum(m => m.Ordered);
    public string DayText => Date.ToString("dddd, dd.MM.yyyy");
    public string TotalText => $"gesamt {Total}";
}

// Eine Zeile der Speiseplan-Verwaltung
public sealed class CanteenMealRow(Meal meal, MealOrderSummary? summary)
{
    public Meal Meal { get; } = meal;
    public int Ordered { get; } = summary?.Ordered ?? 0;
    public string DateText => Meal.Date.ToString("ddd, dd.MM.yyyy");
}
