using Gmwog.Contracts;
using Gmwog.Data;
using Microsoft.Data.SqlClient;

namespace Gmwog.Api;

public sealed partial class MarketStore
{
    private const string ProductColumns = """
        SELECT p.id, p.category_id, c.name, p.name, p.description, p.price, p.photo,
               p.stock, p.pack_size, p.enabled, r.rating, COALESCE(r.reviews, 0)
        """;

    private const string ProductFrom = """
        FROM dbo.products p
        JOIN dbo.categories c ON c.id = p.category_id
        LEFT JOIN dbo.product_ratings r ON r.product_id = p.id
        """;

    private const string ProductSelect = ProductColumns + " " + ProductFrom;

    private static Product ReadProduct(SqlDataReader row) => new(
        row.GetInt64(0), row.GetInt64(1), row.GetString(2), row.GetString(3), row.GetString(4),
        row.GetInt64(5), row.GetString(6), row.GetInt32(7), row.IsDBNull(8) ? null : row.GetInt32(8),
        row.GetBoolean(9), row.IsDBNull(10) ? null : row.GetDouble(10), row.GetInt32(11));

    private static Product FindProduct(SqlConnection connection, long id, SqlTransaction? transaction = null) =>
        connection.Query(ProductSelect + " WHERE p.id = @id", ReadProduct, transaction, ("@id", id))
            .SingleOrDefault() ?? throw new MarketException("Товар не найден.", 404);

    public Product Product(long id)
    {
        using var connection = database.Open();
        return FindProduct(connection, id);
    }

    public List<Product> Products(string? search, long? categoryId, long? minPrice, long? maxPrice)
    {
        Check(search is null || search.Length <= 200, "Поиск должен содержать не больше 200 символов.");
        Check(minPrice is null or >= 0 && maxPrice is null or >= 0 &&
              (!minPrice.HasValue || !maxPrice.HasValue || minPrice <= maxPrice),
              "Проверьте диапазон цен.");
        using var connection = database.Open();
        return connection.Query(ProductSelect + """

            WHERE (@search = N'' OR CHARINDEX(@search, p.name COLLATE Cyrillic_General_100_CI_AS) > 0)
              AND (@category IS NULL OR p.category_id = @category)
              AND (@min IS NULL OR p.price >= @min)
              AND (@max IS NULL OR p.price <= @max)
            ORDER BY p.id
            """, ReadProduct, null, ("@search", search?.Trim() ?? ""), ("@category", categoryId),
            ("@min", minPrice), ("@max", maxPrice));
    }

    public List<Category> Categories()
    {
        using var connection = database.Open();
        return connection.Query("SELECT id, name FROM dbo.categories ORDER BY name",
            row => new Category(row.GetInt64(0), row.GetString(1)));
    }

    public List<PickupPoint> PickupPoints(bool includeDisabled)
    {
        using var connection = database.Open();
        return connection.Query("""
            SELECT id, name, address, enabled FROM dbo.pickup_points
            WHERE @all = 1 OR enabled = 1 ORDER BY name
            """, row => new PickupPoint(row.GetInt64(0), row.GetString(1), row.GetString(2), row.GetBoolean(3)),
            null, ("@all", includeDisabled));
    }

    public List<Review> Reviews(long productId)
    {
        using var connection = database.Open();
        FindProduct(connection, productId);
        return connection.Query("""
            SELECT u.id, u.login, r.rating, r.comment, r.updated_at
            FROM dbo.reviews r JOIN dbo.users u ON u.id = r.user_id
            WHERE r.product_id = @product ORDER BY r.updated_at DESC, u.id
            """, row => new Review(row.GetInt64(0), row.GetString(1), row.GetInt32(2),
                row.GetString(3), row.GetDateTimeOffset(4)), null, ("@product", productId));
    }

    public void SaveReview(long userId, long productId, ReviewInput input)
    {
        Check(input.Rating is >= 1 and <= 5, "Оценка должна быть от 1 до 5.");
        var comment = Required(input.Comment, "Отзыв", 2000);
        using var connection = database.Open();
        FindProduct(connection, productId);
        using var transaction = connection.BeginWrite();
        connection.Execute("""
            UPDATE dbo.reviews SET rating = @rating, comment = @comment, updated_at = @date
            WHERE user_id = @userId AND product_id = @product;
            IF @@ROWCOUNT = 0
                INSERT INTO dbo.reviews VALUES (@userId, @product, @rating, @comment, @date);
            """, transaction, ("@userId", userId), ("@product", productId), ("@rating", input.Rating),
            ("@comment", comment), ("@date", Now()));
        transaction.Commit();
    }

