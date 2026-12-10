using Gmwog.Contracts;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;

namespace Gmwog.Wpf;

public sealed partial class MarketWindow
{
    private async Task ShowCatalog()
    {
        var categories = await api.Get<List<Category>>("api/categories");
        categories.Insert(0, new Category(0, "Все категории"));
        var query = new List<string>();
        if (search.Length > 0) query.Add($"search={Uri.EscapeDataString(search)}");
        if (category != 0) query.Add($"categoryId={category}");
        if (min.Length > 0) query.Add($"minPrice={Price(min)}");
        if (max.Length > 0) query.Add($"maxPrice={Price(max)}");
        var products = await api.Get<List<Product>>("api/products" + (query.Count == 0 ? "" : "?" + string.Join("&", query)));
        var page = Page("Каталог");
        var filters = new WrapPanel();
        var searchBox = Field(FilterColumn(222), "Название товара", Entry(search, 200));
        var categoryBox = Field(FilterColumn(158), "Категория",
            Select(categories, item => item.Name, Math.Max(0, categories.FindIndex(item => item.Id == category))));
        var minBox = Field(FilterColumn(93), "Цена от, ₽", Entry(min, 16));
        var maxBox = Field(FilterColumn(93), "Цена до, ₽", Entry(max, 16));
        var buttons = Actions(Action("Найти", async () =>
        {
            var nextMin = minBox.Text.Trim();
            var nextMax = maxBox.Text.Trim();
            if (nextMin.Length > 0 && nextMax.Length > 0 && Price(nextMin) > Price(nextMax))
                throw new MarketMessage("Минимальная цена должна быть не выше максимальной.");
            if (nextMin.Length > 0) Price(nextMin);
            if (nextMax.Length > 0) Price(nextMax);
            (search, min, max, category) = (searchBox.Text.Trim(), nextMin, nextMax, Selected<Category>(categoryBox).Id);
            await ShowCatalog();
        }, true), Action("Сбросить", async () =>
        {
            (search, min, max, category) = ("", "", "", 0);
            await ShowCatalog();
        }));
        ((Button)buttons.Children[0]).IsDefault = true;
        filters.Children.Add(buttons);
        page.Children.Add(Panel(filters));
        if (products.Count == 0)
            page.Children.Add(Text("По этим условиям ничего не найдено.", 16, Muted));
        AddCards(page, products, ShowCatalog, false);

        StackPanel FilterColumn(double width)
        {
            var column = new StackPanel { Width = width, Margin = new Thickness(0, 0, 12, 0) };
            filters.Children.Add(column);
            return column;
        }
    }

    private void AddCards(Panel page, List<Product> products, Func<Task> back, bool favorites)
    {
        var cards = new WrapPanel();
        foreach (var product in products)
        {
            var content = new StackPanel();
            content.Children.Add(Photo(product, 190));
            content.Children.Add(Text($"{product.Category} · {Rating(product)}", 13, Muted));
            var name = Text(product.Name, 20, Ink, true);
            name.Margin = new Thickness(0, 4, 0, 4);
            content.Children.Add(name);
            content.Children.Add(Text(Money(product.Price), 22, Ink, true));
            content.Children.Add(Text(Stock(product), 13, Muted));
            content.Children.Add(Actions(Action("Открыть товар", () => ShowProduct(product.Id, back), true)));
            if (favorites)
            {
                var move = Action("В корзину", async () =>
                {
                    await api.Post<Cart>($"api/favorites/{product.Id}/move-to-cart");
                    await ShowFavorites();
                    Notice("Товар перенесён в корзину.");
                });
                move.IsEnabled = product.CanBuy;
                content.Children.Add(Actions(move, Action("Удалить", async () =>
                {
                    await api.Send<object>(HttpMethod.Delete, $"api/favorites/{product.Id}");
                    await ShowFavorites();
                })));
            }
            var card = Panel(content);
            card.Width = 280;
            card.Margin = new Thickness(0, 0, 14, 14);
            cards.Children.Add(card);
        }
        page.Children.Add(cards);
    }

    private static string Stock(Product product) => product.CanBuy
        ? $"В наличии: {product.Stock}{(product.PackSize is null ? " шт." : " упак.")}"
        : "Недоступен для покупки";

    private static string Rating(Product product) =>
        product.Rating is double value ? $"★ {value:0.0} ({product.ReviewCount})" : "Пока без оценок";

