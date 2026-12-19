using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using VIVI.Api.DTOs.Products;
using VIVI.Core.Entities;
using VIVI.Infrastructure.Data;
using Xunit;

namespace VIVI.Api.Tests;

/// <summary>Option photos have small copies; the app needs their links to load quickly.</summary>
public sealed class VariantThumbTests
{
    [Fact]
    public async Task Options_come_with_their_small_photo_in_the_list_and_the_detail()
    {
        await using var factory = new ApiFactory();
        var admin = factory.CreateClient();
        AuthTests.WithToken(admin, await AuthTests.LoginAsync(admin));

        async Task<Guid> CreateAsync(Guid? parentId)
        {
            var created = await admin.PostAsJsonAsync("/api/products", new
            {
                name = "Thumb kit",
                category = "Kit",
                price = 199,
                productType = "Resell",
                availableStock = 5,
                parentProductId = parentId,
                colourName = parentId is null ? null : "Beginner"
            });
            created.EnsureSuccessStatusCode();
            var id = (await created.Content.ReadFromJsonAsync<ProductResponse>(AuthTests.Json))!.Id;
            (await admin.PostAsync($"/api/products/{id}/publish", null)).EnsureSuccessStatusCode();
            return id;
        }

        var listingId = await CreateAsync(null);
        var optionId = await CreateAsync(listingId);

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ViviDbContext>();
            db.ProductImages.Add(new ProductImage
            {
                Id = Guid.NewGuid(),
                ProductId = optionId,
                BlobPath = $"products/{optionId}/a.webp",
                ThumbBlobPath = $"products/{optionId}/a-thumb.webp",
                IsMain = true
            });
            await db.SaveChangesAsync();
        }

        var anonymous = factory.CreateClient();
        var list = await anonymous.GetFromJsonAsync<List<ProductResponse>>("/api/products?productType=Resell", AuthTests.Json);
        Assert.NotNull(list!.Single(p => p.Id == listingId).Variants.Single().ThumbUrl);
        var detail = await anonymous.GetFromJsonAsync<ProductResponse>($"/api/products/{listingId}", AuthTests.Json);
        Assert.NotNull(detail!.Variants.Single().ThumbUrl);
    }
}
