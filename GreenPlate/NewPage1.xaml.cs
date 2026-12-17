using System.Net;

namespace GreenPlate;

// Startseite nach dem Login.
public partial class NewPage1 : ContentPage
{
    public NewPage1()
    {
        InitializeComponent();
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await LoadUserAsync();
    }

    // GET /me – angemeldeten Benutzer anzeigen
    private async Task LoadUserAsync()
    {
        AccessLabel.Text = string.Empty;

        if (!ApiClient.IsLoggedIn && !await ApiClient.RestoreSessionAsync())
        {
            await GoToLoginAsync("Please log in first");
            return;
        }

        try
        {
            var me = await ApiClient.GetMeAsync();
            if (me is null)
            {
                await GoToLoginAsync("Your session has expired. Please log in again.");
                return;
            }

            EmailLabel.Text = me.Email;
            RoleLabel.Text = me.Role switch
            {
                "canteen" => "Rolle: Kantine",
                "student" => "Rolle: Schüler/in",
                _ => $"Rolle: {me.Role}",
            };

            // Nur den Bereich der eigenen Rolle anzeigen
            StudentArea.IsVisible = me.Role == "student";
            CanteenArea.IsVisible = me.Role == "canteen";
            if (ApiClient.ExpiresAt is { } expires)
                ExpiresLabel.Text = $"Angemeldet bis {expires.ToLocalTime():HH:mm} Uhr";
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            EmailLabel.Text = $"Server could not be reached ({ApiClient.BackendUrl})";
        }
    }

    // GET /student/check oder /canteen/check
    private async void OnCheckAccessClicked(object? sender, EventArgs e)
    {
        CheckAccessButton.IsEnabled = false;

        try
        {
            // Rolle kommt aus der Login-Antwort; bei unbekannter Rolle nichts prüfen
            if (ApiClient.Role is not ("student" or "canteen"))
            {
                AccessLabel.Text = $"Unknown role: {ApiClient.Role}";
                return;
            }

            var response = await ApiClient.CheckRoleAccessAsync(ApiClient.Role);

            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                await ApiClient.ClearSessionAsync();
                await GoToLoginAsync("Your session has expired. Please log in again.");
                return;
            }

            if (response.StatusCode == HttpStatusCode.Forbidden)
            {
                AccessLabel.Text = "Access denied";
                return;
            }

            AccessLabel.Text = response.IsSuccessStatusCode
                ? "Access granted"
                : $"Server error ({(int)response.StatusCode})";
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            AccessLabel.Text = $"Server could not be reached ({ApiClient.BackendUrl})";
        }
        finally
        {
            CheckAccessButton.IsEnabled = true;
        }
    }

    private async void OnOrderClicked(object? sender, EventArgs e) =>
        await Shell.Current.GoToAsync(nameof(OrderPage));

    private async void OnKitchenClicked(object? sender, EventArgs e) =>
        await Shell.Current.GoToAsync(nameof(CanteenDashboardPage));

    // POST /logout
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
