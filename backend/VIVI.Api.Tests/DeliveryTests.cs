using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VIVI.Api.DTOs.Orders;
using VIVI.Api.DTOs.Products;
using VIVI.Core.Enums;
using VIVI.Infrastructure.Commerce;
using VIVI.Infrastructure.Data;
using Xunit;

namespace VIVI.Api.Tests;

[Collection("Delivery")]
public sealed class DeliveryTests
{
    private readonly ApiFactory _factory;
    private static int _phones;

    public DeliveryTests(ApiFactory factory) => _factory = factory;

    [Fact]
    public async Task Handmade_coimbatore_is_one_to_two_days()
    {
        var quote = await QuoteAsync(await PublishProductAsync("Handmade", ProductType.Handmade), "Coimbatore");
        Assert.True(quote.IsCoimbatore);
        Assert.Equal(1, quote.MinDays);
        Assert.Equal(2, quote.MaxDays);
        Assert.Equal("1–2 days", quote.Summary);
    }

    [Fact]
    public async Task Handmade_outside_coimbatore_is_two_to_three_days()
    {
        var quote = await QuoteAsync(await PublishProductAsync("Handmade Out", ProductType.Handmade), "Chennai");
        Assert.False(quote.IsCoimbatore);
        Assert.Equal(2, quote.MinDays);
        Assert.Equal(3, quote.MaxDays);
        Assert.Equal("2–3 days", quote.Summary);
    }

    [Fact]
    public async Task Resell_coimbatore_is_three_to_four_days()
    {
        var quote = await QuoteAsync(await PublishProductAsync("Resell", ProductType.Resell), "Coimbatore");
        Assert.True(quote.IsCoimbatore);
        Assert.Equal(3, quote.MinDays);
        Assert.Equal(4, quote.MaxDays);
        Assert.Equal("3–4 days", quote.Summary);
    }

    [Fact]
    public async Task Resell_outside_coimbatore_is_three_to_four_days()
    {
        var quote = await QuoteAsync(await PublishProductAsync("Resell Out", ProductType.Resell), "Madurai");
        Assert.False(quote.IsCoimbatore);
        Assert.Equal(3, quote.MinDays);
        Assert.Equal(4, quote.MaxDays);
    }

    [Fact]
    public async Task Mixed_physical_products_use_longest_range()
    {
        var handmade = await PublishProductAsync("HM Mix", ProductType.Handmade);
        var resell = await PublishProductAsync("RS Mix", ProductType.Resell);
        var customer = await AuthTests.LoginCustomerAsync(_factory.CreateClient(), NextPhone());
        var quote = await customer.PostAsJsonAsync("/api/orders/delivery-quote", new
        {
            items = new[]
            {
                new { itemType = "Product", productId = handmade, quantity = 1 },
                new { itemType = "Product", productId = resell, quantity = 1 }
            },
            shippingAddress = Address("Coimbatore")
        });
        quote.EnsureSuccessStatusCode();
        var body = await quote.Content.ReadFromJsonAsync<DeliveryQuoteResponse>(AuthTests.Json);
        Assert.Equal(3, body!.MinDays);
        Assert.Equal(4, body.MaxDays);

        var outside = await customer.PostAsJsonAsync("/api/orders/delivery-quote", new
        {
            items = new[]
            {
                new { itemType = "Product", productId = handmade, quantity = 1 },
                new { itemType = "Product", productId = resell, quantity = 1 }
            },
            shippingAddress = Address("Chennai")
        });
        var outsideBody = await outside.Content.ReadFromJsonAsync<DeliveryQuoteResponse>(AuthTests.Json);
        Assert.Equal(3, outsideBody!.MinDays);
        Assert.Equal(4, outsideBody.MaxDays);
    }

    [Theory]
    [InlineData("COIMBATORE")]
    [InlineData("coimbatore")]
    [InlineData("Coimbatore South")]
    public async Task Coimbatore_capitalization_is_normalized(string city)
    {
        var quote = await QuoteAsync(await PublishProductAsync($"City {city}", ProductType.Handmade), city);
        Assert.True(quote.IsCoimbatore);
        Assert.Equal(2, quote.MaxDays);
    }

