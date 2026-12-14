using System.Net.Http.Json;

namespace GreenPlate;

public partial class MainPage : ContentPage
{
    int count = 0;
    private static readonly HttpClient client = new()
    {
        BaseAddress = new Uri("http://localhost:8080"),
        Timeout = TimeSpan.FromSeconds(15),
    };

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

    private async void OnLoginClicked(object? sender, EventArgs e)
    {
        string email = EmailEntry.Text;
        string password = PasswordEntry.Text;

        if (string.IsNullOrEmpty(email) || string.IsNullOrEmpty(password))
        {
            await DisplayAlert("Failure", "Please type in your email and the associated password", "Ok");
            return;
        }

        LoginButton.IsEnabled = false;

        try
        {
            var response = await client.PostAsJsonAsync("login", new
            {
                Email = email,
                Password = password
            });

            if (!response.IsSuccessStatusCode)
            {
                await DisplayAlert("Failure", "Password or Email are false", "Ok");
                return;
            }

            await Shell.Current.GoToAsync(nameof(NewPage1));
        }

        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            DisplayAlert("Failure", "Server could not be reached", "Ok");
        }

        finally
        {
            LoginButton.IsEnabled = true;
        }
    }

    private async void OnZurNeuenSeiteClicked(object sender, EventArgs e)
    {
        await Shell.Current.GoToAsync(nameof(NewPage1));
    }
}