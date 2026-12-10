using Gmwog.Contracts;
using Gmwog.Data;
using Microsoft.Data.Sqlite;

namespace Gmwog.Api;

public enum CartChange { Set, Add, MoveFavorite }

public sealed partial class MarketStore
{
    private static Cart ReadCart(SqliteConnection connection, long userId, SqliteTransaction? transaction = null)
    {
        var lines = connection.Query(ProductColumns + ", i.quantity " + ProductFrom + """

            JOIN cart_items i ON i.product_id = p.id
            WHERE i.user_id = $user ORDER BY p.id
            """, row => new CartLine(ReadProduct(row), row.GetInt32(12)), transaction, ("$user", userId));
        return new Cart(lines, lines.Sum(line => line.Subtotal));
    }

    public Cart GetCart(long userId)
    {
        using var connection = database.Open();
        return ReadCart(connection, userId);
    }

    private static void CheckStock(Product product, int quantity) =>
        Check(quantity is > 0 and <= 1_000_000 && product.Enabled && product.Stock >= quantity,
            $"«{product.Name}»: товар недоступен или остатка не хватает (на складе {product.Stock}).", 409);

    public Cart ChangeCart(long userId, long productId, int quantity, CartChange change)
    {
        Check(quantity is >= 0 and <= 1_000_000 && (change == CartChange.Set || quantity > 0),
            "Укажите допустимое количество.");
        using var connection = database.Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        if (change == CartChange.MoveFavorite)
            Check(connection.Scalar("SELECT 1 FROM favorites WHERE user_id = $user AND product_id = $product",
                transaction, ("$user", userId), ("$product", productId)) is not null,
                "Товара больше нет в избранном.", 404);

        if (change != CartChange.Set)
            quantity += (int)(long)(connection.Scalar("""
                SELECT quantity FROM cart_items WHERE user_id = $user AND product_id = $product
                """, transaction, ("$user", userId), ("$product", productId)) ?? 0L);
        if (quantity == 0)
            connection.Execute("DELETE FROM cart_items WHERE user_id = $user AND product_id = $product",
                transaction, ("$user", userId), ("$product", productId));
        else
        {
            CheckStock(FindProduct(connection, productId, transaction), quantity);
            connection.Execute("""
                INSERT INTO cart_items VALUES ($user, $product, $quantity)
                ON CONFLICT(user_id, product_id) DO UPDATE SET quantity = excluded.quantity
                """, transaction, ("$user", userId), ("$product", productId), ("$quantity", quantity));
        }
        if (change == CartChange.MoveFavorite)
            connection.Execute("DELETE FROM favorites WHERE user_id = $user AND product_id = $product",
                transaction, ("$user", userId), ("$product", productId));
        var cart = ReadCart(connection, userId, transaction);
        transaction.Commit();
        return cart;
    }

    public List<Product> Favorites(long userId)
    {
        using var connection = database.Open();
        return connection.Query(ProductSelect + """

            JOIN favorites f ON f.product_id = p.id WHERE f.user_id = $user ORDER BY p.id
            """, ReadProduct, null, ("$user", userId));
    }

    public void ChangeFavorite(long userId, long productId, bool add)
    {
        using var connection = database.Open();
        if (add)
            FindProduct(connection, productId);
        var sql = add
            ? "INSERT INTO favorites VALUES ($user, $product) ON CONFLICT DO NOTHING"
            : "DELETE FROM favorites WHERE user_id = $user AND product_id = $product";
        connection.Execute(sql, null, ("$user", userId), ("$product", productId));
    }

