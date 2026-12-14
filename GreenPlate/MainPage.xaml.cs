using System.Net.Http.Json;

namespace GreenPlate;

public partial class MainPage : ContentPage
{
    int count = 0;
    // FastAPI-Backend (uvicorn) läuft standardmäßig auf Port 8000.
    // Der Android-Emulator erreicht den PC über 10.0.2.2 statt localhost.
    private static readonly string BackendUrl =
        DeviceInfo.Platform == DevicePlatform.Android
            ? "http://10.0.2.2:8000/"
            : "http://localhost:8000/";

    private static readonly HttpClient client = new()
    {
        BaseAddress = new Uri(BackendUrl),
        Timeout = TimeSpan.FromSeconds(15),
    };

    public MainPage()
    {

        InitializeComponent();
        LoginButton.Clicked += OnLoginClicked;
    }

    private async void OnLoginClicked(object? sender, EventArgs e)
    {
        string email = EmailEntry.Text;
        string password = PasswordEntry.Text;

        if (string.IsNullOrEmpty(email) || string.IsNullOrEmpty(password))
        {
            await DisplayAlertAsync("Failure", "Please type in your email and the associated password", "Ok");
            return;
        }

        LoginButton.IsEnabled = false;

        try
        {
            // Entspricht dem Backend-Modell LoginRequest { email, password }
            var response = await client.PostAsJsonAsync("login", new
            {
                email = email.Trim(),
                password = password
            });

            if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized)
            {
                await DisplayAlertAsync("Failure", "Password or Email are false", "Ok");
                return;
            }

            if (!response.IsSuccessStatusCode)
            {
                await DisplayAlertAsync("Failure", $"Server error ({(int)response.StatusCode})", "Ok");
                return;
            }

            await Shell.Current.GoToAsync(nameof(NewPage1));
        }

        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            await DisplayAlertAsync("Failure", $"Server could not be reached ({BackendUrl})", "Ok");
        }

        finally
        {
            LoginButton.IsEnabled = true;
        }
    }

    private void OnCounterClicked(object? sender, EventArgs e)
    {
        count++;

        if (count == 1)
            CounterBtn.Text = $"Clicked {count} time";
        else
            CounterBtn.Text = $"Clicked {count} times";

        SemanticScreenReader.Announce(CounterBtn.Text);
    }

    private async void OnZurNeuenSeiteClicked(object sender, EventArgs e)
    {
        await Shell.Current.GoToAsync(nameof(NewPage1));
    }
}