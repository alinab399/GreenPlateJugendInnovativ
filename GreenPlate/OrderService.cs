using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace GreenPlate;

// Speiseplan und Bestellungen über das FastAPI-Backend.
// Endpunkte (Backend routers/menu.py, orders.py, canteen.py):
//   GET  /menu?start_date=&end_date=            -> Gerichte im Zeitraum
//   GET  /menu/allergens                        -> alle Allergene mit Beschreibung
//   POST /orders { meal_id }                    -> Bestellung (nur student)
//   GET  /orders                                -> eigene Bestellungen inkl. Gericht (nur student)
//   PATCH /orders/{id}/cancel                   -> Bestellung stornieren (bis zur Bestellfrist)
//   GET  /canteen/orders?start_date=&end_date=  -> Bestellzahlen pro Gericht (nur canteen)
public static class OrderService
{
    // Wird nach jeder erfolgreichen Bestellung ausgelöst -> offene Küchenansicht lädt neu.
    // Das Backend hat noch keine Push-Verbindung (WebSocket); sobald es eine gibt,
    // wird dieses Event von dort ausgelöst.
    public static event EventHandler? OrdersChanged;

    // Bestellt werden kann immer nur für die nächste Woche (Mo–Fr), nicht für die aktuelle.
    // Gleiche Berechnung wie im Backend (create_meals.py: next_monday).
    public static IReadOnlyList<DateOnly> GetOrderableDays()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        int daysSinceMonday = ((int)today.DayOfWeek + 6) % 7; // Mo = 0 … So = 6
        var nextMonday = today.AddDays(7 - daysSinceMonday);
        return Enumerable.Range(0, 5).Select(nextMonday.AddDays).ToList();
    }

    public static bool IsOrderable(DateOnly date) => GetOrderableDays().Contains(date);

    // GET /menu
    public static async Task<List<Meal>> GetMenuAsync(DateOnly start, DateOnly end)
    {
        var response = await ApiClient.Http.GetAsync($"menu?start_date={start:yyyy-MM-dd}&end_date={end:yyyy-MM-dd}");
        await EnsureSuccessAsync(response);
        return await response.Content.ReadFromJsonAsync<List<Meal>>() ?? [];
    }

    // GET /menu/allergens – alle Allergene mit Beschreibung (für jede Rolle)
    public static async Task<List<Allergen>> GetAllergensAsync()
    {
        var response = await ApiClient.Http.GetAsync("menu/allergens");
        await EnsureSuccessAsync(response);
        return await response.Content.ReadFromJsonAsync<List<Allergen>>() ?? [];
    }

    // GET /orders – eigene Bestellungen (aktive und vergangene) mit Gericht-Daten,
    // chronologisch nach Essenstag sortiert (neueste zuerst).
    public static async Task<List<Order>> GetMyOrdersAsync()
    {
        var response = await ApiClient.Http.GetAsync("orders");
        await EnsureSuccessAsync(response);
        var orders = await response.Content.ReadFromJsonAsync<List<Order>>() ?? [];

        // Fallback für ältere Backends, die das Gericht nicht mitliefern
        if (orders.Any(o => o.Meal is null))
        {
            var days = GetOrderableDays();
            var meals = await GetMenuAsync(DateOnly.FromDateTime(DateTime.Today).AddDays(-60), days[^1]);
            var byId = meals.ToDictionary(m => m.Id);
            foreach (var order in orders.Where(o => o.Meal is null))
                order.Meal = byId.GetValueOrDefault(order.MealId);
        }

        return orders
            .OrderByDescending(o => o.Meal?.Date ?? DateOnly.MinValue)
            .ThenByDescending(o => o.OrderDate)
            .ToList();
    }

    // PATCH /orders/{id}/cancel – nur bis zur Bestellfrist des Gerichts.
    // Stornierte Bestellungen zählt die Küche nicht mehr (GET /canteen/orders).
    public static async Task<OrderResult> CancelOrderAsync(Order order)
    {
        if (!order.IsActive)
            return OrderResult.Fail("Diese Bestellung ist bereits storniert.");

        if (order.Meal?.IsDeadlinePassed == true)
            return OrderResult.Fail("Die Frist ist abgelaufen – die Bestellung kann nicht mehr storniert werden.");

        var response = await ApiClient.Http.PatchAsync($"orders/{order.Id}/cancel", null);

        if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Conflict or HttpStatusCode.Forbidden)
        {
            var detail = await ApiClient.ReadErrorAsync(response);
            return OrderResult.Fail(detail switch
            {
                "Order not found" => "Diese Bestellung gibt es nicht.",
                "Order deadline has expired" =>
                    "Die Frist ist abgelaufen – die Bestellung kann nicht mehr storniert werden.",
                "Order already cancelled" => "Diese Bestellung ist bereits storniert.",
                "Access denied" => "Nur Schüler/innen können Bestellungen stornieren.",
                _ => detail ?? $"Stornierung fehlgeschlagen ({(int)response.StatusCode}).",
            });
        }

        await EnsureSuccessAsync(response);

        var cancelled = await response.Content.ReadFromJsonAsync<Order>();
        if (cancelled is null)
            return OrderResult.Fail("Ungültige Antwort vom Server.");

        cancelled.Meal ??= order.Meal;
        OrdersChanged?.Invoke(null, EventArgs.Empty);
        return OrderResult.Ok(cancelled);
    }

    // POST /orders
    public static async Task<OrderResult> PlaceOrderAsync(Meal meal)
    {
        if (!IsOrderable(meal.Date))
            return OrderResult.Fail("Bestellungen sind nur für die nächste Woche möglich.");

        if (meal.IsDeadlinePassed)
            return OrderResult.Fail("Die Bestellfrist für dieses Gericht ist abgelaufen.");

        // Pro Tag nur eine Bestellung. Das Backend verhindert nur, dass dasselbe Gericht
        // doppelt bestellt wird – deshalb wird der Tag hier zusätzlich geprüft.
        var myOrders = await GetMyOrdersAsync();
        var sameDay = myOrders.FirstOrDefault(o => o.IsActive && o.Meal?.Date == meal.Date);
        if (sameDay is not null)
            return OrderResult.Fail(
                $"Du hast für {meal.Date:dddd, dd.MM.yyyy} bereits „{sameDay.MealName}“ bestellt.");

        var response = await ApiClient.Http.PostAsJsonAsync("orders", new { meal_id = meal.Id });

        if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Conflict or HttpStatusCode.Forbidden)
        {
            var detail = await ApiClient.ReadErrorAsync(response);
            return OrderResult.Fail(detail switch
            {
                "Meal not found" => "Dieses Gericht gibt es nicht mehr.",
                "Order deadline has expired" => "Die Bestellfrist für dieses Gericht ist abgelaufen.",
                "Meal already ordered" => "Du hast dieses Gericht bereits bestellt.",
                "Access denied" => "Nur Schüler/innen können bestellen.",
                _ => detail ?? $"Bestellung fehlgeschlagen ({(int)response.StatusCode}).",
            });
        }

        await EnsureSuccessAsync(response);

        var order = await response.Content.ReadFromJsonAsync<Order>();
        if (order is null)
            return OrderResult.Fail("Ungültige Antwort vom Server.");

        order.Meal = meal;
        OrdersChanged?.Invoke(null, EventArgs.Empty);
        return OrderResult.Ok(order);
    }

    // GET /canteen/orders – Bestellzahlen pro Gericht für die Küche
    public static async Task<List<MealOrderSummary>> GetOrderSummaryAsync(DateOnly start, DateOnly end)
    {
        var response = await ApiClient.Http.GetAsync(
            $"canteen/orders?start_date={start:yyyy-MM-dd}&end_date={end:yyyy-MM-dd}");
        await EnsureSuccessAsync(response);
        return await response.Content.ReadFromJsonAsync<List<MealOrderSummary>>() ?? [];
    }

    // 401 -> Session abgelaufen, sonst Fehler bei allem außer 2xx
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

