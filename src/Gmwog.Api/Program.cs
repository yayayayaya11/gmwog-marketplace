using Gmwog.Api;
using Gmwog.Data;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.AspNetCore.Identity;
using System.Text.Encodings.Web;
using System.Text.Unicode;

var builder = WebApplication.CreateBuilder(args);
if (string.IsNullOrWhiteSpace(builder.Configuration["urls"]))
    builder.WebHost.UseUrls("http://127.0.0.1:5134");
var connectionString = builder.Configuration.GetConnectionString("Gmwog")
    ?? @"Server=lpc:.\SQLEXPRESS;Database=GmwogMarket;Integrated Security=true;Encrypt=true;TrustServerCertificate=true";
var database = new MarketDatabase(connectionString);
database.Initialize();
builder.Services.AddSingleton(database);
builder.Services.AddSingleton<MarketStore>();
builder.Services.AddSingleton<IPasswordHasher<string>, PasswordHasher<string>>();
builder.Services.Configure<JsonOptions>(options =>
    options.SerializerOptions.Encoder = JavaScriptEncoder.Create(UnicodeRanges.All));
builder.Services.AddAuthentication("Session")
    .AddScheme<AuthenticationSchemeOptions, SessionAuthentication>("Session", _ => { });
builder.Services.AddAuthorizationBuilder()
    .AddPolicy("Customer", policy => policy.RequireRole("Customer"))
    .AddPolicy("Admin", policy => policy.RequireRole("Admin"));

var app = builder.Build();
app.Services.GetRequiredService<MarketStore>().SeedAdmin(
    builder.Configuration["GMWOG_ADMIN_LOGIN"], builder.Configuration["GMWOG_ADMIN_PASSWORD"]);
app.Use(async (context, next) =>
{
    try
    {
        await next();
    }
    catch (MarketException error)
    {
        await Results.Problem(statusCode: error.Status, detail: error.Message).ExecuteAsync(context);
    }
});
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
app.MapMarketEndpoints();
app.Run();
