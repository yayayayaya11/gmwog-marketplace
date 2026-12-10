using Gmwog.Contracts;
using System.Security.Claims;

namespace Gmwog.Api;

public static class MarketEndpoints
{
    private static long UserId(ClaimsPrincipal user) => long.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!);

    public static void MapMarketEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api");
        api.MapPost("/auth/register", (RegisterRequest input, MarketStore store) =>
        {
            store.Register(input);
            return Results.NoContent();
        });
        api.MapPost("/auth/login", (LoginRequest input, MarketStore store) => store.Login(input));
        api.MapPost("/auth/logout", (HttpRequest request, MarketStore store) =>
        {
            store.Logout(request.Headers.Authorization.ToString()[7..]);
            return Results.NoContent();
        }).RequireAuthorization();

        api.MapGet("/categories", (MarketStore store) => store.Categories());
        api.MapGet("/products", (string? search, long? categoryId, long? minPrice, long? maxPrice, MarketStore store) =>
            store.Products(search, categoryId, minPrice, maxPrice));
        api.MapGet("/products/{id:long}", (long id, MarketStore store) => store.Product(id));
        api.MapGet("/products/{id:long}/reviews", (long id, MarketStore store) => store.Reviews(id));
        api.MapGet("/pickup-points", (MarketStore store) => store.PickupPoints(false));

        var customer = api.MapGroup("").RequireAuthorization("Customer");
        customer.MapPut("/products/{id:long}/reviews", (long id, ReviewInput input, ClaimsPrincipal user, MarketStore store) =>
        {
            store.SaveReview(UserId(user), id, input);
            return Results.NoContent();
        });
        customer.MapGet("/cart", (ClaimsPrincipal user, MarketStore store) => store.GetCart(UserId(user)));
        customer.MapPut("/cart/{id:long}", (long id, QuantityInput input, ClaimsPrincipal user, MarketStore store) =>
            store.ChangeCart(UserId(user), id, input.Quantity, CartChange.Set));
        customer.MapPost("/cart/{id:long}", (long id, QuantityInput input, ClaimsPrincipal user, MarketStore store) =>
            store.ChangeCart(UserId(user), id, input.Quantity, CartChange.Add));
        customer.MapDelete("/cart/{id:long}", (long id, ClaimsPrincipal user, MarketStore store) =>
            store.ChangeCart(UserId(user), id, 0, CartChange.Set));
        customer.MapGet("/favorites", (ClaimsPrincipal user, MarketStore store) => store.Favorites(UserId(user)));
        customer.MapPut("/favorites/{id:long}", (long id, ClaimsPrincipal user, MarketStore store) =>
        {
            store.ChangeFavorite(UserId(user), id, true);
            return Results.NoContent();
        });
        customer.MapDelete("/favorites/{id:long}", (long id, ClaimsPrincipal user, MarketStore store) =>
        {
            store.ChangeFavorite(UserId(user), id, false);
            return Results.NoContent();
        });
        customer.MapPost("/favorites/{id:long}/move-to-cart", (long id, ClaimsPrincipal user, MarketStore store) =>
            store.ChangeCart(UserId(user), id, 1, CartChange.MoveFavorite));
        customer.MapPost("/orders", (Checkout input, ClaimsPrincipal user, MarketStore store) =>
        {
            var order = store.CreateOrder(UserId(user), input);
            return Results.Created($"/api/orders/{order.Order.Id}", order);
        });
        customer.MapGet("/orders", (bool? oldest, ClaimsPrincipal user, MarketStore store) =>
            store.Orders(UserId(user), oldest == true));
        customer.MapGet("/orders/{id:long}", (long id, ClaimsPrincipal user, MarketStore store) =>
            store.Order(id, UserId(user)));

        var admin = api.MapGroup("/admin").RequireAuthorization("Admin");
        admin.MapPost("/products", (ProductInput input, MarketStore store) => store.SaveProduct(null, input));
        admin.MapPut("/products/{id:long}", (long id, ProductInput input, MarketStore store) => store.SaveProduct(id, input));
        admin.MapPost("/categories", (CategoryInput input, MarketStore store) => store.SaveCategory(null, input));
        admin.MapPut("/categories/{id:long}", (long id, CategoryInput input, MarketStore store) => store.SaveCategory(id, input));
        admin.MapGet("/pickup-points", (MarketStore store) => store.PickupPoints(true));
        admin.MapPost("/pickup-points", (PickupInput input, MarketStore store) => store.SavePickup(null, input));
        admin.MapPut("/pickup-points/{id:long}", (long id, PickupInput input, MarketStore store) => store.SavePickup(id, input));
        admin.MapGet("/orders", (bool? oldest, MarketStore store) => store.Orders(null, oldest == true));
        admin.MapGet("/orders/{id:long}", (long id, MarketStore store) => store.Order(id, null));
        admin.MapPut("/orders/{id:long}/status", (long id, StatusInput input, MarketStore store) =>
            store.ChangeStatus(id, input.Status));
        admin.MapDelete("/products/{id:long}/reviews/{userId:long}", (long id, long userId, MarketStore store) =>
        {
            store.RemoveReview(id, userId);
            return Results.NoContent();
        });
    }
}
