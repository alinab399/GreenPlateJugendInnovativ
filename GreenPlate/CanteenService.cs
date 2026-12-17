using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace GreenPlate;

// Speiseplan-Verwaltung für die Kantine (nur Rolle "canteen").
// Endpunkte (Backend routers/canteen.py):
//   GET    /canteen/allergens                 -> alle Allergene
//   POST   /canteen/meals                     -> Gericht anlegen
//   PUT    /canteen/meals/{id}                -> Gericht bearbeiten (nicht bei aktiven Bestellungen)
//   DELETE /canteen/meals/{id}                -> Gericht löschen (nicht bei Bestellungen)
//   PATCH  /canteen/meals/{id}/deadline       -> Bestellfrist ändern
// Bestellzahlen: OrderService.GetOrderSummaryAsync (GET /canteen/orders)
public static class CanteenService
{
    public static async Task<List<Allergen>> GetAllergensAsync()
    {
        var response = await ApiClient.Http.GetAsync("canteen/allergens");
        await EnsureSuccessAsync(response);
        return await response.Content.ReadFromJsonAsync<List<Allergen>>() ?? [];
    }

    public static Task<CanteenResult> CreateMealAsync(MealInput input) =>
        SendAsync(() => ApiClient.Http.PostAsJsonAsync("canteen/meals", input));

    public static Task<CanteenResult> UpdateMealAsync(int mealId, MealInput input) =>
        SendAsync(() => ApiClient.Http.PutAsJsonAsync($"canteen/meals/{mealId}", input));

    public static Task<CanteenResult> UpdateDeadlineAsync(int mealId, DateTime deadline) =>
        SendAsync(() => ApiClient.Http.PatchAsJsonAsync(
            $"canteen/meals/{mealId}/deadline", new { order_deadline = ToLocal(deadline) }));

    public static Task<CanteenResult> DeleteMealAsync(int mealId) =>
        SendAsync(() => ApiClient.Http.DeleteAsync($"canteen/meals/{mealId}"));

    // Das Backend erwartet österreichische Ortszeit OHNE Zeitzone.
    // DateTimeKind.Unspecified -> JSON "2026-12-21T12:00:00" (ohne "Z" / Offset).
    public static DateTime ToLocal(DateTime value) =>
        DateTime.SpecifyKind(new DateTime(value.Year, value.Month, value.Day, value.Hour, value.Minute, 0),
            DateTimeKind.Unspecified);

    private static async Task<CanteenResult> SendAsync(Func<Task<HttpResponseMessage>> request)
    {
        var response = await request();

        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            await ApiClient.ClearSessionAsync();
            throw new SessionExpiredException();
        }

        if (response.IsSuccessStatusCode)
            return CanteenResult.Ok();

        var detail = await ApiClient.ReadErrorAsync(response);
        return CanteenResult.Fail(detail switch
        {
            "Meal not found" => "Dieses Gericht gibt es nicht mehr.",
            "Meal has active orders" =>
                "Für dieses Gericht gibt es bereits Bestellungen – nur die Bestellfrist kann geändert werden.",
            "Meal has existing orders" =>
                "Für dieses Gericht gibt es bereits Bestellungen – es kann nicht gelöscht werden.",
            "Deadline cannot be after meal date" => "Die Bestellfrist darf nicht nach dem Tag des Gerichts liegen.",
            "Deadline must be in the future" => "Die Bestellfrist muss in der Zukunft liegen.",
            "Invalid allergen ID" => "Ungültiges Allergen ausgewählt.",
            "Access denied" => "Nur die Kantine darf den Speiseplan ändern.",
            null when response.StatusCode == HttpStatusCode.UnprocessableEntity =>
                "Ungültige Eingabe (Name fehlt oder ist zu lang?).",
            _ => detail ?? $"Server error ({(int)response.StatusCode})",
        });
    }

    private static async Task EnsureSuccessAsync(HttpResponseMessage response)
    {
        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            await ApiClient.ClearSessionAsync();
            throw new SessionExpiredException();
        }

        if (!response.IsSuccessStatusCode)
        {
            var detail = await ApiClient.ReadErrorAsync(response);
            throw new HttpRequestException(
                $"Server error ({(int)response.StatusCode}){(detail is null ? "" : $": {detail}")}");
        }
    }
}

// Request-Body für POST/PUT /canteen/meals (MealRequest)
public sealed class MealInput
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("description")]
    public string? Description { get; set; }

    [JsonPropertyName("date")]
    public DateOnly Date { get; set; }

    [JsonPropertyName("order_deadline")]
    public DateTime OrderDeadline { get; set; }

    [JsonPropertyName("price")]
    public decimal? Price { get; set; }

    [JsonPropertyName("allergen_ids")]
    public List<int> AllergenIds { get; set; } = [];
}

public sealed class CanteenResult
{
    public bool Success { get; private init; }
    public string? Error { get; private init; }

    public static CanteenResult Ok() => new() { Success = true };
    public static CanteenResult Fail(string error) => new() { Success = false, Error = error };
}
