namespace VIVI.Core.Entities;

public sealed class LaunchOfferCounter
{
    public Guid Id { get; set; }
    public Guid CourseId { get; set; }
    public string OfferName { get; set; } = "VIVI Founding Membership";
    public bool IsActive { get; set; } = true;
    /// <summary>False hides the offer from the app's Offers tab and stops selling its launch price everywhere.</summary>
    public bool IsVisible { get; set; } = true;
    /// <summary>The launch price (and member slots) are only sold while the offer is both active and shown.</summary>
    public bool SellsLaunchPrice => IsActive && IsVisible;
    /// <summary>Admin-editable caption for the launch price (e.g. "Founding price"). Defaults to "Launch price".</summary>
    public string PriceLabel { get; set; } = "Launch price";
    /// <summary>Optional app badge text while the offer is live (e.g. "LAUNCH OFFER · FIRST 100 USERS"). Null uses the app default.</summary>
    public string? BadgeText { get; set; }
    /// <summary>Optional app badge text once the offer has ended or sold out (e.g. "LAUNCH OFFER ENDED"). Null uses the app default.</summary>
    public string? EndedBadgeText { get; set; }
    /// <summary>"Free beginner kit" caption in the app's offer header. Null hides it.</summary>
    public string? FreeKitText { get; set; }
    /// <summary>Product added to the order at ₹0 when this offer is bought. Null means no free kit.</summary>
    public Guid? FreeKitProductId { get; set; }
    public int LaunchLimit { get; set; } = 100;
    public int LaunchPrice { get; set; }
    public int RegularPriceAfterLaunch { get; set; }
    public int Mrp { get; set; }
    public int CompletedPurchaseCount { get; set; }
    /// <summary>Price a student pays with a valid <see cref="StudentCode"/>. Independent of the 100 launch slots.</summary>
    public int StudentPrice { get; set; } = 999;
    /// <summary>Students enrolled so far; the post-increment value is the student's member number.</summary>
    public int StudentCompletedCount { get; set; }
    /// <summary>Membership access window in days, applied to every course (and the viral project) granted by this offer — independent of each course's own AccessDays.</summary>
    public int AccessDurationDays { get; set; } = 365;
    /// <summary>The ProjectCourse ("Viral Project") granted free with this offer. Null if none configured.</summary>
    public Guid? ViralProjectCourseId { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    public Course? Course { get; set; }
    public Course? ViralProjectCourse { get; set; }
}