public sealed class SessionExpiredException() : Exception("Your session has expired. Please log in again.");

// Antwort von GET /menu (MealResponse)
public sealed class Meal
{
    [JsonPropertyName("id")]
    public int Id { get; set; }

    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("description")]
    public string? Description { get; set; }

    [JsonPropertyName("date")]
    public DateOnly Date { get; set; }

    // Österreichische Ortszeit ohne Zeitzone (wie im Backend)
    [JsonPropertyName("order_deadline")]
    public DateTime OrderDeadline { get; set; }

    // Preis in Euro (optional)
    [JsonPropertyName("price")]
    public decimal? Price { get; set; }

    [JsonPropertyName("allergens")]
    public List<Allergen> Allergens { get; set; } = [];

    public string PriceText => Price is { } p ? p.ToString("C", new System.Globalization.CultureInfo("de-AT")) : "–";
    public bool IsDeadlinePassed => DateTime.Now >= OrderDeadline;
    public string DeadlineText => OrderDeadline.ToString("ddd dd.MM. HH:mm");
    public string AllergensText => Allergens.Count == 0 ? "–" : string.Join(", ", Allergens.Select(a => a.Code));
    public string AllergensLongText => Allergens.Count == 0 ? "" : string.Join(", ", Allergens.Select(a => a.Name));
}

