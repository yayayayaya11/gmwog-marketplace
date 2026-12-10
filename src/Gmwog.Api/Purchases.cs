using Gmwog.Contracts;
using Gmwog.Data;
using Microsoft.Data.SqlClient;

namespace Gmwog.Api;

public enum CartChange { Set, Add, MoveFavorite }

public sealed partial class MarketStore
{
    private static Cart ReadCart(SqlConnection connection, long userId, SqlTransaction? transaction = null)
    {
        var lines = connection.Query(ProductColumns + ", i.quantity " + ProductFrom + """

            JOIN dbo.cart_items i ON i.product_id = p.id
            WHERE i.user_id = @userId ORDER BY p.id
            """, row => new CartLine(ReadProduct(row), row.GetInt32(12)), transaction, ("@userId", userId));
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
        using var transaction = connection.BeginWrite();
        if (change == CartChange.MoveFavorite)
            Check(connection.Scalar("SELECT 1 FROM dbo.favorites WHERE user_id = @userId AND product_id = @product",
                transaction, ("@userId", userId), ("@product", productId)) is not null,
                "Товара больше нет в избранном.", 404);

        if (change != CartChange.Set)
            quantity += (int)(connection.Scalar("""
                SELECT quantity FROM dbo.cart_items WHERE user_id = @userId AND product_id = @product
                """, transaction, ("@userId", userId), ("@product", productId)) ?? 0);
        if (quantity == 0)
            connection.Execute("DELETE FROM dbo.cart_items WHERE user_id = @userId AND product_id = @product",
                transaction, ("@userId", userId), ("@product", productId));
        else
        {
            CheckStock(FindProduct(connection, productId, transaction), quantity);
            connection.Execute("""
                UPDATE dbo.cart_items SET quantity = @quantity WHERE user_id = @userId AND product_id = @product;
                IF @@ROWCOUNT = 0
                    INSERT INTO dbo.cart_items VALUES (@userId, @product, @quantity);
                """, transaction, ("@userId", userId), ("@product", productId), ("@quantity", quantity));
        }
        if (change == CartChange.MoveFavorite)
            connection.Execute("DELETE FROM dbo.favorites WHERE user_id = @userId AND product_id = @product",
                transaction, ("@userId", userId), ("@product", productId));
        var cart = ReadCart(connection, userId, transaction);
        transaction.Commit();
        return cart;
    }

    public List<Product> Favorites(long userId)
    {
        using var connection = database.Open();
        return connection.Query(ProductSelect + """

            JOIN dbo.favorites f ON f.product_id = p.id WHERE f.user_id = @userId ORDER BY p.id
            """, ReadProduct, null, ("@userId", userId));
    }

    public void ChangeFavorite(long userId, long productId, bool add)
    {
        using var connection = database.Open();
        if (add)
            FindProduct(connection, productId);
        using var transaction = connection.BeginWrite();
        var sql = add
            ? """
              INSERT INTO dbo.favorites
              SELECT @userId, @product
              WHERE NOT EXISTS (SELECT 1 FROM dbo.favorites WHERE user_id = @userId AND product_id = @product)
              """
            : "DELETE FROM dbo.favorites WHERE user_id = @userId AND product_id = @product";
        connection.Execute(sql, transaction, ("@userId", userId), ("@product", productId));
        transaction.Commit();
    }

