using Gmwog.Contracts;
using Gmwog.Data;
using Microsoft.AspNetCore.Identity;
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

    internal static DateTimeOffset Now() => DateTimeOffset.UtcNow;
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
        var hash = hasher.HashPassword(login, request.Password);
        using var connection = database.Open();
        var changed = connection.Execute("""
            INSERT INTO dbo.users(login, password_hash, role)
            SELECT @login, @hash, 'Customer'
            WHERE NOT EXISTS (SELECT 1 FROM dbo.users WITH (UPDLOCK, HOLDLOCK) WHERE login = @login)
            """, null, ("@login", login), ("@hash", hash));
        Check(changed == 1, "Этот логин уже занят.", 409);
    }

    public Session Login(LoginRequest request)
    {
        var login = ValidateLogin(request.Login);
        ValidatePassword(request.Password);
        using var connection = database.Open();
        var user = connection.Query("""
            SELECT id, login, password_hash, role FROM dbo.users WHERE login = @login
            """, row => new { Id = row.GetInt64(0), Login = row.GetString(1), Hash = row.GetString(2),
                Role = row.GetString(3) }, null, ("@login", login)).SingleOrDefault();
        if (user is null || hasher.VerifyHashedPassword(user.Login, user.Hash, request.Password)
                == PasswordVerificationResult.Failed)
            throw new MarketException("Неверный логин или пароль.", 401);

        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        using var transaction = connection.BeginTransaction();
        connection.Execute("DELETE FROM dbo.sessions WHERE expires_at <= @now", transaction, ("@now", Now()));
        connection.Execute("INSERT INTO dbo.sessions VALUES (@token, @userId, @expires)", transaction,
            ("@token", HashToken(token)), ("@userId", user.Id), ("@expires", Now().AddHours(12)));
        transaction.Commit();
        return new Session(token, user.Login, user.Role);
    }

    public void Logout(string token)
    {
        using var connection = database.Open();
        connection.Execute("DELETE FROM dbo.sessions WHERE token_hash = @token", null, ("@token", HashToken(token)));
    }

    public void SeedAdmin(string? adminLogin, string? adminPassword)
    {
        if (adminLogin is null && adminPassword is null)
            return;

        var login = ValidateLogin(adminLogin);
        ValidatePassword(adminPassword);
        var hash = hasher.HashPassword(login, adminPassword!);
        using var connection = database.Open();
        using var transaction = connection.BeginWrite();
        var role = connection.Scalar("SELECT role FROM dbo.users WITH (UPDLOCK, HOLDLOCK) WHERE login = @login",
            transaction, ("@login", login));
        Check(role is null or "Admin", "Логин администратора занят покупателем.");
        connection.Execute("""
            IF EXISTS (SELECT 1 FROM dbo.users WHERE login = @login)
                UPDATE dbo.users SET password_hash = @hash WHERE login = @login;
            ELSE
                INSERT INTO dbo.users(login, password_hash, role) VALUES (@login, @hash, 'Admin');
            """, transaction, ("@login", login), ("@hash", hash));
        transaction.Commit();
    }
}
