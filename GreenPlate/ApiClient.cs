using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace GreenPlate;

// Gemeinsame Verbindung zum FastAPI-Backend.
// Endpunkte (Backend routers/users.py):
//   POST /register, POST /login, POST /logout, GET /me,
//   GET /student/check, GET /canteen/check
// Speiseplan und Bestellungen: siehe OrderService.cs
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

    private const string TokenKey = "auth_token";
    private const string RoleKey = "auth_role";
    private const string ExpiresKey = "auth_expires_at";

    // Daten der aktuellen Anmeldung
    public static string? Token { get; private set; }
    public static string? Role { get; private set; }
    public static DateTimeOffset? ExpiresAt { get; private set; }

    public static bool IsLoggedIn =>
        !string.IsNullOrEmpty(Token) && ExpiresAt > DateTimeOffset.UtcNow;

    // ---------- Endpunkte ----------

    public static Task<HttpResponseMessage> LoginAsync(string email, string password) =>
        Http.PostAsJsonAsync("login", new { email = email.Trim(), password });

    // role: "student" oder "canteen"
    public static Task<HttpResponseMessage> RegisterAsync(string email, string password, string role) =>
        Http.PostAsJsonAsync("register", new { email = email.Trim(), password, role });

    // GET /me -> { email, role }. Gibt null zurück, wenn die Session ungültig ist (401).
    public static async Task<UserInfo?> GetMeAsync()
    {
        var response = await Http.GetAsync("me");

        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            await ClearSessionAsync();
            return null;
        }

        response.EnsureSuccessStatusCode();
        CurrentUser = await response.Content.ReadFromJsonAsync<UserInfo>();
        return CurrentUser;
    }

    // Zuletzt von GET /me geladener Benutzer (z.B. für Bestellungen).
    public static UserInfo? CurrentUser { get; private set; }

    // GET /student/check bzw. /canteen/check je nach Rolle.
    public static Task<HttpResponseMessage> CheckRoleAccessAsync(string role) =>
        Http.GetAsync(role == "canteen" ? "canteen/check" : "student/check");

    // POST /logout – löscht die Session im Backend und lokal.
    public static async Task LogoutAsync()
    {
        try
        {
            if (!string.IsNullOrEmpty(Token))
                await Http.PostAsync("logout", null);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            // Server nicht erreichbar – lokal trotzdem abmelden.
        }
        finally
        {
            await ClearSessionAsync();
        }
    }

    // ---------- Session-Verwaltung ----------

    public static async Task SetSessionAsync(LoginResponse login)
    {
        Token = login.Token;
        Role = login.Role;
        // Benutzer einer früheren Anmeldung verwerfen (sonst gilt z.B. noch die Kantinen-Rolle)
        CurrentUser = null;
        ExpiresAt = DateTimeOffset.UtcNow.AddSeconds(login.ExpiresIn);
        Http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.Token);

        // Token sicher speichern, damit man nach einem Neustart angemeldet bleibt.
        try
        {
            await SecureStorage.Default.SetAsync(TokenKey, login.Token);
            await SecureStorage.Default.SetAsync(RoleKey, login.Role);
            await SecureStorage.Default.SetAsync(ExpiresKey, ExpiresAt.Value.ToUnixTimeSeconds().ToString());
        }
        catch
        {
            // SecureStorage nicht verfügbar – Session gilt dann nur bis zum Schließen der App.
        }
    }

    // Gespeicherte Session laden. Gibt true zurück, wenn ein gültiger Token vorhanden ist.
    public static async Task<bool> RestoreSessionAsync()
    {
        if (IsLoggedIn)
            return true;

        try
        {
            var token = await SecureStorage.Default.GetAsync(TokenKey);
            var role = await SecureStorage.Default.GetAsync(RoleKey);
            var expires = await SecureStorage.Default.GetAsync(ExpiresKey);

            if (string.IsNullOrEmpty(token) || !long.TryParse(expires, out var expiresUnix))
                return false;

            var expiresAt = DateTimeOffset.FromUnixTimeSeconds(expiresUnix);
            if (expiresAt <= DateTimeOffset.UtcNow)
            {
                await ClearSessionAsync();
                return false;
            }

            Token = token;
            Role = role;
            ExpiresAt = expiresAt;
            Http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static Task ClearSessionAsync()
    {
        Token = null;
        Role = null;
        ExpiresAt = null;
        CurrentUser = null;
        Http.DefaultRequestHeaders.Authorization = null;

        try
        {
            SecureStorage.Default.Remove(TokenKey);
            SecureStorage.Default.Remove(RoleKey);
            SecureStorage.Default.Remove(ExpiresKey);
        }
        catch
        {
            // ignorieren
        }

        return Task.CompletedTask;
    }

    // Liest die Fehlermeldung ("detail") aus einer FastAPI-Fehlerantwort.
    public static async Task<string?> ReadErrorAsync(HttpResponseMessage response)
    {
        try
        {
            var error = await response.Content.ReadFromJsonAsync<ErrorResponse>();
            return error?.DetailRaw.ValueKind == JsonValueKind.String ? error.DetailRaw.GetString() : null;
        }
        catch
        {
            return null;
        }
    }

    // FastAPI liefert bei 422 eine Liste in "detail" – daher als JsonElement einlesen.
    private sealed class ErrorResponse
    {
        [JsonPropertyName("detail")]
        public JsonElement DetailRaw { get; set; }
    }
}

// Antwort von POST /login
public sealed class LoginResponse
{
    [JsonPropertyName("token")]
    public string Token { get; set; } = "";

    [JsonPropertyName("role")]
    public string Role { get; set; } = "";

    [JsonPropertyName("expires_in")]
    public int ExpiresIn { get; set; }
}

// Antwort von GET /me
public sealed class UserInfo
{
    [JsonPropertyName("email")]
    public string Email { get; set; } = "";

    [JsonPropertyName("role")]
    public string Role { get; set; } = "";
}
