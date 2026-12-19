using System.Text.Json.Serialization;
using VIVI.Core.Enums;

namespace VIVI.Api.DTOs.Products;

public sealed class ProductRequest
{
    public string Name { get; set; } = string.Empty;
    /// <summary>Optional unique product code (e.g. DIS039). Blank clears it.</summary>
    public string? ProductCode { get; set; }
    public string Category { get; set; } = string.Empty;
    public string? Description { get; set; }
    public int Price { get; set; }
    public int? Mrp { get; set; }
    public string? Spec1 { get; set; }
    public string? Spec2 { get; set; }
    public string? BallWeight { get; set; }
    public string? YarnLength { get; set; }
    public string? CrochetHookSize { get; set; }
    public string? FibreBlend { get; set; }
    public string? YarnWeight { get; set; }
    public string? NeedleSize { get; set; }
    public string? ColourName { get; set; }
    public string? ColourHex { get; set; }
    /// <summary>When set, creates/updates this product as a variant of the parent listing.</summary>
    public Guid? ParentProductId { get; set; }
    /// <summary>Option label on a parent listing (e.g. "Colour"). Ignored on variants.</summary>
    public string? VariantOptionName { get; set; }
    public Guid? CourseId { get; set; }
    public int SortOrder { get; set; }
    public ProductType ProductType { get; set; } = ProductType.Handmade;
    public int AvailableStock { get; set; }
    /// <summary>Configured Crochet Essentials product ids (Handmade only). Max 3.</summary>
    public IReadOnlyList<Guid>? RecommendedEssentialIds { get; set; }
}

/// <summary>Compact variant SKU shown under a parent listing.</summary>
public sealed class ProductVariantSummary
{
    public Guid Id { get; set; }
    public string? ProductCode { get; set; }
    public string? ColourName { get; set; }
    public string? ColourHex { get; set; }
    public string? Description { get; set; }
    public int Price { get; set; }
    public int? Mrp { get; set; }
    public string? ImageUrl { get; set; }
    /// <summary>Small copy of the variant photo for cards; null for older photos (fall back to ImageUrl).</summary>
    public string? ThumbUrl { get; set; }
    public int AvailableStock { get; set; }
    public ProductStatus Status { get; set; }
    public int SortOrder { get; set; }
}

public sealed class HomeShopSlide
{
    public Guid Id { get; set; }
    public string ImageUrl { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public int Price { get; set; }
}

/// <summary>Everything the app's Home screen needs from the catalogue, without the full product list.</summary>
public sealed class HomeSummaryResponse
{
    /// <summary>Up to 8 photos, one product per category in turn. Small copy when one exists.</summary>
    public IReadOnlyList<HomeShopSlide> ShopSlides { get; set; } = Array.Empty<HomeShopSlide>();
    /// <summary>Courses that published shop products link to, in shop order.</summary>
    public IReadOnlyList<Guid> LinkedCourseIds { get; set; } = Array.Empty<Guid>();
}

public sealed class ProductImageUploadUrlRequest
{
    public string FileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = string.Empty;
    public long FileSizeBytes { get; set; }
}

public sealed class ProductImageUploadUrlResponse
{
    public string UploadUrl { get; set; } = string.Empty;
    public DateTimeOffset ExpiresAt { get; set; }
    public string BlobPath { get; set; } = string.Empty;
    public long MaxFileSizeBytes { get; set; }
    /// <summary>Optional: upload a small image/webp copy here, then pass ThumbBlobPath to image-upload-complete.</summary>
    public string? ThumbUploadUrl { get; set; }
    public string? ThumbBlobPath { get; set; }
}

public sealed class ProductImageUploadCompleteRequest
{
    public string BlobPath { get; set; } = string.Empty;
    public long FileSizeBytes { get; set; }
    public string ContentType { get; set; } = string.Empty;
    /// <summary>When true, this image becomes the main shop image after upload.</summary>
    public bool SetAsMain { get; set; }
    /// <summary>Set only when the thumbnail was uploaded to the ThumbUploadUrl; ignored if missing in storage.</summary>
    public string? ThumbBlobPath { get; set; }
    public long ThumbFileSizeBytes { get; set; }
}

public sealed class ProductImageResponse
{
    public Guid Id { get; set; }
    public string Url { get; set; } = string.Empty;
    public string BlobPath { get; set; } = string.Empty;
    public string? ThumbBlobPath { get; set; }
    /// <summary>Resolved small copy; null for older photos (clients fall back to Url).</summary>
    public string? ThumbUrl { get; set; }
    public int SortOrder { get; set; }
    public bool IsMain { get; set; }
}

public sealed class LinkedCourseSummary
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public int Price { get; set; }
    public int VideoCount { get; set; }
    public string? Level { get; set; }
}

public sealed class RecommendedEssentialSummary
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public int Price { get; set; }
    public string? ImageUrl { get; set; }
    public int AvailableStock { get; set; }
}

public sealed class ProductResponse
{
    public Guid Id { get; set; }
    public string? ProductCode { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public string? Description { get; set; }
    public int Price { get; set; }
    public int? Mrp { get; set; }
    /// <summary>Resolved URL of the main product image (backward compatible).</summary>
    public string? ImageUrl { get; set; }
    /// <summary>Small (~400 px) main image for lists/cards. Null when none exists; fall back to <see cref="ImageUrl"/>.</summary>
    public string? ThumbUrl { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public IReadOnlyList<ProductImageResponse> Images { get; set; } = Array.Empty<ProductImageResponse>();
    public string? Spec1 { get; set; }
    public string? Spec2 { get; set; }
    public string? BallWeight { get; set; }
    public string? YarnLength { get; set; }
    public string? CrochetHookSize { get; set; }
    public string? FibreBlend { get; set; }
    public string? YarnWeight { get; set; }
    public string? NeedleSize { get; set; }
    public string? ColourName { get; set; }
    public string? ColourHex { get; set; }
    public Guid? ParentProductId { get; set; }
    public string? VariantOptionName { get; set; }
    /// <summary>Number of variant SKUs (list views). Detail responses also populate <see cref="Variants"/>.</summary>
    public int VariantCount { get; set; }
    /// <summary>Ordered variant SKUs when this is a parent (or siblings when this is a variant).</summary>
    public IReadOnlyList<ProductVariantSummary> Variants { get; set; } = Array.Empty<ProductVariantSummary>();
    public Guid? CourseId { get; set; }
    public LinkedCourseSummary? LinkedCourse { get; set; }
    public int SortOrder { get; set; }
    public ProductType ProductType { get; set; }
    public int AvailableStock { get; set; }
    /// <summary>Alias of <see cref="AvailableStock"/>.</summary>
    public int Stock => AvailableStock;
    public ProductStatus Status { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    /// <summary>Configured Crochet Essentials for cart/product recommendations.</summary>
    public IReadOnlyList<RecommendedEssentialSummary> RecommendedEssentials { get; set; }
        = Array.Empty<RecommendedEssentialSummary>();
}
