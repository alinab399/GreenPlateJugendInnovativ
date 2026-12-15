namespace GreenPlate;

// Bestellungen und Speiseplan.
// ACHTUNG: Das Backend ist noch nicht fertig – bis dahin arbeitet dieser Service
// mit Dummy-Daten im Arbeitsspeicher. Später werden die Methoden durch
// HTTP-Aufrufe über ApiClient ersetzt (z.B. GET /menu, POST /orders, GET /orders).
// Die Signaturen sind bereits async, damit sich die Seiten dann nicht ändern müssen.
public static class OrderService
{
    private static readonly object Lock = new();
    private static readonly List<Dish> Dishes = new();
    private static readonly List<Order> Orders = new();
    private static int _nextOrderId = 1;

    // Wird bei jeder neuen Bestellung ausgelöst -> Küchenansicht aktualisiert sich sofort.
    // Später: auslösen, wenn das Backend per WebSocket/SignalR eine neue Bestellung meldet.
    public static event EventHandler<Order>? OrderPlaced;

    static OrderService()
    {
        SeedDummyData();
    }

    // Bestellt werden kann immer nur für die nächste Woche (Mo–Fr), nicht für die aktuelle.
    public static IReadOnlyList<DateOnly> GetOrderableDays()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        int daysSinceMonday = ((int)today.DayOfWeek + 6) % 7; // Mo = 0 … So = 6
        var nextMonday = today.AddDays(7 - daysSinceMonday);
        return Enumerable.Range(0, 5).Select(nextMonday.AddDays).ToList();
    }

    public static bool IsOrderable(DateOnly date) => GetOrderableDays().Contains(date);

    // Später: GET /menu?date=yyyy-MM-dd
    public static Task<IReadOnlyList<Dish>> GetDishesAsync(DateOnly date)
    {
        lock (Lock)
        {
            IReadOnlyList<Dish> result = Dishes.Where(d => d.Date == date).ToList();
            return Task.FromResult(result);
        }
    }

    // Später: GET /orders/me
    public static Task<IReadOnlyList<Order>> GetOrdersOfStudentAsync(string email)
    {
        lock (Lock)
        {
            IReadOnlyList<Order> result = Orders
                .Where(o => string.Equals(o.StudentEmail, email, StringComparison.OrdinalIgnoreCase))
                .OrderBy(o => o.MealDate)
                .ToList();
            return Task.FromResult(result);
        }
    }

    // Später: GET /orders (nur Rolle "canteen")
    public static Task<IReadOnlyList<Order>> GetAllOrdersAsync()
    {
        lock (Lock)
        {
            IReadOnlyList<Order> result = Orders
                .OrderBy(o => o.MealDate)
                .ThenBy(o => o.OrderedAt)
                .ToList();
            return Task.FromResult(result);
        }
    }

    // Später: POST /orders { dish_id }
    // Das Backend muss die Doppelbestellung ebenfalls prüfen (z.B. 409 Conflict).
    public static Task<OrderResult> PlaceOrderAsync(string studentEmail, string studentName, Dish dish)
    {
        Order order;

        lock (Lock)
        {
            var current = Dishes.FirstOrDefault(d => d.Id == dish.Id);
            if (current is null || !current.IsAvailable)
                return Task.FromResult(OrderResult.Fail("Dieses Gericht ist nicht mehr verfügbar."));

            if (!IsOrderable(current.Date))
                return Task.FromResult(OrderResult.Fail("Bestellungen sind nur für die nächste Woche möglich."));

            bool alreadyOrdered = Orders.Any(o =>
                o.MealDate == current.Date &&
                string.Equals(o.StudentEmail, studentEmail, StringComparison.OrdinalIgnoreCase));
            if (alreadyOrdered)
                return Task.FromResult(OrderResult.Fail(
                    $"Du hast für {current.Date:dddd, dd.MM.yyyy} bereits ein Gericht bestellt."));

            order = new Order
            {
                Id = _nextOrderId++,
                StudentEmail = studentEmail,
                StudentName = studentName,
                DishId = current.Id,
                DishName = current.Name,
                MealDate = current.Date,
                OrderedAt = DateTime.Now,
            };
            Orders.Add(order);
            current.RemainingPortions--;
        }

        OrderPlaced?.Invoke(null, order);
        return Task.FromResult(OrderResult.Ok(order));
    }

    // Aus "max.mustermann@schule.at" wird "Max Mustermann".
    // Später liefert das Backend den echten Namen über GET /me.
    public static string NameFromEmail(string email)
    {
        var local = email.Split('@')[0];
        var parts = local.Split('.', '_', '-')
            .Where(p => p.Length > 0)
            .Select(p => char.ToUpper(p[0]) + p[1..]);
        var name = string.Join(" ", parts);
        return string.IsNullOrWhiteSpace(name) ? email : name;
    }

    // ---------- Dummy-Daten ----------

    private static void SeedDummyData()
    {
        var menu = new (string Name, string Description, bool Vegetarian)[]
        {
            ("Gemüselasagne", "mit Blattsalat", true),
            ("Wiener Schnitzel", "mit Petersilkartoffeln", false),
            ("Linsencurry", "mit Basmatireis", true),
            ("Hühnerreis", "mit Erbsen und Karotten", false),
            ("Käsespätzle", "mit Röstzwiebeln", true),
            ("Spaghetti Bolognese", "mit Parmesan", false),
            ("Gemüsestrudel", "mit Kräuterdip", true),
            ("Fischstäbchen", "mit Kartoffelpüree", false),
            ("Kürbisrisotto", "mit Kürbiskernen", true),
            ("Rindsgulasch", "mit Semmelknödel", false),
        };

        int id = 1;
        int i = 0;
        foreach (var day in GetOrderableDays())
        {
            // pro Tag 3 Gerichte, eines davon ist ausverkauft (zum Testen)
            for (int n = 0; n < 3; n++)
            {
                var m = menu[(i + n) % menu.Length];
                Dishes.Add(new Dish
                {
                    Id = id++,
                    Date = day,
                    Name = m.Name,
                    Description = m.Description,
                    IsVegetarian = m.Vegetarian,
                    Price = m.Vegetarian ? 4.50m : 5.20m,
                    RemainingPortions = n == 2 && i % 2 == 1 ? 0 : 20 + n * 5,
                });
            }
            i += 2;
        }

        // ein paar Beispielbestellungen anderer Schüler/innen für die Küchenansicht
        var monday = Dishes.Where(d => d.Date == GetOrderableDays()[0]).ToList();
        var tuesday = Dishes.Where(d => d.Date == GetOrderableDays()[1]).ToList();
        AddDummyOrder("anna.huber@schule.at", monday[0], DateTime.Now.AddHours(-20));
        AddDummyOrder("lukas.gruber@schule.at", monday[1], DateTime.Now.AddHours(-5));
        AddDummyOrder("sophie.wagner@schule.at", tuesday[0], DateTime.Now.AddMinutes(-42));
    }

    private static void AddDummyOrder(string email, Dish dish, DateTime orderedAt)
    {
        Orders.Add(new Order
        {
            Id = _nextOrderId++,
            StudentEmail = email,
            StudentName = NameFromEmail(email),
            DishId = dish.Id,
            DishName = dish.Name,
            MealDate = dish.Date,
            OrderedAt = orderedAt,
        });
        dish.RemainingPortions--;
    }
}

public sealed class Dish
{
    public int Id { get; set; }
    public DateOnly Date { get; set; }
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public bool IsVegetarian { get; set; }
    public decimal Price { get; set; }
    public int RemainingPortions { get; set; }

    public bool IsAvailable => RemainingPortions > 0;
    public string PriceText => $"{Price:0.00} €";
    public string TypeText => IsVegetarian ? "vegetarisch" : "mit Fleisch/Fisch";
}

public sealed class Order
{
    public int Id { get; set; }
    public string StudentEmail { get; set; } = "";
    public string StudentName { get; set; } = "";
    public int DishId { get; set; }
    public string DishName { get; set; } = "";
    public DateOnly MealDate { get; set; }
    public DateTime OrderedAt { get; set; }

    public string MealDateText => MealDate.ToString("ddd, dd.MM.yyyy");
    public string OrderedAtText => OrderedAt.ToString("dd.MM.yyyy HH:mm:ss");
}

public sealed class OrderResult
{
    public bool Success { get; private init; }
    public string? Error { get; private init; }
    public Order? Order { get; private init; }

    public static OrderResult Ok(Order order) => new() { Success = true, Order = order };
    public static OrderResult Fail(string error) => new() { Success = false, Error = error };
}
