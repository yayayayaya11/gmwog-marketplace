using Gmwog.Contracts;
using Gmwog.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Gmwog.Api;

public sealed class MarketException(string message, int status = 400) : Exception(message)
{
    public int Status { get; } = status;
}

public sealed partial class MarketStore(MarketDatabase database, IPasswordHasher<string> hasher)
{
    private static string Required(string? value, string field, int max)
    {
        var text = value?.Trim();
        if (string.IsNullOrEmpty(text) || text.Length > max)
            throw new MarketException($"Поле «{field}» должно содержать от 1 до {max} символов.");
        return text;
    }

    private static void Check(bool condition, string message, int status = 400)
    {
        if (!condition)
            throw new MarketException(message, status);
    }

    internal static string Now() => DateTimeOffset.UtcNow.ToString("O");
    internal static string HashToken(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private static string ValidateLogin(string? login)
    {
        var value = login?.Trim() ?? "";
        Check(Regex.IsMatch(value, @"\A[A-Za-z0-9_.-]{3,32}\z"),
            "Логин: от 3 до 32 латинских букв, цифр или знаков _ . -");
        return value;
    }

    private static void ValidatePassword(string? password) =>
        Check(password is { Length: >= 8 and <= 128 }, "Пароль должен содержать от 8 до 128 символов.");

    public void Register(RegisterRequest request)
    {
        var login = ValidateLogin(request.Login);
        ValidatePassword(request.Password);
        Check(request.Password == request.ConfirmPassword, "Пароли не совпадают.");
        using var connection = database.Open();
        var changed = connection.Execute("""
            INSERT INTO users(login, password_hash, role) VALUES ($login, $hash, 'Customer')
            ON CONFLICT(login) DO NOTHING
            """, null, ("$login", login), ("$hash", hasher.HashPassword(login, request.Password)));
        Check(changed == 1, "Этот логин уже занят.", 409);
    }

    public Session Login(LoginRequest request)
    {
        var login = ValidateLogin(request.Login);
        ValidatePassword(request.Password);
        using var connection = database.Open();
        var user = connection.Query("""
            SELECT id, login, password_hash, role FROM users WHERE login = $login
            """, row => new { Id = row.GetInt64(0), Login = row.GetString(1), Hash = row.GetString(2),
                Role = row.GetString(3) }, null, ("$login", login)).SingleOrDefault();
        if (user is null || hasher.VerifyHashedPassword(user.Login, user.Hash, request.Password)
                == PasswordVerificationResult.Failed)
            throw new MarketException("Неверный логин или пароль.", 401);

        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        using var transaction = connection.BeginTransaction();
        connection.Execute("DELETE FROM sessions WHERE expires_at <= $now", transaction, ("$now", Now()));
        connection.Execute("INSERT INTO sessions VALUES ($token, $user, $expires)", transaction,
            ("$token", HashToken(token)), ("$user", user.Id),
            ("$expires", DateTimeOffset.UtcNow.AddHours(12).ToString("O")));
        transaction.Commit();
        return new Session(token, user.Login, user.Role);
    }

    public void Logout(string token)
    {
        using var connection = database.Open();
        connection.Execute("DELETE FROM sessions WHERE token_hash = $token", null, ("$token", HashToken(token)));
    }

    public void Seed(string? adminLogin, string? adminPassword)
    {
        using var connection = database.Open();
        using var transaction = connection.BeginTransaction();
        if (connection.Scalar("SELECT 1 FROM categories LIMIT 1", transaction) is null)
        {
            connection.Execute("""
                INSERT INTO categories VALUES (1,'Посуда','ПОСУДА'), (2,'Текстиль','ТЕКСТИЛЬ'), (3,'В дорогу','В ДОРОГУ');
                INSERT INTO products VALUES
                  (1,1,'Керамическая кружка','Глазурованная кружка шалфейного цвета. Объём 350 мл.',52000,'mug.png',14,NULL,1),
                  (2,2,'Кухонные полотенца','Мягкий лён натуральных оттенков. Размер 45 × 65 см.',60000,'towels.png',9,3,1),
                  (3,3,'Термобутылка','Бутылка из нержавеющей стали с двойными стенками. Объём 500 мл.',129000,'bottle.png',4,NULL,1);
                INSERT INTO pickup_points VALUES
                  (1,'Арбат','Москва, ул. Арбат, 12',1), (2,'Сокол','Москва, Ленинградский проспект, 74',1);
                """, transaction);
        }

        if (adminLogin is not null || adminPassword is not null)
        {
            var login = ValidateLogin(adminLogin);
            ValidatePassword(adminPassword);
            var role = connection.Scalar("SELECT role FROM users WHERE login = $login", transaction, ("$login", login));
            Check(role is null or "Admin", "Логин администратора занят покупателем.");
            connection.Execute("""
                INSERT INTO users(login, password_hash, role) VALUES ($login, $hash, 'Admin')
                ON CONFLICT(login) DO UPDATE SET password_hash = excluded.password_hash
                """, transaction, ("$login", login), ("$hash", hasher.HashPassword(login, adminPassword!)));
        }
        transaction.Commit();
    }
}
