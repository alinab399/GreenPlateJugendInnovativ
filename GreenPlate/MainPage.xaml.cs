using System.Net;
using System.Net.Http.Json;

namespace GreenPlate;

public partial class MainPage : ContentPage
{
    public MainPage()
    {
        InitializeComponent();
        LoginButton.Clicked += OnLoginClicked;
        RegistrateButton.Clicked += OnRegistrateClicked;
    }

    private async void OnRegistrateClicked(object? sender, EventArgs e)
    {
        await Shell.Current.GoToAsync(nameof(RegistrateWindow));
    }

    // Beim Öffnen: gespeicherte Session prüfen und ggf. direkt weiterleiten.
    private bool _checkedSession;

    protected override async void OnAppearing()
    {
        base.OnAppearing();

        if (_checkedSession)
            return;
        _checkedSession = true;

        if (!await ApiClient.RestoreSessionAsync())
            return;

        try
        {
            // Token beim Backend überprüfen (GET /me)
            var me = await ApiClient.GetMeAsync();
            if (me is not null)
                await Shell.Current.GoToAsync(nameof(NewPage1));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            // Server nicht erreichbar – Login-Seite bleibt offen.
        }
    }

    private async void OnLoginClicked(object? sender, EventArgs e)
    {
        string? email = EmailEntry.Text;
        string? password = PasswordEntry.Text;

        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrEmpty(password))
        {
            await DisplayAlertAsync("Failure", "Please type in your email and the associated password", "Ok");
            return;
        }

        LoginButton.IsEnabled = false;

        try
        {
            var response = await ApiClient.LoginAsync(email, password);

            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                await DisplayAlertAsync("Failure", "Password or Email are false", "Ok");
                return;
            }

            if (!response.IsSuccessStatusCode)
            {
                await DisplayAlertAsync("Failure", $"Server error ({(int)response.StatusCode})", "Ok");
                return;
            }

            // Backend liefert { token, role, expires_in }
            var login = await response.Content.ReadFromJsonAsync<LoginResponse>();
            if (login is null || string.IsNullOrEmpty(login.Token))
            {
                await DisplayAlertAsync("Failure", "Invalid response from server", "Ok");
                return;
            }

            await ApiClient.SetSessionAsync(login);
            PasswordEntry.Text = string.Empty;

            await Shell.Current.GoToAsync(nameof(NewPage1));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            await DisplayAlertAsync("Failure", $"Server could not be reached ({ApiClient.BackendUrl})", "Ok");
        }
        finally
        {
            LoginButton.IsEnabled = true;
        }
    }

    private async void OnRegisterClicked(object? sender, EventArgs e)
    {
        await Shell.Current.GoToAsync(nameof(RegisterPage));
    }

    private async void OnZurNeuenSeiteClicked(object? sender, EventArgs e)
    {
        await Shell.Current.GoToAsync(nameof(NewPage1));
    }
}
