using Gmwog.Contracts;
using Microsoft.Win32;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;

namespace Gmwog.Wpf;

public sealed partial class MarketWindow
{
    private Task ShowAdmin()
    {
        var page = Page("Управление маркетплейсом");
        page.Children.Add(Panel(Actions(
            Action("Товары и отзывы", ShowAdminProducts, true),
            Action("Категории", ShowAdminCategories),
            Action("Пункты выдачи", ShowAdminPickup),
            Action("Заказы покупателей", () => ShowOrders(true)))));
        return Task.CompletedTask;
    }

    private async Task ShowAdminProducts()
    {
        var products = await api.Get<List<Product>>("api/products");
        var page = Page("Товары и отзывы");
        page.Children.Add(Actions(Action("Добавить товар", () => EditProduct(null), true),
            Action("К управлению", ShowAdmin)));
        foreach (var product in products)
        {
            var row = new StackPanel();
            row.Children.Add(Text(product.Name, 19, Ink, true));
            row.Children.Add(Text($"{product.Category} · {Money(product.Price)} · Остаток: {product.Stock} · {Stock(product)}"));
            row.Children.Add(Actions(Action("Редактировать", () => EditProduct(product)),
                Action("Открыть товар и отзывы", () => ShowProduct(product.Id, ShowAdminProducts))));
            page.Children.Add(Panel(row));
        }
    }

    private async Task EditProduct(Product? product)
    {
        var categories = await api.Get<List<Category>>("api/categories");
        var page = Page(product is null ? "Новый товар" : $"Редактирование · {product.Name}");
        var form = Form(page, 520);
        var name = Field(form, "Название", Entry(product?.Name ?? ""));
        var description = Field(form, "Описание", Multiline(product?.Description ?? "", 2000, 68));
        var category = Field(form, "Категория", Select(categories, item => item.Name,
            product is null ? 0 : categories.FindIndex(item => item.Id == product.CategoryId)));
        var price = Field(form, "Цена за штуку или упаковку, ₽", Entry(product is null ? "" : PriceInput(product.Price), 16));
        var stock = Field(form, "Остаток на складе, шт. или упак.", Entry((product?.Stock ?? 0).ToString(), 7));
        var pack = Field(form, "Штук в упаковке (оставьте пустым для продажи поштучно)",
            Entry(product?.PackSize?.ToString() ?? "", 7));
        Directory.CreateDirectory(ImagesPath);
        var files = Directory.EnumerateFiles(ImagesPath).Where(IsPhoto).Select(Path.GetFileName)
            .OfType<string>().Order().ToList();
        var filename = Field(form, "Локальная фотография", Select(files, label => label,
            product is null ? 0 : files.IndexOf(product.Photo)));
        form.Children.Add(Actions(Action("Выбрать файл…", () =>
        {
            var picker = new OpenFileDialog { Filter = "Фотографии (*.jpg;*.jpeg;*.png)|*.jpg;*.jpeg;*.png" };
            if (picker.ShowDialog(this) != true)
                return Task.CompletedTask;

            var source = new FileInfo(picker.FileName);
            if (!IsPhoto(source.Name) || source.Length > 10 * 1024 * 1024)
                throw new MarketMessage("Выберите фотографию JPG или PNG размером до 10 МБ.");
            using (var stream = source.OpenRead())
            {
                try
                {
                    _ = System.Windows.Media.Imaging.BitmapDecoder.Create(stream,
                        System.Windows.Media.Imaging.BitmapCreateOptions.DelayCreation,
                        System.Windows.Media.Imaging.BitmapCacheOption.None).Frames[0].PixelWidth;
                }
                catch (Exception error) when (error is FileFormatException or NotSupportedException)
                {
                    throw new MarketMessage("Файл не удалось открыть как фотографию.");
                }
            }

            var file = $"{Guid.NewGuid():N}{source.Extension.ToLowerInvariant()}";
            source.CopyTo(Path.Combine(ImagesPath, file));
            filename.Items.Add(new ComboBoxItem { Content = source.Name, Tag = file });
            filename.SelectedIndex = filename.Items.Count - 1;
            return Task.CompletedTask;
        })));
        var enabled = new CheckBox { Content = "Доступен для покупки", IsChecked = product?.Enabled ?? true };
        form.Children.Add(enabled);
        form.Children.Add(Actions(Action("Сохранить товар", async () =>
        {
            var input = new ProductInput(Selected<Category>(category, "Выберите категорию.").Id,
                name.Text, description.Text, Price(price.Text, false),
                Selected<string>(filename, "Выберите фотографию."), Integer(stock.Text, 0, "Остаток"),
                string.IsNullOrWhiteSpace(pack.Text) ? null : Integer(pack.Text, 1, "Штук в упаковке"),
                enabled.IsChecked == true);
            await SaveAdmin<Product>("products", product?.Id, input);
            await ShowAdminProducts();
            Notice("Товар сохранён.");
        }, true), Action("Назад", ShowAdminProducts)));
    }