    public OrderDetails CreateOrder(long userId, Checkout input)
    {
        using var connection = database.Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        var cart = input.ProductId is long productId
            ? new List<CartLine> { new(FindProduct(connection, productId, transaction), input.Quantity ?? 0) }
            : ReadCart(connection, userId, transaction).Lines;
        Check(cart.Count > 0, "Корзина пуста.");
        foreach (var line in cart)
            CheckStock(line.Product, line.Quantity);
        var total = cart.Sum(line => line.Subtotal);

        Check(input.Method is OrderRules.Delivery or OrderRules.Pickup, "Выберите способ получения.");
        var orderId = (long)connection.Scalar("""
            INSERT INTO orders(user_id, created_at, status) VALUES ($user, $date, 'Placed') RETURNING id
            """, transaction, ("$user", userId), ("$date", Now()))!;

        if (input.Method == OrderRules.Delivery)
        {
            Check(OrderRules.CanDeliver(total), "Доставка доступна при сумме заказа больше 600 ₽.");
            var address = Required(input.Address, "Адрес доставки", 300);
            connection.Execute("INSERT INTO order_delivery VALUES ($order, $address)", transaction,
                ("$order", orderId), ("$address", address));
        }
        else
        {
            var inserted = connection.Execute("""
                INSERT INTO order_pickup
                SELECT $order, id, name, address FROM pickup_points WHERE id = $point AND enabled
                """, transaction, ("$order", orderId), ("$point", input.PickupPointId));
            Check(inserted == 1, "Выберите действующий ПВЗ.");
        }

        foreach (var line in cart)
        {
            connection.Execute("UPDATE products SET stock = stock - $quantity WHERE id = $id", transaction,
                ("$quantity", line.Quantity), ("$id", line.Product.Id));
            connection.Execute("INSERT INTO order_lines VALUES ($order, $product, $name, $quantity, $price)",
                transaction, ("$order", orderId), ("$product", line.Product.Id), ("$name", line.Product.Name),
                ("$quantity", line.Quantity), ("$price", line.Product.Price));
        }
        if (input.ProductId is null)
            connection.Execute("DELETE FROM cart_items WHERE user_id = $user", transaction, ("$user", userId));

        var order = ReadOrder(connection, orderId, userId, transaction);
        transaction.Commit();
        return order;
    }

    private const string OrderSelect = """
        SELECT o.id, u.login, o.created_at, o.status,
            CASE WHEN d.order_id IS NULL THEN 'Pickup' ELSE 'Delivery' END,
            COALESCE(d.address, p.name_at_purchase || ' · ' || p.address_at_purchase), t.total
        FROM orders o
        JOIN users u ON u.id = o.user_id
        JOIN order_totals t ON t.order_id = o.id
        LEFT JOIN order_delivery d ON d.order_id = o.id
        LEFT JOIN order_pickup p ON p.order_id = o.id
        """;

    private static OrderSummary ReadSummary(SqliteDataReader row) => new(row.GetInt64(0), row.GetString(1),
        DateTimeOffset.Parse(row.GetString(2)), row.GetString(3), row.GetString(4), row.GetString(5), row.GetInt64(6));

    public List<OrderSummary> Orders(long? userId, bool oldest)
    {
        using var connection = database.Open();
        var sort = oldest ? "ASC" : "DESC";
        return connection.Query(OrderSelect + $" WHERE ($user IS NULL OR o.user_id = $user) ORDER BY o.created_at {sort}, o.id {sort}",
            ReadSummary, null, ("$user", userId));
    }

    public OrderDetails Order(long id, long? userId)
    {
        using var connection = database.Open();
        return ReadOrder(connection, id, userId);
    }

    private static OrderDetails ReadOrder(SqliteConnection connection, long id, long? userId,
        SqliteTransaction? transaction = null)
    {
        var summary = connection.Query(OrderSelect + " WHERE o.id = $id AND ($user IS NULL OR o.user_id = $user)",
            ReadSummary, transaction, ("$id", id), ("$user", userId)).SingleOrDefault()
            ?? throw new MarketException("Заказ не найден.", 404);
        var lines = connection.Query("""
            SELECT product_id, name_at_purchase, quantity, price_at_purchase
            FROM order_lines WHERE order_id = $id ORDER BY product_id
            """, row => new OrderLine(row.GetInt64(0), row.GetString(1), row.GetInt32(2), row.GetInt64(3)),
            transaction, ("$id", id));
        return new OrderDetails(summary, lines);
    }

    public OrderDetails ChangeStatus(long id, string status)
    {
        Check(status is not null && OrderRules.Statuses.ContainsKey(status), "Неизвестный статус заказа.");
        using var connection = database.Open();
        using var transaction = connection.BeginTransaction();
        Check(connection.Execute("UPDATE orders SET status = $status WHERE id = $id",
            transaction, ("$status", status), ("$id", id)) == 1, "Заказ не найден.", 404);
        var order = ReadOrder(connection, id, null, transaction);
        transaction.Commit();
        return order;
    }
}
