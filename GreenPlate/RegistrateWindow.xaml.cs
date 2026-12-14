using System.Net.Http.Json;

namespace GreenPlate;

public partial class RegistrateWindow : ContentPage
{
    private static readonly HttpClient client = new()
    {
        BaseAddress = new Uri("http://localhost:8080"),
        Timeout = TimeSpan.FromSeconds(15),
    };

    public RegistrateWindow()
	{
		InitializeComponent();

		SwitchToLoginButton.Clicked += SwitchToLogin;
		SubmitRegistrationButton.Clicked += SubmitRegistration;
	}

    private async void SubmitRegistration(object? sender, EventArgs e)
    {
        string password = PasswordEntry.Text.Trim();
        string email = EmailEntry.Text.Trim();

        if (string.IsNullOrEmpty(password) || string.IsNullOrEmpty(email))
        {
            await DisplayAlert("Failure", "Please type in your email and the associated password", "Ok");
            return;
        }

        SubmitRegistrationButton.IsEnabled = false;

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
            SubmitRegistrationButton.IsEnabled = true;
        }
    }

    private async void SwitchToLogin(object? sender, EventArgs e)
    {
		await Shell.Current.GoToAsync("..");
    }

    private async void OnZurNeuenSeiteClicked(object sender, EventArgs e)
    {
        await Shell.Current.GoToAsync(nameof(NewPage1));
    }
}