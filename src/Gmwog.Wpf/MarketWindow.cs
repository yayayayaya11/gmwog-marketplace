using Gmwog.Contracts;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Gmwog.Wpf;

public sealed partial class MarketWindow : Window
{
    private static readonly Brush Ink = Brush("#17362C");
    private static readonly Brush Muted = Brush("#526960");
    private static readonly Brush Canvas = Brush("#F2F5EF");
    private readonly MarketClient api = new();
    private readonly DockPanel shell = new();
    private readonly StackPanel menu = new() { Orientation = Orientation.Horizontal };
    private readonly TextBlock account = Text("", 13, Brushes.White);
    private readonly TextBlock status = Text("", 14);
    private readonly ScrollViewer scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private string search = "", min = "", max = "";
    private long category;
    private bool Customer => api.Session?.Role == "Customer";
    private bool Admin => api.Session?.Role == "Admin";
    private static string ImagesPath => Path.Combine(AppContext.BaseDirectory, "Images");

    public MarketWindow()
    {
        Title = "GMWOG — Маркетплейс";
        Width = 1120;
        Height = 800;
        MinWidth = 750;
        MinHeight = 500;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = Canvas;
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 14;

        var header = new DockPanel();
        var brand = Text("GMWOG", 26, Brushes.White, true);
        brand.Margin = new Thickness(0, 0, 25, 0);
        brand.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(account, Dock.Right);
        account.VerticalAlignment = VerticalAlignment.Center;
        account.Margin = new Thickness(14, 0, 0, 0);
        header.Children.Add(account);
        header.Children.Add(brand);
        header.Children.Add(menu);
        var top = new Border { Background = Ink, Padding = new Thickness(26, 13, 26, 7), Child = header };
        DockPanel.SetDock(top, Dock.Top);
        shell.Children.Add(top);

        var footer = new Border
        {
            Background = Brushes.White, BorderBrush = Brush("#D8E2DA"), BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(26, 10, 26, 10), Child = status
        };
        DockPanel.SetDock(footer, Dock.Bottom);
        shell.Children.Add(footer);
        shell.Children.Add(scroll);
        Content = shell;
        UpdateMenu();
        Loaded += async (_, _) => await Run(ShowCatalog);
    }

    private void UpdateMenu()
    {
        menu.Children.Clear();
        menu.Children.Add(Action("Каталог", ShowCatalog));
        if (Customer)
        {
            menu.Children.Add(Action("Избранное", ShowFavorites));
            menu.Children.Add(Action("Корзина", ShowCart));
            menu.Children.Add(Action("Мои заказы", () => ShowOrders(false)));
        }
        if (Admin)
            menu.Children.Add(Action("Управление", ShowAdmin));

        account.Text = api.Session is { } session
            ? $"{session.Login} · {(Admin ? "Администратор" : "Покупатель")}"
            : "Гость";
        if (api.Session is null)
            menu.Children.Add(Action("Войти", () => ShowLogin()));
        else
            menu.Children.Add(Action("Выйти", async () =>
            {
                await api.Post<object>("api/auth/logout");
                api.Session = null;
                UpdateMenu();
                await ShowCatalog();
            }));
    }

    private async Task Run(Func<Task> action)
    {
        status.Text = "";
        shell.IsEnabled = false;
        try
        {
            await action();
        }
        catch (MarketMessage error)
        {
            UpdateMenu();
            status.Foreground = Brush("#8E322B");
            status.Text = error.Message;
        }
        catch (HttpRequestException)
        {
            status.Foreground = Brush("#8E322B");
            status.Text = "Связь с API недоступна. Запустите сервер и повторите действие.";
        }
        catch (OperationCanceledException)
        {
            status.Text = "Сервер не ответил вовремя. Проверьте раздел заказов перед повторным оформлением.";
        }
        catch (IOException error)
        {
            status.Text = $"Ошибка работы с файлом. {error.Message}";
        }
        catch (Exception error)
        {
            status.Text = $"Возникла ошибка. {error.Message}";
        }
        finally
        {
            shell.IsEnabled = true;
        }
    }

    private StackPanel Page(string title)
    {
        var heading = Text(title, 34, Ink, true);
        heading.Margin = new Thickness(0, 0, 0, 20);
        var page = new StackPanel { Margin = new Thickness(30, 25, 30, 32) };
        page.Children.Add(heading);
        scroll.Content = page;
        scroll.ScrollToTop();
        return page;
    }

    private void Notice(string message)
    {
        status.Foreground = Ink;
        status.Text = message;
    }

    private Button Action(string caption, Func<Task> action, bool primary = false)
    {
        var button = new Button { Content = caption };
        if (primary)
        {
            button.Background = Brush("#2B604D");
            button.Foreground = Brushes.White;
            button.BorderBrush = button.Background;
        }
        button.Click += async (_, _) => await Run(action);
        return button;
    }