    [Fact]
    public async Task Invalid_pin_is_rejected()
    {
        var productId = await PublishProductAsync("Pin", ProductType.Handmade);
        var customer = await AuthTests.LoginCustomerAsync(_factory.CreateClient(), NextPhone());
        var response = await customer.PostAsJsonAsync("/api/orders/delivery-quote", new
        {
            items = new[] { new { itemType = "Product", productId, quantity = 1 } },
            shippingAddress = Address("Coimbatore") with { PinCode = "12" }
        });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Missing_delivery_address_is_rejected_for_products()
    {
        var productId = await PublishProductAsync("No Addr", ProductType.Handmade);
        var customer = await AuthTests.LoginCustomerAsync(_factory.CreateClient(), NextPhone());
        var response = await customer.PostAsJsonAsync("/api/orders", new
        {
            items = new[] { new { itemType = "Product", productId, quantity = 1 } },
            paymentMethod = "OnlinePayment"
        });
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var text = await response.Content.ReadAsStringAsync();
        Assert.Contains("DELIVERY_ADDRESS_REQUIRED", text);
    }

    [Fact]
    public async Task Course_does_not_require_delivery_address()
    {
        var (customer, courseId) = await OrderTestsHelper.CustomerWithPublishedCourse(_factory, NextPhone());
        var response = await customer.PostAsJsonAsync("/api/orders", new
        {
            items = new[] { new { itemType = "Course", courseId, quantity = 1 } },
            paymentMethod = "OnlinePayment"
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<CreateOrderResponse>(AuthTests.Json);
        Assert.Null(body!.Delivery);
    }

    [Fact]
    public async Task Course_cannot_use_delivery_quote()
    {
        var (customer, courseId) = await OrderTestsHelper.CustomerWithPublishedCourse(_factory, NextPhone());
        var response = await customer.PostAsJsonAsync("/api/orders/delivery-quote", new
        {
            items = new[] { new { itemType = "Course", courseId, quantity = 1 } },
            shippingAddress = Address("Coimbatore")
        });
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task Cod_request_is_rejected_and_does_not_create_razorpay_order()
    {
        var productId = await PublishProductAsync("COD Block", ProductType.Handmade);
        var customer = await AuthTests.LoginCustomerAsync(_factory.CreateClient(), NextPhone());
        var before = await CountOrdersAsync();
        var response = await customer.PostAsJsonAsync("/api/orders", new
        {
            items = new[] { new { itemType = "Product", productId, quantity = 1 } },
            paymentMethod = "COD",
            shippingAddress = Address("Coimbatore")
        });
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var text = await response.Content.ReadAsStringAsync();
        Assert.Contains("COD_NOT_ALLOWED", text);
        Assert.Equal(before, await CountOrdersAsync());
    }

    [Fact]
    public async Task Server_calculates_delivery_and_ignores_mobile_override()
    {
        var productId = await PublishProductAsync("Server Price", ProductType.Handmade);
        var customer = await AuthTests.LoginCustomerAsync(_factory.CreateClient(), NextPhone());
        var created = await customer.PostAsJsonAsync("/api/orders", new
        {
            items = new[] { new { itemType = "Product", productId, quantity = 1 } },
            paymentMethod = "OnlinePayment",
            shippingAddress = Address("Coimbatore"),
            estimatedDeliveryDateFrom = "2030-01-01",
            estimatedDeliveryDateTo = "2030-12-31",
            deliveryEstimateMinDays = 99,
            deliveryEstimateMaxDays = 99,
            totalAmount = 1
        });
        created.EnsureSuccessStatusCode();
        var body = await created.Content.ReadFromJsonAsync<CreateOrderResponse>(AuthTests.Json);
        Assert.Equal(1, body!.Delivery!.MinDays);
        Assert.Equal(2, body.Delivery.MaxDays);
        Assert.NotEqual(new DateTime(2030, 1, 1), body.Delivery.EstimatedDeliveryDateFrom.Date);
        Assert.Equal("Online Payment", body.PaymentMethod);
    }

    [Fact]
    public async Task Admin_can_move_physical_order_to_dispatched()
    {
        var (customer, orderId) = await PlacePhysicalOrderAsync("Coimbatore", ProductType.Handmade);
        await PayAsync(customer, orderId);

        var admin = _factory.CreateClient();
        AuthTests.WithToken(admin, await AuthTests.LoginAsync(admin));

        var detail = await admin.GetFromJsonAsync<AdminOrderDetailResponse>($"/api/admin/orders/{orderId}", AuthTests.Json);
        Assert.Equal(OrderStatus.Confirmed, detail!.Status);

        var shipped = await admin.PutAsJsonAsync($"/api/admin/orders/{orderId}/status", new
        {
            status = "Shipped"
        });
        Assert.True(shipped.IsSuccessStatusCode, await shipped.Content.ReadAsStringAsync());
        var afterShip = await shipped.Content.ReadFromJsonAsync<AdminOrderDetailResponse>(AuthTests.Json);
        Assert.Equal(OrderStatus.Shipped, afterShip!.Status);

        var customerView = await customer.GetFromJsonAsync<OrderResponse>($"/api/orders/{orderId}", AuthTests.Json);
        Assert.Equal(OrderStatus.Shipped, customerView!.Status);

        var invalid = await admin.PutAsJsonAsync($"/api/admin/orders/{orderId}/status", new
        {
            status = "Confirmed"
        });
        Assert.Equal(HttpStatusCode.Conflict, invalid.StatusCode);

        var delivered = await admin.PutAsJsonAsync($"/api/admin/orders/{orderId}/status", new
        {
            status = "Delivered"
        });
        delivered.EnsureSuccessStatusCode();
        var afterDeliver = await delivered.Content.ReadFromJsonAsync<AdminOrderDetailResponse>(AuthTests.Json);
        Assert.Equal(OrderStatus.Delivered, afterDeliver!.Status);
    }

    [Fact]
    public async Task Cancelled_refunded_mark_is_admin_only()
    {
        var (customer, orderId) = await PlacePhysicalOrderAsync("Coimbatore", ProductType.Handmade);
        var admin = _factory.CreateClient();
        AuthTests.WithToken(admin, await AuthTests.LoginAsync(admin));

        Task<HttpResponseMessage> MarkAsync(bool marked)
            => admin.PutAsJsonAsync($"/api/admin/orders/{orderId}/cancelled-refunded", new { marked });

        Assert.Equal(HttpStatusCode.Conflict, (await MarkAsync(true)).StatusCode); // unpaid
        await PayAsync(customer, orderId);

        var response = await MarkAsync(true);
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<AdminOrderDetailResponse>(AuthTests.Json);
        Assert.True(body!.CancelledRefunded);
        Assert.Equal(OrderStatus.Confirmed, body.Status);
        var customerJson = await customer.GetStringAsync($"/api/orders/{orderId}");
        Assert.DoesNotContain("cancelledRefunded", customerJson, StringComparison.OrdinalIgnoreCase);

        var removed = await MarkAsync(false);
        removed.EnsureSuccessStatusCode();
        Assert.False((await removed.Content.ReadFromJsonAsync<AdminOrderDetailResponse>(AuthTests.Json))!.CancelledRefunded);
    }

    [Fact]
    public async Task Admin_can_revert_physical_order_status_one_step()
    {
        var (customer, orderId) = await PlacePhysicalOrderAsync("Coimbatore", ProductType.Handmade);
        await PayAsync(customer, orderId);

        var admin = _factory.CreateClient();
        AuthTests.WithToken(admin, await AuthTests.LoginAsync(admin));

        async Task<HttpResponseMessage> SetAsync(string status)
            => await admin.PutAsJsonAsync($"/api/admin/orders/{orderId}/status", new { status });

        (await SetAsync("InProduction")).EnsureSuccessStatusCode();
        (await SetAsync("Shipped")).EnsureSuccessStatusCode();

        // One step back is allowed, and the customer sees it.
        var reverted = await SetAsync("InProduction");
        reverted.EnsureSuccessStatusCode();
        var body = await reverted.Content.ReadFromJsonAsync<AdminOrderDetailResponse>(AuthTests.Json);
        Assert.Equal(OrderStatus.InProduction, body!.Status);
        var customerView = await customer.GetFromJsonAsync<OrderResponse>($"/api/orders/{orderId}", AuthTests.Json);
        Assert.Equal(OrderStatus.InProduction, customerView!.Status);

        (await SetAsync("Confirmed")).EnsureSuccessStatusCode();

        // Delivered can be undone back to Dispatched, but not further in one go.
        (await SetAsync("Shipped")).EnsureSuccessStatusCode();
        (await SetAsync("Delivered")).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await SetAsync("InProduction")).StatusCode);
        (await SetAsync("Shipped")).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task Same_customer_paid_orders_get_delivery_dates_two_days_apart()
    {
        var productId = await PublishProductAsync("Repeat Buyer", ProductType.Handmade);
        var customer = await AuthTests.LoginCustomerAsync(_factory.CreateClient(), NextPhone());

        var ends = new List<DateTime>();
        for (var i = 0; i < 3; i++)
        {
            var created = await customer.PostAsJsonAsync("/api/orders", new
            {
                items = new[] { new { itemType = "Product", productId, quantity = 1 } },
                paymentMethod = "OnlinePayment",
                shippingAddress = Address("Coimbatore")
            });
            created.EnsureSuccessStatusCode();
            var body = await created.Content.ReadFromJsonAsync<CreateOrderResponse>(AuthTests.Json);
            await PayAsync(customer, body!.OrderId);
            var order = await customer.GetFromJsonAsync<OrderResponse>($"/api/orders/{body.OrderId}", AuthTests.Json);
            ends.Add(order!.Delivery!.ExpectedTo.Date);
        }

        Assert.Equal(ends[0].AddDays(2), ends[1]);
        Assert.Equal(ends[1].AddDays(2), ends[2]);
    }

    [Fact]
    public async Task Repeat_order_quote_reflects_previous_order_delivery()
    {
        var productId = await PublishProductAsync("Quote Repeat", ProductType.Handmade);
        var customer = await AuthTests.LoginCustomerAsync(_factory.CreateClient(), NextPhone());
        var created = await customer.PostAsJsonAsync("/api/orders", new
        {
            items = new[] { new { itemType = "Product", productId, quantity = 1 } },
            paymentMethod = "OnlinePayment",
            shippingAddress = Address("Chennai")
        });
        var body = await created.Content.ReadFromJsonAsync<CreateOrderResponse>(AuthTests.Json);
        await PayAsync(customer, body!.OrderId);
        var first = await customer.GetFromJsonAsync<OrderResponse>($"/api/orders/{body.OrderId}", AuthTests.Json);

        var quote = await customer.PostAsJsonAsync("/api/orders/delivery-quote", new
        {
            items = new[] { new { itemType = "Product", productId, quantity = 1 } },
            shippingAddress = Address("Chennai")
        });
        quote.EnsureSuccessStatusCode();
        var next = await quote.Content.ReadFromJsonAsync<DeliveryQuoteResponse>(AuthTests.Json);
        Assert.Equal(first!.Delivery!.ExpectedTo.Date.AddDays(2), next!.EstimatedDeliveryDateTo.Date);
        Assert.Equal(next.EstimatedDeliveryDateFrom.Date, next.EstimatedDeliveryDateTo.Date);
    }

    [Fact]
    public async Task Essentials_orders_are_not_chained_and_do_not_affect_handmade()
    {
        var handmade = await PublishProductAsync("Chain HM", ProductType.Handmade);
        var essentials = await PublishProductAsync("Chain ES", ProductType.Resell);
        var customer = await AuthTests.LoginCustomerAsync(_factory.CreateClient(), NextPhone());

        var hm1 = await PlaceAndPayAsync(customer, handmade, "Coimbatore");
        var es1 = await PlaceAndPayAsync(customer, essentials, "Coimbatore");
        var es2 = await PlaceAndPayAsync(customer, essentials, "Coimbatore");
        var hm2 = await PlaceAndPayAsync(customer, handmade, "Coimbatore");

        // Essentials keep the standard window: same dates each time, no chaining.
        Assert.Equal(es1.Delivery!.ExpectedTo.Date, es2.Delivery!.ExpectedTo.Date);
        Assert.Equal(es1.Delivery.ExpectedTo.Date, es1.Delivery.ExpectedFrom.Date.AddDays(1));
        // Handmade chains from the previous Handmade order, ignoring the Essentials orders.
        Assert.Equal(hm1.Delivery!.ExpectedTo.Date.AddDays(2), hm2.Delivery!.ExpectedTo.Date);
    }

    [Fact]
    public async Task Concurrent_handmade_payments_get_sequential_delivery_dates()
    {
        var handmade = await PublishProductAsync("Concurrent HM", ProductType.Handmade);
        var customer = await AuthTests.LoginCustomerAsync(_factory.CreateClient(), NextPhone());

        var orderIds = new List<Guid>();
        for (var i = 0; i < 3; i++)
        {
            var created = await customer.PostAsJsonAsync("/api/orders", new
            {
                items = new[] { new { itemType = "Product", productId = handmade, quantity = 1 } },
                paymentMethod = "OnlinePayment",
                shippingAddress = Address("Coimbatore")
            });
            created.EnsureSuccessStatusCode();
            orderIds.Add((await created.Content.ReadFromJsonAsync<CreateOrderResponse>(AuthTests.Json))!.OrderId);
        }

        await Task.WhenAll(orderIds.Select(id => PayAsync(customer, id)));

        var ends = new List<DateTime>();
        foreach (var id in orderIds)
        {
            var order = await customer.GetFromJsonAsync<OrderResponse>($"/api/orders/{id}", AuthTests.Json);
            ends.Add(order!.Delivery!.ExpectedTo.Date);
        }

        ends.Sort();
        Assert.Equal(ends[0].AddDays(2), ends[1]);
        Assert.Equal(ends[1].AddDays(2), ends[2]);
    }

    private async Task<OrderResponse> PlaceAndPayAsync(HttpClient customer, Guid productId, string city)
    {
        var created = await customer.PostAsJsonAsync("/api/orders", new
        {
            items = new[] { new { itemType = "Product", productId, quantity = 1 } },
            paymentMethod = "OnlinePayment",
            shippingAddress = Address(city)
        });
        created.EnsureSuccessStatusCode();
        var body = await created.Content.ReadFromJsonAsync<CreateOrderResponse>(AuthTests.Json);
        await PayAsync(customer, body!.OrderId);
        return (await customer.GetFromJsonAsync<OrderResponse>($"/api/orders/{body.OrderId}", AuthTests.Json))!;
    }

    [Fact]
    public async Task Customer_cannot_update_order_status()
    {
        var (customer, orderId) = await PlacePhysicalOrderAsync("Chennai", ProductType.Resell);
        await PayAsync(customer, orderId);

        var response = await customer.PutAsJsonAsync($"/api/admin/orders/{orderId}/status", new
        {
            status = "Shipped"
        });
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Admin_can_override_delivery_date_and_customer_sees_effective_date()
    {
        var emails = _factory.GetFakeEmailService();
        emails.Clear();
        var (customer, orderId) = await PlacePhysicalOrderAsync("Coimbatore", ProductType.Handmade);
        await PayAsync(customer, orderId);

        var admin = _factory.CreateClient();
        AuthTests.WithToken(admin, await AuthTests.LoginAsync(admin));
        var detail = await admin.GetFromJsonAsync<AdminOrderDetailResponse>($"/api/admin/orders/{orderId}", AuthTests.Json);
        Assert.False(detail!.Delivery!.IsOverridden);

        var newDate = detail.Delivery.ExpectedFrom.Date.AddDays(4);
        var update = await admin.PutAsJsonAsync($"/api/admin/orders/{orderId}/delivery-date", new
        {
            deliveryDateFrom = newDate.ToString("yyyy-MM-dd"),
            deliveryDateTo = newDate.ToString("yyyy-MM-dd"),
            reason = "Handmade production delay"
        });
        Assert.True(update.IsSuccessStatusCode, await update.Content.ReadAsStringAsync());
        var updated = await update.Content.ReadFromJsonAsync<AdminOrderDetailResponse>(AuthTests.Json);
        Assert.True(updated!.Delivery!.IsOverridden);
        Assert.Equal(newDate, updated.Delivery.ExpectedFrom.Date);
        Assert.Contains("Handmade production delay", updated.OverrideReason);
        Assert.NotEmpty(updated.DeliveryHistory);

        var customerView = await customer.GetFromJsonAsync<OrderResponse>($"/api/orders/{orderId}", AuthTests.Json);
        Assert.True(customerView!.Delivery!.IsOverridden);
        Assert.Equal(newDate, customerView.Delivery.ExpectedFrom.Date);
        Assert.StartsWith("Expected delivery:", customerView.Delivery.CustomerLabel);
        Assert.Null(customerView.GetType().GetProperty("OverrideReason"));

        Assert.Contains(emails.SentMessages, m => m.Subject.Contains("delivery date has been updated", StringComparison.OrdinalIgnoreCase));
        var count = emails.SentMessages.Count(m => m.Subject.Contains("delivery date has been updated", StringComparison.OrdinalIgnoreCase));

        var same = await admin.PutAsJsonAsync($"/api/admin/orders/{orderId}/delivery-date", new
        {
            deliveryDateFrom = newDate,
            deliveryDateTo = newDate,
            reason = "same date"
        });
        same.EnsureSuccessStatusCode();
        var after = emails.SentMessages.Count(m => m.Subject.Contains("delivery date has been updated", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(count, after);
    }

    [Fact]
    public async Task Customer_cannot_override_delivery_date()
    {
        var (customer, orderId) = await PlacePhysicalOrderAsync("Chennai", ProductType.Resell);
        var response = await customer.PutAsJsonAsync($"/api/admin/orders/{orderId}/delivery-date", new
        {
            deliveryDateFrom = DateTime.UtcNow.Date.AddDays(10),
            reason = "please delay"
        });
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);

        var self = await customer.PutAsJsonAsync($"/api/orders/{orderId}/delivery-date", new
        {
            deliveryDateFrom = DateTime.UtcNow.Date.AddDays(10)
        });
        Assert.True(self.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed);
    }

    [Fact]
    public async Task Product_type_is_stored_and_used()
    {
        var admin = _factory.CreateClient();
        AuthTests.WithToken(admin, await AuthTests.LoginAsync(admin));
        var created = await admin.PostAsJsonAsync("/api/products", new
        {
            name = "Typed Resell",
            category = "Home",
            price = 500,
            productType = "Resell"
        });
        created.EnsureSuccessStatusCode();
        var product = await created.Content.ReadFromJsonAsync<ProductResponse>(AuthTests.Json);
        Assert.Equal(ProductType.Resell, product!.ProductType);
    }

    private async Task<DeliveryQuoteResponse> QuoteAsync(Guid productId, string city)
    {
        var customer = await AuthTests.LoginCustomerAsync(_factory.CreateClient(), NextPhone());
        var response = await customer.PostAsJsonAsync("/api/orders/delivery-quote", new
        {
            items = new[] { new { itemType = "Product", productId, quantity = 1 } },
            shippingAddress = Address(city)
        });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<DeliveryQuoteResponse>(AuthTests.Json))!;
    }

    private async Task<(HttpClient Customer, Guid OrderId)> PlacePhysicalOrderAsync(string city, ProductType type)
    {
        var productId = await PublishProductAsync($"Ship {Guid.NewGuid():N}"[..12], type);
        var customer = await AuthTests.LoginCustomerAsync(_factory.CreateClient(), NextPhone());
        var created = await customer.PostAsJsonAsync("/api/orders", new
        {
            items = new[] { new { itemType = "Product", productId, quantity = 1 } },
            paymentMethod = "OnlinePayment",
            shippingAddress = Address(city)
        });
        created.EnsureSuccessStatusCode();
        var body = await created.Content.ReadFromJsonAsync<CreateOrderResponse>(AuthTests.Json);
        return (customer, body!.OrderId);
    }

    private static async Task PayAsync(HttpClient customer, Guid orderId)
    {
        var order = await customer.GetFromJsonAsync<OrderResponse>($"/api/orders/{orderId}", AuthTests.Json);
        var paymentId = FakeRazorpayPaymentGateway.BuildTestPaymentId(order!.RazorpayOrderId!);
        var signature = FakeRazorpayPaymentGateway.BuildTestSignature(order.RazorpayOrderId!, paymentId);
        var verify = await customer.PostAsJsonAsync("/api/payments/razorpay/verify", new
        {
            internalOrderId = orderId,
            razorpayOrderId = order.RazorpayOrderId,
            razorpayPaymentId = paymentId,
            razorpaySignature = signature
        });
        verify.EnsureSuccessStatusCode();
    }

    private async Task<Guid> PublishProductAsync(string name, ProductType type)
    {
        var admin = _factory.CreateClient();
        AuthTests.WithToken(admin, await AuthTests.LoginAsync(admin));
        var created = await admin.PostAsJsonAsync("/api/products", new
        {
            name,
            category = "Amigurumi",
            price = 799,
            productType = type.ToString(),
            availableStock = 50
        });
        created.EnsureSuccessStatusCode();
        var product = await created.Content.ReadFromJsonAsync<ProductResponse>(AuthTests.Json);
        await admin.PostAsync($"/api/products/{product!.Id}/publish", null);
        return product.Id;
    }

    private async Task<int> CountOrdersAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ViviDbContext>();
        return await db.Orders.CountAsync();
    }

    private static string NextPhone() => (8200000000L + Interlocked.Increment(ref _phones)).ToString();

    private static AddressDto Address(string city) => new(
        "Asha Kumar",
        "9876500001",
        "12 Race Course",
        city,
        "Tamil Nadu",
        "641001");

    private sealed record AddressDto(
        string FullName,
        string PhoneNumber,
        string AddressLine1,
        string City,
        string State,
        string PinCode);
}

[CollectionDefinition("Delivery", DisableParallelization = true)]
public sealed class DeliveryCollection : ICollectionFixture<ApiFactory>;
