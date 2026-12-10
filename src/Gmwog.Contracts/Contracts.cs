namespace Gmwog.Contracts;

public record RegisterRequest(string Login, string Password, string ConfirmPassword);
public record LoginRequest(string Login, string Password);
public record Session(string Token, string Login, string Role);
public record Category(long Id, string Name);
public record CategoryInput(string Name);
public record Product(long Id, long CategoryId, string Category, string Name, string Description,
    long Price, string Photo, int Stock, int? PackSize, bool Enabled, double? Rating, int ReviewCount)
{
    public bool CanBuy => Enabled && Stock > 0;
}
public record ProductInput(long CategoryId, string Name, string Description, long Price, string Photo,
    int Stock, int? PackSize, bool Enabled);
public record PickupPoint(long Id, string Name, string Address, bool Enabled);
public record PickupInput(string Name, string Address, bool Enabled);
public record Review(long UserId, string Login, int Rating, string Comment, DateTimeOffset UpdatedAt);
public record ReviewInput(int Rating, string Comment);
public record QuantityInput(int Quantity);
public record CartLine(Product Product, int Quantity)
{
    public long Subtotal => Product.Price * Quantity;
}
public record Cart(List<CartLine> Lines, long Total);
public record Checkout(long? ProductId, int? Quantity, string Method, long? PickupPointId, string? Address);
public record OrderLine(long ProductId, string Name, int Quantity, long UnitPrice)
{
    public long Subtotal => Quantity * UnitPrice;
}
public record OrderSummary(long Id, string Login, DateTimeOffset CreatedAt, string Status, string Method,
    string Destination, long Total);
public record OrderDetails(OrderSummary Order, List<OrderLine> Lines);
public record StatusInput(string Status);

public static class OrderRules
{
    public const long DeliveryThreshold = 60_000;
    public const string Pickup = "Pickup";
    public const string Delivery = "Delivery";

    public static bool CanDeliver(long total) => total > DeliveryThreshold;

    public static IReadOnlyDictionary<string, string> Statuses { get; } = new Dictionary<string, string>
    {
        ["Placed"] = "Оформлен",
        ["Processing"] = "В обработке",
        ["Shipping"] = "Передан в доставку",
        ["Ready"] = "Готов к выдаче",
        ["Received"] = "Получен",
        ["Cancelled"] = "Отменён"
    };
}
