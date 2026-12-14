using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace GreenPlate;

// Gemeinsame Verbindung zum FastAPI-Backend.
public static class ApiClient
{
    // FastAPI-Backend (uvicorn) läuft standardmäßig auf Port 8000.
    // Der Android-Emulator erreicht den PC über 10.0.2.2 statt localhost.
    public static readonly string BackendUrl =
        DeviceInfo.Platform == DevicePlatform.Android
            ? "http://10.0.2.2:8000/"
            : "http://localhost:8000/";

    public static readonly HttpClient Http = new()
    {
        BaseAddress = new Uri(BackendUrl),
        Timeout = TimeSpan.FromSeconds(15),
    };

    // Daten der aktuellen Anmeldung (vom Backend nach /login zurückgegeben)
    public static string? Token { get; private set; }
    public static string? Role { get; private set; }
    public static DateTime? ExpiresAt { get; private set; }

    public static Task<HttpResponseMessage> LoginAsync(string email, string password) =>
        Http.PostAsJsonAsync("login", new { email = email.Trim(), password });

    public static Task<HttpResponseMessage> RegisterAsync(string email, string password) =>
        Http.PostAsJsonAsync("register", new { email = email.Trim(), password });

    public static void SetSession(LoginResponse login)
    {
        Token = login.Token;
        Role = login.Role;
        ExpiresAt = DateTime.Now.AddSeconds(login.ExpiresIn);
        Http.DefaultRequestHeaders.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", login.Token);
    }

    // Liest die Fehlermeldung ("detail") aus einer FastAPI-Fehlerantwort.
    public static async Task<string?> ReadErrorAsync(HttpResponseMessage response)
    {
        try
        {
            var error = await response.Content.ReadFromJsonAsync<ErrorResponse>();
            return error?.Detail;
        }
        catch
        {
            return null;
        }
    }

    // FastAPI liefert bei 422 eine Liste in "detail" – daher als Objekt einlesen.
    private sealed class ErrorResponse
    {
        [JsonPropertyName("detail")]
        public System.Text.Json.JsonElement DetailRaw { get; set; }

        public string? Detail =>
            DetailRaw.ValueKind == System.Text.Json.JsonValueKind.String ? DetailRaw.GetString() : null;
    }
}

public sealed class LoginResponse
{
    [JsonPropertyName("token")]
    public string Token { get; set; } = "";

    [JsonPropertyName("role")]
    public string Role { get; set; } = "";

    [JsonPropertyName("expires_in")]
    public int ExpiresIn { get; set; }
}