    public void RemoveReview(long productId, long userId)
    {
        using var connection = database.Open();
        connection.Execute("DELETE FROM dbo.reviews WHERE product_id = @product AND user_id = @userId",
            null, ("@product", productId), ("@userId", userId));
    }

    public Category SaveCategory(long? id, CategoryInput input)
    {
        var name = Required(input.Name, "Категория", 100);
        using var connection = database.Open();
        var key = name.ToUpperInvariant();
        using var transaction = connection.BeginWrite();
        Check(connection.Scalar("""
            SELECT id FROM dbo.categories WHERE name_key = @key AND (@id IS NULL OR id <> @id)
            """, transaction, ("@key", key), ("@id", id)) is null, "Категория уже существует.", 409);

        var sql = id is null
            ? "INSERT INTO dbo.categories(name, name_key) OUTPUT inserted.id VALUES (@name, @key)"
            : "UPDATE dbo.categories SET name = @name, name_key = @key OUTPUT inserted.id WHERE id = @id";
        var savedId = connection.Scalar(sql, transaction, ("@name", name), ("@key", key), ("@id", id))
            ?? throw new MarketException("Категория не найдена.", 404);
        transaction.Commit();
        return new Category((long)savedId, name);
    }

    public Product SaveProduct(long? id, ProductInput input)
    {
        var name = Required(input.Name, "Название", 120);
        var description = Required(input.Description, "Описание", 2000);
        var photo = Required(input.Photo, "Фотография", 120);
        Check(photo == Path.GetFileName(photo) && !photo.Contains('\\') && !photo.Contains('/') &&
              photo.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 &&
              new[] { ".jpg", ".jpeg", ".png" }.Contains(Path.GetExtension(photo), StringComparer.OrdinalIgnoreCase),
              "Укажите имя локальной фотографии JPG или PNG.");
        Check(input.Price is >= 1 and <= 1_000_000_000, "Цена должна быть от 0,01 до 10 000 000 ₽.");
        Check(input.Stock is >= 0 and <= 1_000_000 && input.PackSize is null or (>= 1 and <= 1_000_000),
            "Проверьте остаток и размер упаковки.");

        using var connection = database.Open();
        using var transaction = connection.BeginWrite();
        Check(connection.Scalar("SELECT id FROM dbo.categories WHERE id = @id", transaction,
            ("@id", input.CategoryId)) is not null, "Выберите существующую категорию.");
        var sql = id is null
            ? """
              INSERT INTO dbo.products(category_id, name, description, price, photo, stock, pack_size, enabled)
              OUTPUT inserted.id VALUES (@category, @name, @description, @price, @photo, @stock, @pack, @enabled)
              """
            : """
              UPDATE dbo.products SET category_id = @category, name = @name, description = @description,
                price = @price, photo = @photo, stock = @stock, pack_size = @pack, enabled = @enabled
              OUTPUT inserted.id WHERE id = @id
              """;
        var savedId = connection.Scalar(sql, transaction, ("@id", id), ("@category", input.CategoryId),
            ("@name", name), ("@description", description), ("@price", input.Price), ("@photo", photo),
            ("@stock", input.Stock), ("@pack", input.PackSize), ("@enabled", input.Enabled))
            ?? throw new MarketException("Товар не найден.", 404);
        var result = FindProduct(connection, (long)savedId, transaction);
        transaction.Commit();
        return result;
    }

    public PickupPoint SavePickup(long? id, PickupInput input)
    {
        var name = Required(input.Name, "Название ПВЗ", 120);
        var address = Required(input.Address, "Адрес ПВЗ", 300);
        using var connection = database.Open();
        var sql = id is null
            ? "INSERT INTO dbo.pickup_points(name, address, enabled) OUTPUT inserted.id VALUES (@name, @address, @enabled)"
            : "UPDATE dbo.pickup_points SET name = @name, address = @address, enabled = @enabled OUTPUT inserted.id WHERE id = @id";
        var savedId = connection.Scalar(sql, null, ("@id", id), ("@name", name),
            ("@address", address), ("@enabled", input.Enabled))
            ?? throw new MarketException("ПВЗ не найден.", 404);
        return new PickupPoint((long)savedId, name, address, input.Enabled);
    }
}
