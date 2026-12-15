namespace GreenPlate;

// Küchenansicht: Bestellzahlen pro Gericht für die nächste Woche (GET /canteen/orders).
// Neu geladen wird nur, wenn sich etwas ändert (Event OrderService.OrdersChanged)
// oder über "Aktualisieren". Das Backend hat noch keine Push-Verbindung (WebSocket),
// über die es Änderungen von anderen Geräten melden könnte.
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

        OrderService.OrdersChanged -= OnOrdersChanged; // nie doppelt anmelden
        OrderService.OrdersChanged += OnOrdersChanged;

        await RefreshAsync();
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        OrderService.OrdersChanged -= OnOrdersChanged;
    }

    private void OnOrdersChanged(object? sender, EventArgs e) =>
        MainThread.BeginInvokeOnMainThread(async () => await RefreshAsync());

    private async void OnRefreshClicked(object? sender, EventArgs e) => await RefreshAsync();

    private async Task RefreshAsync()
    {
        RefreshButton.IsEnabled = false;
        try
        {
            var days = OrderService.GetOrderableDays();
            var summary = await OrderService.GetOrderSummaryAsync(days[0], days[^1]);
            SummaryTable.ItemsSource = summary;
            EmptyLabel.Text = "Keine Gerichte für nächste Woche.";

            StatusLabel.Text = $"{days[0]:dd.MM.} – {days[^1]:dd.MM.yyyy} · " +
                               $"{summary.Sum(s => s.Ordered)} Bestellungen · " +
                               $"Stand {DateTime.Now:HH:mm:ss}";
        }
        catch (SessionExpiredException ex)
        {
            await DisplayAlertAsync("Login", ex.Message, "Ok");
            await Shell.Current.GoToAsync("//MainPage");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            SummaryTable.ItemsSource = null;
            EmptyLabel.Text = $"Bestellungen konnten nicht geladen werden ({ex.Message}).";
        }
        finally
        {
            RefreshButton.IsEnabled = true;
        }
    }
}
