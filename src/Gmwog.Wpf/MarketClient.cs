using Gmwog.Contracts;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace Gmwog.Wpf;

internal sealed class MarketClient
{
    private readonly HttpClient http = new()
    {
        BaseAddress = new Uri(Environment.GetEnvironmentVariable("GMWOG_API_URL") ?? "http://127.0.0.1:5134/"),
        Timeout = TimeSpan.FromSeconds(15)
    };

    public Session? Session { get; set; }
    public Task<T> Get<T>(string path) => Send<T>(HttpMethod.Get, path);
    public Task<T> Post<T>(string path, object? body = null) => Send<T>(HttpMethod.Post, path, body);

    public async Task<T> Send<T>(HttpMethod method, string path, object? body = null)
    {
        using var request = new HttpRequestMessage(method, path);
        if (body is not null)
            request.Content = JsonContent.Create(body);
        if (Session is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Session.Token);

        using var response = await http.SendAsync(request);
        if (response.IsSuccessStatusCode)
        {
            if (response.StatusCode == HttpStatusCode.NoContent)
                return default!;
            return (await response.Content.ReadFromJsonAsync<T>())!;
        }

        string? detail = null;
        if (response.Content.Headers.ContentType?.MediaType?.EndsWith("json", StringComparison.Ordinal) == true)
        {
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            if (json.RootElement.TryGetProperty("detail", out var message))
                detail = message.GetString();
        }

        if (response.StatusCode == HttpStatusCode.Unauthorized && Session is not null)
        {
            Session = null;
            throw new MarketMessage("Сессия истекла. Войдите снова.");
        }

        throw new MarketMessage(detail ?? (response.StatusCode switch
        {
            HttpStatusCode.Forbidden => "Для этого действия не хватает прав.",
            HttpStatusCode.Unauthorized => "Войдите в аккаунт.",
            HttpStatusCode.BadRequest => "Проверьте введённые данные.",
            _ => $"Сервер вернул ошибку {(int)response.StatusCode}."
        }));
    }
}

internal sealed class MarketMessage(string message) : Exception(message);