    private async Task ShowProduct(long id, Func<Task> back)
    {
        var product = await api.Get<Product>($"api/products/{id}");
        var reviews = await api.Get<List<Review>>($"api/products/{id}/reviews");
        var page = Page(product.Name);
        var goBack = Action("Назад", back);
        goBack.HorizontalAlignment = HorizontalAlignment.Left;
        page.Children.Add(goBack);

        var info = new StackPanel();
        var photo = Photo(product, 220);
        photo.Margin = new Thickness(0, 0, 0, 12);
        info.Children.Add(photo);
        info.Children.Add(Text($"{product.Category} · {Rating(product)}", 14, Muted));
        info.Children.Add(Text(Money(product.Price), 26, Ink, true));
        info.Children.Add(Text(product.Description, 17));
        info.Children.Add(Text(Stock(product), 14, Muted));
        if (product.PackSize is int pack)
            info.Children.Add(Text($"{pack} шт. в упаковке", 14, Muted));

        if (Customer)
        {
            var quantityPanel = new StackPanel { Width = 140, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 10, 0, 0) };
            info.Children.Add(quantityPanel);
            var quantity = Field(quantityPanel, product.PackSize is null ? "Количество, шт." : "Количество упаковок", Entry("1", 7));
            var add = Action("В корзину", async () =>
            {
                await api.Post<Cart>($"api/cart/{id}", new QuantityInput(Integer(quantity.Text, 1, "Количество")));
                Notice("Товар добавлен в корзину.");
            }, true);
            var buy = Action("Купить сейчас", () => ShowCheckout(product, Integer(quantity.Text, 1, "Количество"), null,
                () => ShowProduct(id, back)));
            quantity.IsEnabled = add.IsEnabled = buy.IsEnabled = product.CanBuy;
            info.Children.Add(Actions(add, buy, Action("В избранное", async () =>
            {
                await api.Send<object>(HttpMethod.Put, $"api/favorites/{id}");
                Notice("Товар добавлен в избранное.");
            })));
        }
        else if (!Admin)
        {
            info.Children.Add(Actions(Action("Войти для покупки", () => ShowLogin(afterLogin: () => ShowProduct(id, back)), true)));
        }
        page.Children.Add(Panel(info));

        page.Children.Add(Text("Отзывы", 24, Ink, true));
        if (reviews.Count == 0)
            page.Children.Add(Text("У этого товара пока нет отзывов.", 14, Muted));
        foreach (var review in reviews)
        {
            var row = new StackPanel();
            row.Children.Add(Text($"{review.Login} · {review.Rating}/5 · {Date(review.UpdatedAt)}", 15, Ink, true));
            row.Children.Add(Text(review.Comment));
            if (Admin)
                row.Children.Add(Actions(Action("Удалить отзыв", async () =>
                {
                    if (MessageBox.Show(this, "Удалить этот отзыв?", "Отзывы", MessageBoxButton.YesNo,
                            MessageBoxImage.Question) != MessageBoxResult.Yes)
                        return;
                    await api.Send<object>(HttpMethod.Delete, $"api/admin/products/{id}/reviews/{review.UserId}");
                    await ShowProduct(id, back);
                })));
            page.Children.Add(Panel(row));
        }
        if (Customer)
        {
            var own = reviews.FirstOrDefault(review => review.Login == api.Session!.Login);
            var form = Form(page);
            var rating = Field(form, "Ваша оценка", Select(Enumerable.Range(1, 5), score => $"{score} из 5",
                (own?.Rating ?? 5) - 1));
            var comment = Field(form, "Отзыв", Multiline(own?.Comment ?? "", 2000, 65));
            form.Children.Add(Actions(Action("Сохранить отзыв", async () =>
            {
                await api.Send<object>(HttpMethod.Put, $"api/products/{id}/reviews",
                    new ReviewInput(Selected<int>(rating), comment.Text));
                await ShowProduct(id, back);
                Notice("Отзыв сохранён.");
            }, true)));
        }
    }

    private static TextBox Multiline(string text, int max, double height)
    {
        var box = Entry(text, max);
        box.MinHeight = height;
        box.AcceptsReturn = true;
        box.TextWrapping = TextWrapping.Wrap;
        box.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        return box;
    }

    private async Task ShowFavorites()
    {
        var products = await api.Get<List<Product>>("api/favorites");
        var page = Page("Избранное");
        if (products.Count == 0)
            page.Children.Add(Text("Здесь появятся товары, которые вы добавите в избранное.", 16, Muted));
        AddCards(page, products, ShowFavorites, true);
    }

    private async Task ShowCart()
    {
        var cart = await api.Get<Cart>("api/cart");
        var page = Page("Корзина");
        if (cart.Lines.Count == 0)
        {
            page.Children.Add(Text("Корзина пуста.", 16, Muted));
            return;
        }

        foreach (var line in cart.Lines)
        {
            var product = line.Product;
            var row = new StackPanel();
            row.Children.Add(Text(product.Name, 19, Ink, true));
            row.Children.Add(Text($"{Money(product.Price)} за {(product.PackSize is null ? "штуку" : "упаковку")} · {Money(line.Subtotal)} за позицию"));
            row.Children.Add(Text(Stock(product), 13, Muted));
            var quantity = Field(row, "Количество", Entry(line.Quantity.ToString(), 7));
            quantity.Width = 92;
            quantity.HorizontalAlignment = HorizontalAlignment.Left;
            row.Children.Add(Actions(Action("Сохранить количество", async () =>
            {
                await api.Send<Cart>(HttpMethod.Put, $"api/cart/{product.Id}",
                    new QuantityInput(Integer(quantity.Text, 1, "Количество")));
                await ShowCart();
            }), Action("Открыть товар", () => ShowProduct(product.Id, ShowCart)), Action("Удалить", async () =>
            {
                await api.Send<Cart>(HttpMethod.Delete, $"api/cart/{product.Id}");
                await ShowCart();
            })));
            page.Children.Add(Panel(row));
        }
        page.Children.Add(Text($"Итого  {Money(cart.Total)}", 24, Ink, true));
        var checkout = Action("Оформить корзину", () => ShowCheckout(null, null, cart, ShowCart), true);
        checkout.IsEnabled = cart.Lines.All(line => line.Product.CanBuy && line.Quantity <= line.Product.Stock);
        if (!checkout.IsEnabled)
            page.Children.Add(Text("Уберите недоступные позиции или измените количество.", 14, Muted));
        page.Children.Add(Actions(checkout));
    }
}