    private static bool IsPhoto(string filename) =>
        new[] { ".jpg", ".jpeg", ".png" }.Contains(Path.GetExtension(filename), StringComparer.OrdinalIgnoreCase);

    private Task<T> SaveAdmin<T>(string resource, long? id, object input) => id is long existing
        ? api.Send<T>(HttpMethod.Put, $"api/admin/{resource}/{existing}", input)
        : api.Post<T>($"api/admin/{resource}", input);

    private async Task ShowAdminCategories()
    {
        var categories = await api.Get<List<Category>>("api/categories");
        var page = Page("Категории");
        page.Children.Add(Actions(Action("Добавить категорию", () => EditCategory(null), true),
            Action("К управлению", ShowAdmin)));
        foreach (var category in categories)
        {
            var row = new StackPanel();
            row.Children.Add(Text(category.Name, 18, Ink, true));
            row.Children.Add(Actions(Action("Редактировать", () => EditCategory(category))));
            page.Children.Add(Panel(row));
        }
    }

    private Task EditCategory(Category? category)
    {
        var form = Form(Page(category is null ? "Новая категория" : "Редактирование категории"));
        var name = Field(form, "Название", Entry(category?.Name ?? "", 100));
        form.Children.Add(Actions(Action("Сохранить", async () =>
        {
            await SaveAdmin<Category>("categories", category?.Id, new CategoryInput(name.Text));
            await ShowAdminCategories();
            Notice("Категория сохранена.");
        }, true), Action("Назад", ShowAdminCategories)));
        return Task.CompletedTask;
    }

    private async Task ShowAdminPickup()
    {
        var points = await api.Get<List<PickupPoint>>("api/admin/pickup-points");
        var page = Page("Пункты выдачи");
        page.Children.Add(Actions(Action("Добавить ПВЗ", () => EditPickup(null), true),
            Action("К управлению", ShowAdmin)));
        foreach (var point in points)
        {
            var row = new StackPanel();
            row.Children.Add(Text(point.Name, 18, Ink, true));
            row.Children.Add(Text($"{point.Address} · {(point.Enabled ? "Действует" : "Отключён")}"));
            row.Children.Add(Actions(Action("Редактировать", () => EditPickup(point))));
            page.Children.Add(Panel(row));
        }
    }

    private Task EditPickup(PickupPoint? point)
    {
        var form = Form(Page(point is null ? "Новый пункт выдачи" : "Редактирование ПВЗ"));
        var name = Field(form, "Название", Entry(point?.Name ?? ""));
        var address = Field(form, "Адрес", Entry(point?.Address ?? "", 300));
        var enabled = new CheckBox { Content = "Доступен при оформлении заказа", IsChecked = point?.Enabled ?? true };
        form.Children.Add(enabled);
        form.Children.Add(Actions(Action("Сохранить", async () =>
        {
            await SaveAdmin<PickupPoint>("pickup-points", point?.Id,
                new PickupInput(name.Text, address.Text, enabled.IsChecked == true));
            await ShowAdminPickup();
            Notice("Пункт выдачи сохранён.");
        }, true), Action("Назад", ShowAdminPickup)));
        return Task.CompletedTask;
    }
}
