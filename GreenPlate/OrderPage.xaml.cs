namespace GreenPlate;

// Startseite für Schüler/innen: Speiseplan der nächsten Woche als Tabelle + Bestellen.
public partial class OrderPage : ContentPage
{
    private readonly IReadOnlyList<DateOnly> _days;
    private List<Meal> _weekMeals = [];
    private List<Order> _myOrders = [];

    public OrderPage()
    {
        InitializeComponent();

        _days = OrderService.GetOrderableDays();
        foreach (var day in _days)
            DayPicker.Items.Add(day.ToString("dddd, dd.MM.yyyy"));

        WeekLabel.Text = $"Bestellungen sind für die nächste Woche möglich " +
                         $"({_days[0]:dd.MM.} – {_days[^1]:dd.MM.yyyy}).";
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();

        if (!ApiClient.IsLoggedIn && !await ApiClient.RestoreSessionAsync())
        {
            await GoToLoginAsync("Please log in first");
            return;
        }

        try
        {
            // Rolle immer beim Backend prüfen (GET /me) statt einen gespeicherten Benutzer zu verwenden
            var user = await ApiClient.GetMeAsync();
            if (user is null)
            {
                await GoToLoginAsync("Your session has expired. Please log in again.");
                return;
            }

            if (user.Role != "student")
            {
                await DisplayAlertAsync("Kein Zugriff", "Nur Schüler/innen können Gerichte bestellen.", "Ok");
                await Shell.Current.GoToAsync("..");
                return;
            }

            UserLabel.Text = $"Angemeldet als {user.Email}";
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            UserLabel.Text = $"Server could not be reached ({ApiClient.BackendUrl})";
            return;
        }

        await LoadAsync();

        if (DayPicker.SelectedIndex < 0)
            DayPicker.SelectedIndex = 0; // löst OnDayChanged aus
    }

    private DateOnly? SelectedDay =>
        DayPicker.SelectedIndex >= 0 ? _days[DayPicker.SelectedIndex] : null;

    private void OnDayChanged(object? sender, EventArgs e)
    {
        InfoBanner.IsVisible = false;
        ShowTables();
    }

    // Speiseplan der Woche und eigene Bestellungen vom Backend laden
    private async Task LoadAsync()
    {
        LoadingIndicator.IsRunning = true;
        try
        {
            _weekMeals = await OrderService.GetMenuAsync(_days[0], _days[^1]);
            _myOrders = await OrderService.GetMyOrdersAsync();
            MealEmptyLabel.Text = "Für diesen Tag gibt es keine Gerichte.";
        }
        catch (SessionExpiredException ex)
        {
            await GoToLoginAsync(ex.Message);
            return;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            _weekMeals = [];
            MealEmptyLabel.Text = $"Speiseplan konnte nicht geladen werden ({ex.Message}).";
        }
        finally
        {
            LoadingIndicator.IsRunning = false;
        }

        ShowTables();
    }

    // Tabellen für den gewählten Tag befüllen
    private void ShowTables()
    {
        MyOrdersTable.ItemsSource = _myOrders;

        if (SelectedDay is not { } day)
            return;

        var orderForDay = _myOrders.FirstOrDefault(o => o.IsActive && o.Meal?.Date == day);

        MealTable.ItemsSource = _weekMeals
            .Where(m => m.Date == day)
            .Select(m => new MealRow(m, orderForDay))
            .ToList();

        // Hinweis, wenn für diesen Tag schon bestellt wurde (Doppelbestellung verhindern)
        if (orderForDay is not null && !InfoBanner.IsVisible)
            ShowInfo($"Du hast für diesen Tag bereits „{orderForDay.MealName}“ bestellt.", success: false);
    }

    private async void OnOrderClicked(object? sender, EventArgs e)
    {
        if (sender is not Button { BindingContext: MealRow row } button)
            return;

        bool confirm = await DisplayAlertAsync(
            "Bestellung bestätigen",
            $"Möchtest du „{row.Meal.Name}“ für {row.Meal.Date:dddd, dd.MM.yyyy} verbindlich bestellen?",
            "Verbindlich bestellen", "Abbrechen");
        if (!confirm)
            return;

        button.IsEnabled = false;
        InfoBanner.IsVisible = false;

        try
        {
            var result = await OrderService.PlaceOrderAsync(row.Meal);

            if (result.Success && result.Order is { } order)
                ShowInfo($"✔ Bestellung eingegangen: „{order.MealName}“ für {order.MealDateText} " +
                         $"(bestellt am {order.OrderedAtText}). Die Küche wurde informiert.", success: true);
            else
                ShowInfo(result.Error ?? "Bestellung fehlgeschlagen.", success: false);
        }
        catch (SessionExpiredException ex)
        {
            await GoToLoginAsync(ex.Message);
            return;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            ShowInfo($"Bestellung fehlgeschlagen: {ex.Message}", success: false);
        }

        await LoadAsync();
    }

    // Bestellung stornieren (PATCH /orders/{id}/cancel)
    private async void OnCancelOrderClicked(object? sender, EventArgs e)
    {
        if (sender is not Button { BindingContext: Order order } button)
            return;

        bool confirm = await DisplayAlertAsync(
            "Bestellung stornieren",
            $"Möchtest du „{order.MealName}“ für {order.MealDateText} wirklich stornieren?",
            "Stornieren", "Abbrechen");
        if (!confirm)
            return;

        button.IsEnabled = false;
        InfoBanner.IsVisible = false;

        try
        {
            var result = await OrderService.CancelOrderAsync(order);

            if (result.Success)
                ShowInfo($"✔ „{order.MealName}“ für {order.MealDateText} wurde storniert. " +
                         "Die Küche plant dieses Essen nicht mehr ein.", success: true);
            else
                ShowInfo(result.Error ?? "Stornierung fehlgeschlagen.", success: false);
        }
        catch (SessionExpiredException ex)
        {
            await GoToLoginAsync(ex.Message);
            return;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            ShowInfo($"Stornierung fehlgeschlagen: {ex.Message}", success: false);
        }

        // Status in der Übersicht aktualisieren ("Storniert")
        await LoadAsync();
    }

    // Allergen-Info ein-/ausklappen (Liste wird beim ersten Öffnen geladen)
    private async void OnAllergenInfoClicked(object? sender, EventArgs e)
    {
        bool show = !AllergenInfoSection.IsVisible;
        AllergenInfoSection.IsVisible = show;
        AllergenInfoButton.Text = show ? "ⓘ Allergen-Info ausblenden" : "ⓘ Allergen-Info anzeigen";

        if (!show || AllergenTable.ItemsSource is List<Allergen> { Count: > 0 })
            return;

        try
        {
            AllergenTable.ItemsSource = await OrderService.GetAllergensAsync();
        }
        catch (SessionExpiredException ex)
        {
            await GoToLoginAsync(ex.Message);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            AllergenEmptyLabel.Text = $"Allergene konnten nicht geladen werden ({ex.Message}).";
        }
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

// Eine Zeile der Speiseplan-Tabelle
public sealed class MealRow
{
    public MealRow(Meal meal, Order? orderForDay)
    {
        Meal = meal;
        bool orderedThis = orderForDay?.MealId == meal.Id;

        CanOrder = orderForDay is null && !meal.IsDeadlinePassed;
        ActionText = orderedThis ? "✔ Bestellt"
            : orderForDay is not null ? "—"
            : meal.IsDeadlinePassed ? "Frist abgelaufen"
            : "Bestellen";
    }

    public Meal Meal { get; }
    public bool CanOrder { get; }
    public string ActionText { get; }
}