    public OrderDetails CreateOrder(long userId, Checkout input)
    {
        using var connection = database.Open();
        using var transaction = connection.BeginWrite();
        var cart = input.ProductId is long productId
            ? new List<CartLine> { new(FindProduct(connection, productId, transaction), input.Quantity ?? 0) }
            : ReadCart(connection, userId, transaction).Lines;
        Check(cart.Count > 0, "Корзина пуста.");
        foreach (var line in cart)
            CheckStock(line.Product, line.Quantity);
        var total = cart.Sum(line => line.Subtotal);

        Check(input.Method is OrderRules.Delivery or OrderRules.Pickup, "Выберите способ получения.");
        var orderId = (long)connection.Scalar("""
            INSERT INTO dbo.orders(user_id, created_at, status) OUTPUT inserted.id VALUES (@userId, @date, 'Placed')
            """, transaction, ("@userId", userId), ("@date", Now()))!;

        if (input.Method == OrderRules.Delivery)
        {
            Check(OrderRules.CanDeliver(total), "Доставка доступна при сумме заказа больше 600 ₽.");
            var address = Required(input.Address, "Адрес доставки", 300);
            connection.Execute("INSERT INTO dbo.order_delivery VALUES (@order, @address)", transaction,
                ("@order", orderId), ("@address", address));
        }
        else
        {
            var inserted = connection.Execute("""
                INSERT INTO dbo.order_pickup
                SELECT @order, id, name, address FROM dbo.pickup_points WHERE id = @point AND enabled = 1
                """, transaction, ("@order", orderId), ("@point", input.PickupPointId));
            Check(inserted == 1, "Выберите действующий ПВЗ.");
        }

        foreach (var line in cart)
        {
            var updated = connection.Execute("""
                UPDATE dbo.products SET stock = stock - @quantity
                WHERE id = @id AND enabled = 1 AND stock >= @quantity
                """, transaction, ("@quantity", line.Quantity), ("@id", line.Product.Id));
            Check(updated == 1, $"Остаток товара «{line.Product.Name}» изменился. Обновите заказ.", 409);
            connection.Execute("INSERT INTO dbo.order_lines VALUES (@order, @product, @name, @quantity, @price)",
                transaction, ("@order", orderId), ("@product", line.Product.Id), ("@name", line.Product.Name),
                ("@quantity", line.Quantity), ("@price", line.Product.Price));
        }
        if (input.ProductId is null)
            connection.Execute("DELETE FROM dbo.cart_items WHERE user_id = @userId", transaction, ("@userId", userId));

        var order = ReadOrder(connection, orderId, userId, transaction);
        transaction.Commit();
        return order;
    }

    private const string OrderSelect = """
        SELECT o.id, u.login, o.created_at, o.status,
            CASE WHEN d.order_id IS NULL THEN 'Pickup' ELSE 'Delivery' END,
            COALESCE(d.address, p.name_at_purchase + N' · ' + p.address_at_purchase), t.total
        FROM dbo.orders o
        JOIN dbo.users u ON u.id = o.user_id
        JOIN dbo.order_totals t ON t.order_id = o.id
        LEFT JOIN dbo.order_delivery d ON d.order_id = o.id
        LEFT JOIN dbo.order_pickup p ON p.order_id = o.id
        """;

    private static OrderSummary ReadSummary(SqlDataReader row) => new(row.GetInt64(0), row.GetString(1),
        row.GetDateTimeOffset(2), row.GetString(3), row.GetString(4), row.GetString(5), row.GetInt64(6));

    public List<OrderSummary> Orders(long? userId, bool oldest)
    {
        using var connection = database.Open();
        var sort = oldest ? "ASC" : "DESC";
        return connection.Query(OrderSelect + $" WHERE (@userId IS NULL OR o.user_id = @userId) ORDER BY o.created_at {sort}, o.id {sort}",
            ReadSummary, null, ("@userId", userId));
    }

    public OrderDetails Order(long id, long? userId)
    {
        using var connection = database.Open();
        return ReadOrder(connection, id, userId);
    }

    private static OrderDetails ReadOrder(SqlConnection connection, long id, long? userId,
        SqlTransaction? transaction = null)
    {
        var summary = connection.Query(OrderSelect + " WHERE o.id = @id AND (@userId IS NULL OR o.user_id = @userId)",
            ReadSummary, transaction, ("@id", id), ("@userId", userId)).SingleOrDefault()
            ?? throw new MarketException("Заказ не найден.", 404);
        var lines = connection.Query("""
            SELECT product_id, name_at_purchase, quantity, price_at_purchase
            FROM dbo.order_lines WHERE order_id = @id ORDER BY product_id
            """, row => new OrderLine(row.GetInt64(0), row.GetString(1), row.GetInt32(2), row.GetInt64(3)),
            transaction, ("@id", id));
        return new OrderDetails(summary, lines);
    }

    public OrderDetails ChangeStatus(long id, string status)
    {
        Check(status is not null && OrderRules.Statuses.ContainsKey(status), "Неизвестный статус заказа.");
        using var connection = database.Open();
        using var transaction = connection.BeginTransaction();
        Check(connection.Execute("UPDATE dbo.orders SET status = @status WHERE id = @id",
            transaction, ("@status", status), ("@id", id)) == 1, "Заказ не найден.", 404);
        var order = ReadOrder(connection, id, null, transaction);
        transaction.Commit();
        return order;
    }
}