public sealed class Allergen
{
    [JsonPropertyName("id")]
    public int Id { get; set; }

    [JsonPropertyName("code")]
    public string Code { get; set; } = "";

    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("description")]
    public string? Description { get; set; }

    public string Title => $"{Code} – {Name}";
}

// Antwort von POST/GET /orders (OrderResponse)
public sealed class Order
{
    [JsonPropertyName("id")]
    public int Id { get; set; }

    [JsonPropertyName("meal_id")]
    public int MealId { get; set; }

    [JsonPropertyName("order_date")]
    public DateTime OrderDate { get; set; }

    // "ordered" oder "cancelled"
    [JsonPropertyName("status")]
    public string Status { get; set; } = "";

    // Gericht der Bestellung (liefert das Backend mit, sonst aus GET /menu ergänzt)
    [JsonPropertyName("meal")]
    public Meal? Meal { get; set; }

    public bool IsActive => Status == "ordered";
    public bool IsCancelled => Status == "cancelled";

    // Essenstag liegt heute oder in der Zukunft
    public bool IsUpcoming => Meal is not null && Meal.Date >= DateOnly.FromDateTime(DateTime.Today);

    // Stornieren nur bei aktiven, zukünftigen Bestellungen bis zur Bestellfrist der Kantine
    public bool ShowCancel => IsActive && IsUpcoming;
    public bool CanCancel => ShowCancel && !Meal!.IsDeadlinePassed;
    public string CancelText => CanCancel ? "Stornieren" : "Frist abgelaufen";
    public string CancelHint => Meal is null ? "" : $"Stornieren bis {Meal.OrderDeadline:ddd dd.MM. HH:mm} Uhr";

    public string MealName => Meal?.Name ?? $"Gericht #{MealId}";
    public string MealDateText => Meal?.Date.ToString("ddd, dd.MM.yyyy") ?? "–";
    public string OrderedAtText => OrderDate.ToString("dd.MM.yyyy HH:mm");
    public string StatusText => Status switch
    {
        "ordered" => "Bestellt",
        "cancelled" => "Storniert",
        _ => Status,
    };
    public Color StatusColor => Status switch
    {
        "ordered" when IsUpcoming => Color.FromArgb("#4CAF50"),
        "cancelled" => Color.FromArgb("#E57373"),
        _ => Colors.Gray,
    };
}

// Antwort von GET /canteen/orders
public sealed class MealOrderSummary
{
    [JsonPropertyName("meal_id")]
    public int MealId { get; set; }

    [JsonPropertyName("meal_name")]
    public string MealName { get; set; } = "";

    [JsonPropertyName("date")]
    public DateOnly Date { get; set; }

    [JsonPropertyName("ordered")]
    public int Ordered { get; set; }

    [JsonPropertyName("cancelled")]
    public int Cancelled { get; set; }

    public string DateText => Date.ToString("ddd, dd.MM.yyyy");
}

public sealed class OrderResult
{
    public bool Success { get; private init; }
    public string? Error { get; private init; }
    public Order? Order { get; private init; }

    public static OrderResult Ok(Order order) => new() { Success = true, Order = order };
    public static OrderResult Fail(string error) => new() { Success = false, Error = error };
}
