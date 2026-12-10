using Gmwog.Contracts;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;

namespace Gmwog.Wpf;

public sealed partial class MarketWindow
{
    private async Task ShowCheckout(Product? product, int? quantity, Cart? cart, Func<Task> back)
    {
        if (product is not null && (!product.CanBuy || quantity > product.Stock))
            throw new MarketMessage("На складе недостаточно товара.");
        var points = await api.Get<List<PickupPoint>>("api/pickup-points");
        var total = cart?.Total ?? product!.Price * quantity!.Value;
        var page = Page("Оформление заказа");
        var form = Form(page);
        var lines = cart?.Lines ?? [new CartLine(product!, quantity!.Value)];
        foreach (var line in lines)
            form.Children.Add(Text($"{line.Product.Name} × {line.Quantity} · {Money(line.Subtotal)}"));
        form.Children.Add(Text($"Итого  {Money(total)}", 23, Ink, true));

        var methods = OrderRules.CanDeliver(total) ? new[] { OrderRules.Pickup, OrderRules.Delivery } : [OrderRules.Pickup];
        var method = Field(form, "Способ получения", Select(methods, FormatMethod));
        var pickupPanel = new StackPanel();
        var addressPanel = new StackPanel();
        form.Children.Add(pickupPanel);
        form.Children.Add(addressPanel);
        var point = Field(pickupPanel, "Пункт выдачи", Select(points, entry => $"{entry.Name} · {entry.Address}"));
        if (points.Count == 0)
            pickupPanel.Children.Add(Text("Сейчас нет действующих пунктов выдачи.", 14, Muted));
        var address = Field(addressPanel, "Адрес доставки", Entry(max: 300));
        addressPanel.Visibility = Visibility.Collapsed;
        method.SelectionChanged += (_, _) =>
        {
            var delivery = Selected<string>(method) == OrderRules.Delivery;
            pickupPanel.Visibility = delivery ? Visibility.Collapsed : Visibility.Visible;
            addressPanel.Visibility = delivery ? Visibility.Visible : Visibility.Collapsed;
        };
        if (!OrderRules.CanDeliver(total))
            form.Children.Add(Text("Доставка доступна при сумме заказа больше 600 ₽.", 13, Muted));

        form.Children.Add(Actions(Action("Подтвердить заказ", async () =>
        {
            var option = Selected<string>(method);
            var pickupId = option == OrderRules.Pickup
                ? (long?)Selected<PickupPoint>(point, "Выберите действующий ПВЗ.").Id : null;
            var order = await api.Post<OrderDetails>("api/orders",
                new Checkout(product?.Id, quantity, option, pickupId, pickupId is null ? address.Text : null));
            RenderOrder(order, false, () => ShowOrders(false));
            Notice($"Заказ №{order.Order.Id} оформлен.");
        }, true), Action("Назад", back)));
    }

    private static string FormatMethod(string method) =>
        method == OrderRules.Delivery ? "Доставка по адресу" : "Самовывоз из ПВЗ";

    private async Task ShowOrders(bool admin, bool oldest = false)
    {
        var prefix = admin ? "api/admin/orders" : "api/orders";
        var orders = await api.Get<List<OrderSummary>>($"{prefix}?oldest={oldest.ToString().ToLowerInvariant()}");
        var page = Page(admin ? "Заказы покупателей" : "Мои заказы");
        if (admin)
            page.Children.Add(Actions(Action("К управлению", ShowAdmin)));
        var sort = Select(new[] { false, true }, value => value ? "Сначала старые" : "Сначала новые", oldest ? 1 : 0);
        sort.Width = 190;
        sort.HorizontalAlignment = HorizontalAlignment.Left;
        sort.SelectionChanged += async (_, _) => await Run(() => ShowOrders(admin, Selected<bool>(sort)));
        Field(page, "Порядок по дате", sort);
        if (orders.Count == 0)
            page.Children.Add(Text("Заказов пока нет.", 16, Muted));
        foreach (var order in orders)
        {
            var row = new StackPanel();
            row.Children.Add(Text($"№{order.Id} · {Date(order.CreatedAt)} · {Money(order.Total)}", 18, Ink, true));
            row.Children.Add(Text(OrderRules.Statuses[order.Status] + (admin ? $" · {order.Login}" : "")));
            row.Children.Add(Text($"{FormatMethod(order.Method)} · {order.Destination}", 14, Muted));
            row.Children.Add(Actions(Action("Состав заказа", async () => RenderOrder(
                await api.Get<OrderDetails>($"{prefix}/{order.Id}"), admin, () => ShowOrders(admin, oldest)))));
            page.Children.Add(Panel(row));
        }
    }

    private void RenderOrder(OrderDetails details, bool admin, Func<Task> back)
    {
        var order = details.Order;
        var page = Page($"Заказ №{order.Id}");
        var info = new StackPanel();
        info.Children.Add(Text($"{OrderRules.Statuses[order.Status]} · {Date(order.CreatedAt)}", 19, Ink, true));
        if (admin)
            info.Children.Add(Text($"Покупатель  {order.Login}"));
        info.Children.Add(Text($"{FormatMethod(order.Method)} · {order.Destination}", 15, Muted));
        page.Children.Add(Panel(info));
        foreach (var line in details.Lines)
        {
            var row = new StackPanel();
            row.Children.Add(Text(line.Name, 17, Ink, true));
            row.Children.Add(Text($"{line.Quantity} × {Money(line.UnitPrice)}  =  {Money(line.Subtotal)}", 15));
            page.Children.Add(Panel(row));
        }
        page.Children.Add(Text($"Итого  {Money(order.Total)}", 23, Ink, true));
        if (admin)
        {
            var form = Form(page);
            var statuses = OrderRules.Statuses.Keys.ToList();
            var picker = Field(form, "Статус заказа", Select(statuses, key => OrderRules.Statuses[key],
                statuses.IndexOf(order.Status)));
            form.Children.Add(Actions(Action("Сохранить статус", async () =>
            {
                var updated = await api.Send<OrderDetails>(HttpMethod.Put, $"api/admin/orders/{order.Id}/status",
                    new StatusInput(Selected<string>(picker)));
                RenderOrder(updated, true, back);
                Notice("Статус обновлён.");
            }, true)));
        }
        page.Children.Add(Actions(Action("К списку заказов", back)));
    }
}
