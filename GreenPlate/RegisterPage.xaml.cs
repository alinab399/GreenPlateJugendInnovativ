using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;

namespace GreenPlate;

public partial class RegisterPage : ContentPage
{
    public RegisterPage()
    {
        InitializeComponent();
    }

    // Gleiche Regeln wie im Backend (routers/users.py -> is_valid_password)
    private static bool IsValidPassword(string password) =>
        password.Length >= 8
        && Regex.IsMatch(password, "[A-Z]")
        && Regex.IsMatch(password, "[a-z]")
        && Regex.IsMatch(password, "[0-9]")
        && Regex.IsMatch(password, @"[^\w\s]");

    private static bool IsValidEmail(string email) =>
        Regex.IsMatch(email, @"^[^@\s]+@[^@\s]+\.[^@\s]+$");

    private async void OnRegisterClicked(object? sender, EventArgs e)
    {
        string email = EmailEntry.Text?.Trim() ?? "";
        string password = PasswordEntry.Text ?? "";
        string confirm = ConfirmPasswordEntry.Text ?? "";
        string role = CanteenRadio.IsChecked ? "canteen" : "student";

        if (!IsValidEmail(email))
        {
            await DisplayAlertAsync("Failure", "Please enter a valid email address", "Ok");
            return;
        }

        if (!IsValidPassword(password))
        {
            await DisplayAlertAsync("Failure",
                "The password needs at least 8 characters, an uppercase and a lowercase letter, a number and a special character", "Ok");
            return;
        }

        if (password != confirm)
        {
            await DisplayAlertAsync("Failure", "The passwords do not match", "Ok");
            return;
        }

        RegisterButton.IsEnabled = false;

        try
        {
            var response = await ApiClient.RegisterAsync(email, password, role);

            if (response.StatusCode == HttpStatusCode.Conflict)
            {
                await DisplayAlertAsync("Failure", "Registration failed. This email may already be in use.", "Ok");
                return;
            }

            if (!response.IsSuccessStatusCode)
            {
                string? detail = await ApiClient.ReadErrorAsync(response);
                await DisplayAlertAsync("Failure", detail ?? $"Server error ({(int)response.StatusCode})", "Ok");
                return;
            }

            // Kantine: Backend speichert nur eine Anfrage (202), Konto muss erst bestätigt werden
            if (response.StatusCode == HttpStatusCode.Accepted)
            {
                await DisplayAlertAsync("Anfrage gesendet",
                    "Deine Anfrage für ein Kantinen-Konto wurde gesendet. Du kannst dich anmelden, sobald sie bestätigt wurde.", "Ok");
                await Shell.Current.GoToAsync("..");
                return;
            }

            // Nach erfolgreicher Registrierung direkt anmelden
            var loginResponse = await ApiClient.LoginAsync(email, password);
            if (loginResponse.IsSuccessStatusCode)
            {
                var login = await loginResponse.Content.ReadFromJsonAsync<LoginResponse>();
                if (login is not null && !string.IsNullOrEmpty(login.Token))
                {
                    await ApiClient.SetSessionAsync(login);
                    await DisplayAlertAsync("Success", "Registration successful", "Ok");
                    await Shell.Current.GoToAsync($"../{nameof(NewPage1)}");
                    return;
                }
            }

            await DisplayAlertAsync("Success", "Registration successful. Please log in.", "Ok");
            await Shell.Current.GoToAsync("..");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            await DisplayAlertAsync("Failure", $"Server could not be reached ({ApiClient.BackendUrl})", "Ok");
        }
        finally
        {
            RegisterButton.IsEnabled = true;
        }
    }

    private async void OnBackClicked(object? sender, EventArgs e)
    {
        await Shell.Current.GoToAsync("..");
    }
}
