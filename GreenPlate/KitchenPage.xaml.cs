namespace GreenPlate;

// Küchenansicht: alle Bestellungen in Echtzeit.
// Die Tabelle wird nur neu geladen, wenn sich etwas ändert (Event OrderService.OrderPlaced).
// Mit dem echten Backend wird das Event später von einer Push-Verbindung
// (z.B. WebSocket) ausgelöst, sobald das Backend eine neue Bestellung meldet.
public partial class KitchenPage : ContentPage
{
    public KitchenPage()
    {
        InitializeComponent();
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();

        if (ApiClient.Role != "canteen")
        {
            await DisplayAlertAsync("Kein Zugriff", "Nur die Kantine kann die Bestellungen sehen.", "Ok");
            await Shell.Current.GoToAsync("..");
            return;
        }

        OrderService.OrderPlaced -= OnOrderPlaced; // nie doppelt anmelden
        OrderService.OrderPlaced += OnOrderPlaced;

        await RefreshAsync();
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        OrderService.OrderPlaced -= OnOrderPlaced;
    }

    private void OnOrderPlaced(object? sender, Order order)
    {
        MainThread.BeginInvokeOnMainThread(async () => await RefreshAsync());
    }

    private async Task RefreshAsync()
    {
        var orders = await OrderService.GetAllOrdersAsync();
        OrdersTable.ItemsSource = orders;

        // Portionen pro Tag und Gericht für die nächste Woche
        var lines = OrderService.GetOrderableDays().Select(day =>
        {
            var perDish = orders
                .Where(o => o.MealDate == day)
                .GroupBy(o => o.DishName)
                .Select(g => $"{g.Key}: {g.Count()}");
            var text = string.Join("   |   ", perDish);
            return $"{day:ddd dd.MM.}:  {(text.Length > 0 ? text : "keine Bestellungen")}";
        });
        SummaryLabel.Text = string.Join(Environment.NewLine, lines);

        StatusLabel.Text = $"{orders.Count} Bestellungen · letzte Änderung {DateTime.Now:HH:mm:ss}";
    }
}