    private static Brush Brush(string hex) =>
        (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;

    private static TextBlock Text(string text, double size = 14, Brush? color = null, bool bold = false) => new()
    {
        Text = text, FontSize = size, Foreground = color ?? Ink,
        FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal
    };

    private static Border Panel(UIElement child) => new()
    {
        Background = Brushes.White, BorderBrush = Brush("#D7E2DA"), BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(10), Padding = new Thickness(16), Margin = new Thickness(0, 0, 0, 12),
        Child = child
    };

    private static WrapPanel Actions(params UIElement[] elements)
    {
        var row = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        foreach (var element in elements)
            row.Children.Add(element);
        return row;
    }

    private static T Field<T>(Panel parent, string label, T control) where T : FrameworkElement
    {
        var caption = Text(label, 13, Muted, true);
        System.Windows.Automation.AutomationProperties.SetLabeledBy(control, caption);
        parent.Children.Add(caption);
        parent.Children.Add(control);
        return control;
    }

    private static TextBox Entry(string value = "", int max = 120) => new() { Text = value, MaxLength = max };

    private static StackPanel Form(Panel page, double width = 460)
    {
        var stack = new StackPanel();
        var panel = Panel(stack);
        panel.Width = width;
        panel.HorizontalAlignment = HorizontalAlignment.Left;
        page.Children.Add(panel);
        return stack;
    }

    private static ComboBox Select<T>(IEnumerable<T> items, Func<T, string> label, int selected = 0)
    {
        var combo = new ComboBox();
        foreach (var item in items)
            combo.Items.Add(new ComboBoxItem { Content = label(item), Tag = item });
        combo.SelectedIndex = selected;
        return combo;
    }

    private static T Selected<T>(ComboBox box, string message = "Выберите значение.") =>
        box.SelectedItem is ComboBoxItem { Tag: T value } ? value : throw new MarketMessage(message);

    private static int Integer(string text, int min, string label)
    {
        if (!int.TryParse(text, out var value) || value < min || value > 1_000_000)
            throw new MarketMessage($"Укажите целое число от {min} до 1 000 000 в поле «{label}».");
        return value;
    }

    private static long Price(string text, bool allowZero = true)
    {
        var normalized = text.Trim().Replace(',', '.');
        if (!decimal.TryParse(normalized, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value) ||
            value < (allowZero ? 0 : 0.01m) || value > 10_000_000 || value * 100 != decimal.Truncate(value * 100))
            throw new MarketMessage("Введите сумму в рублях с точностью до копеек.");
        return (long)(value * 100);
    }

    private static string Money(long cents) =>
        $"{(cents / 100m).ToString("N2", CultureInfo.GetCultureInfo("ru-RU"))} ₽";
    private static string PriceInput(long cents) => (cents / 100m).ToString("0.##", CultureInfo.InvariantCulture);
    private static string Date(DateTimeOffset value) => value.ToLocalTime().ToString("dd.MM.yyyy HH:mm");

    private static FrameworkElement Photo(Product product, double height)
    {
        var path = Path.Combine(ImagesPath, Path.GetFileName(product.Photo));
        if (File.Exists(path))
        {
            try
            {
                var image = new BitmapImage();
                image.BeginInit();
                image.UriSource = new Uri(path);
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.DecodePixelWidth = 750;
                image.EndInit();
                return new Image { Source = image, Height = height, Stretch = Stretch.Uniform };
            }
            catch (Exception error) when (error is IOException or NotSupportedException or FormatException)
            {
            }
        }
        return new Border
        {
            Height = height, Background = Canvas,
            Child = new TextBlock { Text = "Фото недоступно", Foreground = Muted,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
        };
    }

    private Task ShowLogin(bool register = false, Func<Task>? afterLogin = null)
    {
        var page = Page(register ? "Создать аккаунт" : "Войти");
        var form = Form(page);
        var login = Field(form, "Логин", Entry(max: 32));
        var password = Field(form, "Пароль", new PasswordBox { MaxLength = 128 });
        var confirm = register ? Field(form, "Повторите пароль", new PasswordBox { MaxLength = 128 }) : null;
        if (register)
            form.Children.Add(Text("Логин из 3–32 латинских букв, цифр или знаков _ . -\nПароль от 8 символов.",
                13, Muted));
        var submit = Action(register ? "Зарегистрироваться" : "Войти", async () =>
        {
            if (register)
                await api.Post<object>("api/auth/register", new RegisterRequest(login.Text, password.Password, confirm!.Password));
            api.Session = await api.Post<Session>("api/auth/login", new LoginRequest(login.Text, password.Password));
            UpdateMenu();
            if (Admin)
                await ShowAdmin();
            else
                await (afterLogin ?? ShowCatalog)();
        }, true);
        submit.IsDefault = true;
        form.Children.Add(Actions(submit, Action(register ? "Уже есть аккаунт" : "Создать аккаунт",
            () => ShowLogin(!register, afterLogin))));
        login.Focus();
        return Task.CompletedTask;
    }
}
