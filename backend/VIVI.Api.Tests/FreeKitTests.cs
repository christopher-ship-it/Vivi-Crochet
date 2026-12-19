using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VIVI.Api.DTOs.Enrollments;
using VIVI.Api.DTOs.Orders;
using VIVI.Api.DTOs.Products;
using VIVI.Core.Enums;
using VIVI.Infrastructure.Commerce;
using VIVI.Infrastructure.Data;
using Xunit;

namespace VIVI.Api.Tests;

/// <summary>The free beginner kit that comes with the launch-price bundle.</summary>
public sealed class FreeKitTests
{
    private static int _phones;

    private static string NextPhone() => $"75{Interlocked.Increment(ref _phones):D8}";

    private static async Task<Guid> SetUpKitAsync(ApiFactory factory)
    {
        var admin = factory.CreateClient();
        AuthTests.WithToken(admin, await AuthTests.LoginAsync(admin));
        var created = await admin.PostAsJsonAsync("/api/products", new
        {
            name = "Beginner kit",
            category = "Tools",
            price = 499,
            productType = "Resell",
            availableStock = 5
        });
        created.EnsureSuccessStatusCode();
        var product = await created.Content.ReadFromJsonAsync<ProductResponse>(AuthTests.Json);
        (await admin.PostAsync($"/api/products/{product!.Id}/publish", null)).EnsureSuccessStatusCode();

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ViviDbContext>();
        var offer = await db.LaunchOfferCounters.SingleAsync(c => c.CourseId == DatabaseSeeder.Catalog.BundleId);
        offer.FreeKitProductId = product.Id;
        await db.SaveChangesAsync();
        return product.Id;
    }

    private static async Task<(HttpClient Customer, CreateOrderResponse Order)> BuyBundleAsync(ApiFactory factory, bool withAddress)
    {
        var customer = await AuthTests.LoginCustomerAsync(factory.CreateClient(), NextPhone());
        var response = await customer.PostAsJsonAsync("/api/orders", new
        {
            items = new[] { new { itemType = "CourseBundle", courseId = DatabaseSeeder.Catalog.BundleId, quantity = 1 } },
            shippingAddress = withAddress
                ? new
                {
                    fullName = "Asha Kumar",
                    phoneNumber = "9876500001",
                    addressLine1 = "12 Race Course",
                    city = "Salem",
                    state = "Tamil Nadu",
                    pinCode = "636001"
                }
                : null
        });
        response.EnsureSuccessStatusCode();
        return (customer, (await response.Content.ReadFromJsonAsync<CreateOrderResponse>(AuthTests.Json))!);
    }

    private static async Task PayAsync(HttpClient customer, CreateOrderResponse order)
    {
        var paymentId = FakeRazorpayPaymentGateway.BuildTestPaymentId(order.RazorpayOrderId);
        (await customer.PostAsJsonAsync("/api/payments/razorpay/verify", new
        {
            internalOrderId = order.OrderId,
            razorpayOrderId = order.RazorpayOrderId,
            razorpayPaymentId = paymentId,
            razorpaySignature = FakeRazorpayPaymentGateway.BuildTestSignature(order.RazorpayOrderId, paymentId)
        })).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task Bundle_with_address_gets_the_kit_free_with_free_delivery()
    {
        await using var factory = new ApiFactory();
        var kitId = await SetUpKitAsync(factory);

        var shown = await factory.CreateClient()
            .GetFromJsonAsync<VIVI.Api.DTOs.Offers.FoundingMembershipOfferResponse>("/api/offers/founding-membership", AuthTests.Json);
        Assert.Equal("Beginner kit", shown!.FreeKitName);
        Assert.Equal(499, shown.FreeKitPrice);

        var (customer, order) = await BuyBundleAsync(factory, withAddress: true);
        Assert.Equal(999, order.TotalAmount);
        await PayAsync(customer, order);

        // Product orders in admin lists whatever has physical items.
        var admin = factory.CreateClient();
        AuthTests.WithToken(admin, await AuthTests.LoginAsync(admin));
        var list = await admin.GetFromJsonAsync<List<System.Text.Json.JsonElement>>("/api/admin/orders", AuthTests.Json);
        var row = list!.Single(o => o.GetProperty("id").GetGuid() == order.OrderId);
        Assert.True(row.GetProperty("hasPhysicalItems").GetBoolean());
        Assert.Equal("Confirmed", row.GetProperty("status").GetString());

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ViviDbContext>();
        var saved = await db.Orders.Include(o => o.Items).SingleAsync(o => o.Id == order.OrderId);
        var line = saved.Items.Single(i => i.ItemType == OrderItemType.Product);
        Assert.Equal(kitId, line.ProductId);
        Assert.Equal(0, line.TotalAmount);
        Assert.Equal(0, saved.ShippingAmount);
        Assert.Equal("Salem", saved.ShipCity);
        Assert.Equal(4, (await db.Products.SingleAsync(p => p.Id == kitId)).AvailableStock);
    }

    [Fact]
    public async Task An_option_of_a_listing_can_be_the_free_kit()
    {
        await using var factory = new ApiFactory();
        var listingId = await SetUpKitAsync(factory);
        var admin = factory.CreateClient();
        AuthTests.WithToken(admin, await AuthTests.LoginAsync(admin));
        var created = await admin.PostAsJsonAsync("/api/products", new
        {
            name = "Beginner kit",
            category = "Tools",
            price = 199,
            productType = "Resell",
            availableStock = 5,
            parentProductId = listingId,
            colourName = "Basic"
        });
        created.EnsureSuccessStatusCode();
        var option = await created.Content.ReadFromJsonAsync<ProductResponse>(AuthTests.Json);
        (await admin.PostAsync($"/api/products/{option!.Id}/publish", null)).EnsureSuccessStatusCode();

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ViviDbContext>();
            (await db.LaunchOfferCounters.SingleAsync(c => c.CourseId == DatabaseSeeder.Catalog.BundleId)).FreeKitProductId = option.Id;
            await db.SaveChangesAsync();
        }

        var shown = await factory.CreateClient()
            .GetFromJsonAsync<VIVI.Api.DTOs.Offers.FoundingMembershipOfferResponse>("/api/offers/founding-membership", AuthTests.Json);
        Assert.Equal("Beginner kit · Basic", shown!.FreeKitName);
        Assert.Equal(199, shown.FreeKitPrice);
    }

    [Fact]
    public async Task Bundle_without_address_still_sells_but_without_the_kit()
    {
        await using var factory = new ApiFactory();
        await SetUpKitAsync(factory);

        var (_, order) = await BuyBundleAsync(factory, withAddress: false);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ViviDbContext>();
        Assert.False(await db.OrderItems.AnyAsync(i => i.OrderId == order.OrderId && i.ProductId != null));
    }

    [Fact]
    public async Task Kit_selling_out_before_payment_does_not_block_the_course()
    {
        await using var factory = new ApiFactory();
        var kitId = await SetUpKitAsync(factory);
        var (customer, order) = await BuyBundleAsync(factory, withAddress: true);

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ViviDbContext>();
            (await db.Products.SingleAsync(p => p.Id == kitId)).AvailableStock = 0;
            await db.SaveChangesAsync();
        }

        await PayAsync(customer, order);

        var enrollments = await customer.GetFromJsonAsync<List<EnrollmentResponse>>("/api/me/enrollments", AuthTests.Json);
        Assert.NotEmpty(enrollments!);
    }
}
