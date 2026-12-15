namespace GreenPlate;

// Startseite für Schüler/innen: Speiseplan als Tabelle + Bestellen.
public partial class OrderPage : ContentPage
{
    private IReadOnlyList<DateOnly> _days = [];
    private UserInfo? _user;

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
            _user = ApiClient.CurrentUser ?? await ApiClient.GetMeAsync();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            UserLabel.Text = $"Server could not be reached ({ApiClient.BackendUrl})";
            return;
        }

        if (_user is null)
        {
            await GoToLoginAsync("Your session has expired. Please log in again.");
            return;
        }

        if (_user.Role != "student")
        {
            await DisplayAlertAsync("Kein Zugriff", "Nur Schüler/innen können Gerichte bestellen.", "Ok");
            await Shell.Current.GoToAsync("..");
            return;
        }

        UserLabel.Text = $"Angemeldet als {OrderService.NameFromEmail(_user.Email)} ({_user.Email})";

        if (DayPicker.SelectedIndex < 0)
            DayPicker.SelectedIndex = 0; // löst OnDayChanged aus
        else
            await RefreshAsync();
    }

    private DateOnly? SelectedDay =>
        DayPicker.SelectedIndex >= 0 ? _days[DayPicker.SelectedIndex] : null;

    private async void OnDayChanged(object? sender, EventArgs e)
    {
        InfoBanner.IsVisible = false;
        await RefreshAsync();
    }

    // Beide Tabellen neu laden
    private async Task RefreshAsync()
    {
        if (_user is null || SelectedDay is not { } day)
            return;

        var dishes = await OrderService.GetDishesAsync(day);
        var myOrders = await OrderService.GetOrdersOfStudentAsync(_user.Email);
        var orderForDay = myOrders.FirstOrDefault(o => o.MealDate == day);

        DishTable.ItemsSource = dishes.Select(d => new DishRow(d, orderForDay)).ToList();
        MyOrdersTable.ItemsSource = myOrders;

        // Hinweis, wenn für diesen Tag schon bestellt wurde (Doppelbestellung verhindern)
        if (orderForDay is not null && !InfoBanner.IsVisible)
            ShowInfo($"Du hast für diesen Tag bereits „{orderForDay.DishName}“ bestellt.", success: false);
    }

    private async void OnOrderClicked(object? sender, EventArgs e)
    {
        if (_user is null || sender is not Button { BindingContext: DishRow row })
            return;

        bool confirm = await DisplayAlertAsync(
            "Bestellung bestätigen",
            $"Möchtest du „{row.Dish.Name}“ für {row.Dish.Date:dddd, dd.MM.yyyy} verbindlich bestellen?",
            "Verbindlich bestellen", "Abbrechen");
        if (!confirm)
            return;

        var result = await OrderService.PlaceOrderAsync(
            _user.Email, OrderService.NameFromEmail(_user.Email), row.Dish);

        if (result.Success && result.Order is { } order)
        {
            ShowInfo($"✔ Bestellung eingegangen: „{order.DishName}“ für {order.MealDateText} " +
                     $"(bestellt am {order.OrderedAtText}). Die Küche wurde informiert.", success: true);
        }
        else
        {
            ShowInfo(result.Error ?? "Bestellung fehlgeschlagen.", success: false);
        }

        await RefreshAsync();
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
public sealed class DishRow
{
    public DishRow(Dish dish, Order? orderForDay)
    {
        Dish = dish;
        bool orderedThis = orderForDay?.DishId == dish.Id;

        CanOrder = orderForDay is null && dish.IsAvailable;
        ActionText = orderedThis ? "✔ Bestellt"
            : orderForDay is not null ? "—"
            : dish.IsAvailable ? "Bestellen"
            : "Ausverkauft";
        PortionsText = dish.IsAvailable ? dish.RemainingPortions.ToString() : "0";
    }

    public Dish Dish { get; }
    public bool CanOrder { get; }
    public string ActionText { get; }
    public string PortionsText { get; }
}
