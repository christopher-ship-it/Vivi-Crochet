using Microsoft.EntityFrameworkCore;
using VIVI.Core;
using VIVI.Core.Entities;

namespace VIVI.Infrastructure.Data;

public sealed class ViviDbContext : DbContext
{
    public ViviDbContext(DbContextOptions<ViviDbContext> options) : base(options)
    {
    }

    /// <summary>Every new customer gets a unique customer ID (VC-…) no matter where it is created.</summary>
    public override async Task<int> SaveChangesAsync(
        bool acceptAllChangesOnSuccess,
        CancellationToken cancellationToken = default)
    {
        foreach (var customer in NewCustomersWithoutCode())
            customer.CustomerCode = await UnusedCustomerCodeAsync(cancellationToken);
        return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        foreach (var customer in NewCustomersWithoutCode())
            customer.CustomerCode = UnusedCustomerCodeAsync(CancellationToken.None).GetAwaiter().GetResult();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    private List<Customer> NewCustomersWithoutCode() =>
        ChangeTracker.Entries<Customer>()
            .Where(e => e.State == EntityState.Added && string.IsNullOrEmpty(e.Entity.CustomerCode))
            .Select(e => e.Entity)
            .ToList();

    /// <summary>A code no tracked or stored customer has (the unique index is the final guard).</summary>
    public async Task<string> UnusedCustomerCodeAsync(CancellationToken cancellationToken)
    {
        var pending = ChangeTracker.Entries<Customer>()
            .Select(e => e.Entity.CustomerCode)
            .Where(c => !string.IsNullOrEmpty(c))
            .ToHashSet();

        while (true)
        {
            var code = PublicIds.NewCustomerCode();
            if (pending.Contains(code))
                continue;
            if (!await Customers.AsNoTracking().AnyAsync(c => c.CustomerCode == code, cancellationToken))
                return code;
        }
    }

    public DbSet<AdminUser> AdminUsers => Set<AdminUser>();
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<Course> Courses => Set<Course>();
    public DbSet<Video> Videos => Set<Video>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<ProductImage> ProductImages => Set<ProductImage>();
    public DbSet<ProductEssentialLink> ProductEssentialLinks => Set<ProductEssentialLink>();
    public DbSet<OtpChallenge> OtpChallenges => Set<OtpChallenge>();
    public DbSet<PasswordResetChallenge> PasswordResetChallenges => Set<PasswordResetChallenge>();
    public DbSet<EmailVerificationChallenge> EmailVerificationChallenges => Set<EmailVerificationChallenge>();
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<OrderItem> OrderItems => Set<OrderItem>();
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<CourseEnrollment> CourseEnrollments => Set<CourseEnrollment>();
    public DbSet<CourseBundleItem> CourseBundleItems => Set<CourseBundleItem>();
    public DbSet<CoursePrice> CoursePrices => Set<CoursePrice>();
    public DbSet<LaunchOfferCounter> LaunchOfferCounters => Set<LaunchOfferCounter>();
    public DbSet<LaunchMembership> LaunchMemberships => Set<LaunchMembership>();
    public DbSet<StudentCode> StudentCodes => Set<StudentCode>();
    public DbSet<IntroVideo> IntroVideos => Set<IntroVideo>();
    public DbSet<ShopSettings> ShopSettings => Set<ShopSettings>();
    public DbSet<EmailNotification> EmailNotifications => Set<EmailNotification>();
    public DbSet<OrderDeliveryUpdate> OrderDeliveryUpdates => Set<OrderDeliveryUpdate>();
    public DbSet<LiveWeek> LiveWeeks => Set<LiveWeek>();
    public DbSet<LiveWeekSlot> LiveWeekSlots => Set<LiveWeekSlot>();
    public DbSet<LiveBooking> LiveBookings => Set<LiveBooking>();
    public DbSet<LiveTutorDefault> LiveTutorDefaults => Set<LiveTutorDefault>();
    public DbSet<LiveSettings> LiveSettings => Set<LiveSettings>();
    public DbSet<LiveCourse> LiveCourses => Set<LiveCourse>();
    public DbSet<LiveEnquiry> LiveEnquiries => Set<LiveEnquiry>();
    public DbSet<LiveSessionDefinition> LiveSessionDefinitions => Set<LiveSessionDefinition>();
    public DbSet<SupportInquiry> SupportInquiries => Set<SupportInquiry>();
    public DbSet<DevicePushToken> DevicePushTokens => Set<DevicePushToken>();
    public DbSet<AppIssue> AppIssues => Set<AppIssue>();
    public DbSet<AppFeedback> AppFeedbacks => Set<AppFeedback>();
    public DbSet<ScreenTapCell> ScreenTapCells => Set<ScreenTapCell>();
    public DbSet<VideoProgress> VideoProgress => Set<VideoProgress>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AdminUser>(entity =>
        {
            entity.ToTable("AdminUsers");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Email).HasMaxLength(256).IsRequired();
            entity.Property(x => x.PasswordHash).HasMaxLength(200).IsRequired();
            entity.Property(x => x.Name).HasMaxLength(120).IsRequired();
            entity.Property(x => x.Role).HasConversion<int>().IsRequired();
            entity.HasIndex(x => x.Email).IsUnique();
        });

        modelBuilder.Entity<Category>(entity =>
        {
            entity.ToTable("Categories");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Name).HasMaxLength(80).IsRequired();
            entity.Property(x => x.Description).HasMaxLength(400);
            entity.HasIndex(x => x.Name).IsUnique();
            entity.HasIndex(x => x.SortOrder);
        });

        modelBuilder.Entity<Course>(entity =>
        {
            entity.ToTable("Courses");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Name).HasMaxLength(160).IsRequired();
            entity.Property(x => x.Type).HasConversion<int>().IsRequired();
            entity.Property(x => x.Level).HasMaxLength(160);
            entity.Property(x => x.Description).HasMaxLength(400);
            entity.Property(x => x.About).HasMaxLength(2000);
            entity.Property(x => x.Tagline).HasMaxLength(200);
            entity.Property(x => x.Topics).HasMaxLength(2000);
            entity.Property(x => x.Languages).HasMaxLength(200);
            entity.Property(x => x.ThumbnailUrl).HasMaxLength(512);
            entity.Property(x => x.SortOrder).IsRequired();
            entity.Property(x => x.Status).HasConversion<int>().IsRequired();
            entity.HasIndex(x => x.Status);
            entity.HasIndex(x => x.CategoryId);
            entity.HasIndex(x => new { x.CategoryId, x.SortOrder });
            entity.HasIndex(x => x.Name);

            entity.HasOne(x => x.Category)
                .WithMany(x => x.Courses)
                .HasForeignKey(x => x.CategoryId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasOne(x => x.CreatedByUser)
                .WithMany(x => x.CreatedCourses)
                .HasForeignKey(x => x.CreatedBy)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Video>(entity =>
        {
            entity.ToTable("Videos");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Title).HasMaxLength(200).IsRequired();
            entity.Property(x => x.Description).HasMaxLength(1000);
            entity.Property(x => x.BlobPath).HasMaxLength(512).IsRequired();
            entity.Property(x => x.OriginalBlobPath).HasMaxLength(512).IsRequired();
            entity.Property(x => x.ThumbnailBlobPath).HasMaxLength(512);
            entity.Property(x => x.VideoFileName).HasMaxLength(260).IsRequired();
            entity.Property(x => x.ContentType).HasMaxLength(80).IsRequired();
            entity.Property(x => x.PlayableContentType).HasMaxLength(80);
            entity.Property(x => x.TranscodeStatus).HasConversion<int>().IsRequired();
            entity.Property(x => x.TranscodeError).HasMaxLength(1000);
            entity.Property(x => x.PatternPdfBlobPath).HasMaxLength(512);
            entity.Property(x => x.Status).HasConversion<int>().IsRequired();
            entity.HasIndex(x => x.Status);
            entity.HasIndex(x => x.TranscodeStatus);
            entity.HasIndex(x => new { x.CourseId, x.SortOrder });
            entity.HasIndex(x => x.BlobPath).IsUnique();

            entity.HasOne(x => x.Course)
                .WithMany(x => x.Videos)
                .HasForeignKey(x => x.CourseId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(x => x.CreatedByUser)
                .WithMany(x => x.CreatedVideos)
                .HasForeignKey(x => x.CreatedBy)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Product>(entity =>
        {
            entity.ToTable("Products");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Name).HasMaxLength(160).IsRequired();
            entity.Property(x => x.ProductCode).HasMaxLength(40);
            entity.HasIndex(x => x.ProductCode).IsUnique().HasFilter("[ProductCode] IS NOT NULL");
            entity.Property(x => x.Category).HasMaxLength(80).IsRequired();
            entity.Property(x => x.Description).HasMaxLength(2000);
            entity.Property(x => x.ImageUrl).HasMaxLength(512);
            entity.Property(x => x.Spec1).HasMaxLength(120);
            entity.Property(x => x.Spec2).HasMaxLength(120);
            entity.Property(x => x.BallWeight).HasMaxLength(40);
            entity.Property(x => x.YarnLength).HasMaxLength(40);
            entity.Property(x => x.CrochetHookSize).HasMaxLength(40);
            entity.Property(x => x.FibreBlend).HasMaxLength(80);
            entity.Property(x => x.YarnWeight).HasMaxLength(40);
            entity.Property(x => x.NeedleSize).HasMaxLength(40);
            entity.Property(x => x.ColourName).HasMaxLength(40);
            entity.Property(x => x.ColourHex).HasMaxLength(7);
            entity.Property(x => x.VariantOptionName).HasMaxLength(40);
            entity.Property(x => x.ProductType).HasConversion<int>().IsRequired();
            entity.Property(x => x.AvailableStock).IsRequired();
            entity.Property(x => x.Status).HasConversion<int>().IsRequired();
            entity.HasIndex(x => x.Status);
            entity.HasIndex(x => x.Category);
            entity.HasIndex(x => x.ProductType);
            entity.HasIndex(x => x.SortOrder);
            entity.HasIndex(x => x.ParentProductId);

            entity.HasOne(x => x.Course)
                .WithMany()
                .HasForeignKey(x => x.CourseId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasOne(x => x.Parent)
                .WithMany(x => x.Variants)
                .HasForeignKey(x => x.ParentProductId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ProductImage>(entity =>
        {
            entity.ToTable("ProductImages");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.BlobPath).HasMaxLength(512).IsRequired();
            entity.Property(x => x.ThumbBlobPath).HasMaxLength(512);
            entity.HasIndex(x => x.ProductId);
            entity.HasIndex(x => new { x.ProductId, x.IsMain });
            entity.HasIndex(x => new { x.ProductId, x.SortOrder });

            entity.HasOne(x => x.Product)
                .WithMany(x => x.Images)
                .HasForeignKey(x => x.ProductId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ProductEssentialLink>(entity =>
        {
            entity.ToTable("ProductEssentialLinks");
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => new { x.SourceProductId, x.EssentialProductId }).IsUnique();
            entity.HasIndex(x => new { x.SourceProductId, x.SortOrder });

            entity.HasOne(x => x.SourceProduct)
                .WithMany(x => x.EssentialLinks)
                .HasForeignKey(x => x.SourceProductId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(x => x.EssentialProduct)
                .WithMany()
                .HasForeignKey(x => x.EssentialProductId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<OtpChallenge>(entity =>
        {
            entity.ToTable("OtpChallenges");
            entity.HasIndex(x => x.CreatedAt);
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Phone).HasMaxLength(10).IsRequired();
            entity.Property(x => x.ProviderSessionId).HasMaxLength(120).IsRequired();
            entity.HasIndex(x => x.Phone);
            entity.HasIndex(x => x.ExpiresAt);
        });

        modelBuilder.Entity<PasswordResetChallenge>(entity =>
        {
            entity.ToTable("PasswordResetChallenges");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Email).HasMaxLength(256).IsRequired();
            entity.Property(x => x.CodeHash).HasMaxLength(64).IsRequired();
            entity.HasIndex(x => x.Email);
            entity.HasIndex(x => x.ExpiresAt);
        });

        modelBuilder.Entity<EmailVerificationChallenge>(entity =>
        {
            entity.ToTable("EmailVerificationChallenges");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Email).HasMaxLength(256).IsRequired();
            entity.Property(x => x.CodeHash).HasMaxLength(64).IsRequired();
            entity.HasIndex(x => x.CustomerId);
            entity.HasIndex(x => x.Email);
            entity.HasIndex(x => x.ExpiresAt);
            entity.HasOne(x => x.Customer)
                .WithMany()
                .HasForeignKey(x => x.CustomerId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Customer>(entity =>
        {
            entity.ToTable("Customers");
            entity.HasIndex(x => x.CreatedAt);
            entity.HasKey(x => x.Id);
            entity.Property(x => x.CustomerCode).HasMaxLength(16);
            entity.HasIndex(x => x.CustomerCode).IsUnique();
            entity.Property(x => x.FullName).HasMaxLength(120).IsRequired();
            entity.Property(x => x.PhoneNumber).HasMaxLength(20);
            entity.Property(x => x.Email).HasMaxLength(256).IsRequired();
            entity.Property(x => x.Country).HasMaxLength(80);
            entity.Property(x => x.State).HasMaxLength(80);
            entity.Property(x => x.City).HasMaxLength(80);
            entity.Property(x => x.LanguageCode).HasMaxLength(8);
            entity.Property(x => x.CountryCode).HasMaxLength(2);
            entity.Property(x => x.AppVersion).HasMaxLength(60);
            entity.Property(x => x.AuthMethod).HasConversion<int>().IsRequired();
            entity.Property(x => x.ShipFullName).HasMaxLength(120);
            entity.Property(x => x.ShipPhone).HasMaxLength(20);
            entity.Property(x => x.ShipAddressLine1).HasMaxLength(200);
            entity.Property(x => x.ShipAddressLine2).HasMaxLength(200);
            entity.Property(x => x.ShipLandmark).HasMaxLength(120);
            entity.Property(x => x.ShipAddressTag).HasMaxLength(40);
            entity.Property(x => x.ShipCity).HasMaxLength(80);
            entity.Property(x => x.ShipState).HasMaxLength(80);
            entity.Property(x => x.ShipPinCode).HasMaxLength(12);
            entity.Property(x => x.ShipCountry).HasMaxLength(80);
            entity.HasIndex(x => x.PhoneNumber)
                .IsUnique()
                .HasFilter("[PhoneNumber] IS NOT NULL");
            entity.HasIndex(x => x.UserId).IsUnique();
            entity.HasIndex(x => x.Email).IsUnique();

            entity.HasOne(x => x.User)
                .WithOne(x => x.CustomerProfile)
                .HasForeignKey<Customer>(x => x.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<DevicePushToken>(entity =>
        {
            entity.ToTable("DevicePushTokens");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.ExpoPushToken).HasMaxLength(200).IsRequired();
            entity.Property(x => x.Platform).HasMaxLength(20).IsRequired();
            entity.HasIndex(x => x.ExpoPushToken).IsUnique();
            entity.HasIndex(x => x.CustomerId);
            entity.HasOne(x => x.Customer)
                .WithMany(c => c.DevicePushTokens)
                .HasForeignKey(x => x.CustomerId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Order>(entity =>
        {
            entity.ToTable("Orders");
            entity.HasIndex(x => x.CreatedAt);
            entity.HasKey(x => x.Id);
            entity.Property(x => x.OrderNumber).HasMaxLength(32).IsRequired();
            entity.Property(x => x.Currency).HasMaxLength(3).IsRequired();
            entity.Property(x => x.RazorpayOrderId).HasMaxLength(64);
            entity.Property(x => x.Subtotal).HasPrecision(18, 2);
            entity.Property(x => x.DiscountAmount).HasPrecision(18, 2);
            entity.Property(x => x.TaxAmount).HasPrecision(18, 2);
            entity.Property(x => x.ShippingAmount).HasPrecision(18, 2);
            entity.Property(x => x.TotalAmount).HasPrecision(18, 2);
            entity.Property(x => x.Status).HasConversion<int>().IsRequired();
            entity.Property(x => x.InventoryDeducted).IsRequired();
            entity.Property(x => x.ShipFullName).HasMaxLength(120);
            entity.Property(x => x.ShipPhone).HasMaxLength(20);
            entity.Property(x => x.ShipAddressLine1).HasMaxLength(200);
            entity.Property(x => x.ShipAddressLine2).HasMaxLength(200);
            entity.Property(x => x.ShipLandmark).HasMaxLength(120);
            entity.Property(x => x.ShipCity).HasMaxLength(80);
            entity.Property(x => x.ShipState).HasMaxLength(80);
            entity.Property(x => x.ShipPinCode).HasMaxLength(12);
            entity.Property(x => x.ShipCountry).HasMaxLength(80);
            entity.Property(x => x.DeliveryDateOverrideReason).HasMaxLength(400);
            entity.HasIndex(x => x.OrderNumber).IsUnique();
            entity.HasIndex(x => x.RazorpayOrderId).IsUnique().HasFilter("[RazorpayOrderId] IS NOT NULL");
            entity.HasIndex(x => x.CustomerId);
            entity.HasIndex(x => x.Status);

            entity.HasOne(x => x.Customer)
                .WithMany(x => x.Orders)
                .HasForeignKey(x => x.CustomerId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(x => x.DeliveryDateOverriddenByUser)
                .WithMany()
                .HasForeignKey(x => x.DeliveryDateOverriddenBy)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<OrderDeliveryUpdate>(entity =>
        {
            entity.ToTable("OrderDeliveryUpdates");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Reason).HasMaxLength(400);
            entity.HasIndex(x => x.OrderId);
            entity.HasIndex(x => x.ChangedAt);

            entity.HasOne(x => x.Order)
                .WithMany(x => x.DeliveryUpdates)
                .HasForeignKey(x => x.OrderId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(x => x.ChangedByUser)
                .WithMany()
                .HasForeignKey(x => x.ChangedBy)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<OrderItem>(entity =>
        {
            entity.ToTable("OrderItems");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.ItemType).HasConversion<int>().IsRequired();
            entity.Property(x => x.UnitPrice).HasPrecision(18, 2);
            entity.Property(x => x.DiscountAmount).HasPrecision(18, 2);
            entity.Property(x => x.TotalAmount).HasPrecision(18, 2);
            entity.Property(x => x.ItemNameSnapshot).HasMaxLength(200).IsRequired();
            entity.HasIndex(x => x.OrderId);

            entity.HasOne<StudentCode>()
                .WithMany()
                .HasForeignKey(x => x.StudentCodeId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(x => x.Order)
                .WithMany(x => x.Items)
                .HasForeignKey(x => x.OrderId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(x => x.Product)
                .WithMany()
                .HasForeignKey(x => x.ProductId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(x => x.Course)
                .WithMany()
                .HasForeignKey(x => x.CourseId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.Property(x => x.LiveSlotType).HasConversion<int?>();
            entity.HasIndex(x => x.LiveWeekId);
        });

        modelBuilder.Entity<LiveWeek>(entity =>
        {
            entity.ToTable("LiveWeeks");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.BreakWeekday).HasConversion<int?>();
            entity.Property(x => x.TutorName).HasMaxLength(100).IsRequired();
            entity.Property(x => x.TutorPhotoBlobPath).HasMaxLength(500);
            entity.Property(x => x.PriceOverride).HasPrecision(18, 2);
            entity.Property(x => x.LanguageOverride).HasMaxLength(40);
            entity.Property(x => x.LevelOverride).HasMaxLength(40);
            entity.HasIndex(x => new { x.SeasonYear, x.WeekNumber }).IsUnique();
            entity.HasIndex(x => x.StartDate);
        });

        modelBuilder.Entity<LiveSettings>(entity =>
        {
            entity.ToTable("LiveSettings");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.PackagePrice).HasPrecision(18, 2);
            entity.Property(x => x.Language).HasMaxLength(40).IsRequired();
            entity.Property(x => x.Level).HasMaxLength(40).IsRequired();
            entity.Property(x => x.EnquiryWhatsApp).HasMaxLength(20).IsRequired();
        });

        modelBuilder.Entity<LiveEnquiry>(entity =>
        {
            entity.ToTable("LiveEnquiries");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Name).HasMaxLength(120).IsRequired();
            entity.Property(x => x.Email).HasMaxLength(200).IsRequired();
            entity.Property(x => x.Phone).HasMaxLength(30);
            entity.Property(x => x.CourseName).HasMaxLength(80).IsRequired();
            entity.Property(x => x.Price).HasPrecision(18, 2);
            entity.Property(x => x.SlotName).HasMaxLength(100).IsRequired();
            entity.Property(x => x.SlotHours).HasMaxLength(60).IsRequired();
            entity.Property(x => x.PaymentReference).HasMaxLength(120).IsRequired();
            entity.HasIndex(x => x.CreatedAt);
        });

        modelBuilder.Entity<LiveCourse>(entity =>
        {
            entity.ToTable("LiveCourses");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Code).HasMaxLength(40).IsRequired();
            entity.Property(x => x.Name).HasMaxLength(80).IsRequired();
            entity.Property(x => x.Level).HasMaxLength(40).IsRequired();
            entity.Property(x => x.Tagline).HasMaxLength(120).IsRequired();
            entity.Property(x => x.Price).HasPrecision(18, 2);
            entity.Property(x => x.Mrp).HasPrecision(18, 2);
            entity.Property(x => x.LearnJson).IsRequired();
            entity.Property(x => x.ProjectsJson).IsRequired();
            entity.HasIndex(x => x.Code).IsUnique();
        });

        modelBuilder.Entity<LiveSessionDefinition>(entity =>
        {
            entity.ToTable("LiveSessionDefinitions");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.SlotType).HasConversion<int>().IsRequired();
            entity.Property(x => x.Name).HasMaxLength(100).IsRequired();
            entity.Property(x => x.Hours).HasMaxLength(60).IsRequired();
            entity.HasIndex(x => x.SlotType).IsUnique();
        });

        modelBuilder.Entity<LiveTutorDefault>(entity =>
        {
            entity.ToTable("LiveTutorDefaults");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.TutorName).HasMaxLength(100).IsRequired();
            entity.Property(x => x.TutorPhotoBlobPath).HasMaxLength(500);
        });

        modelBuilder.Entity<LiveWeekSlot>(entity =>
        {
            entity.ToTable("LiveWeekSlots");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.SlotType).HasConversion<int>().IsRequired();
            entity.Property(x => x.HoursOverride).HasMaxLength(60);
            entity.HasIndex(x => new { x.LiveWeekId, x.SlotType }).IsUnique();
            entity.Property(x => x.SeatsBooked).IsConcurrencyToken();
            entity.HasOne(x => x.Week)
                .WithMany(w => w.Slots)
                .HasForeignKey(x => x.LiveWeekId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<LiveBooking>(entity =>
        {
            entity.ToTable("LiveBookings");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.SlotType).HasConversion<int>().IsRequired();
            entity.Property(x => x.Status).HasConversion<int>().IsRequired();
            entity.HasIndex(x => new { x.CustomerId, x.LiveWeekId, x.SlotType });
            entity.HasIndex(x => x.OrderId).IsUnique();
            entity.HasOne(x => x.Customer)
                .WithMany()
                .HasForeignKey(x => x.CustomerId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.Week)
                .WithMany(w => w.Bookings)
                .HasForeignKey(x => x.LiveWeekId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.Order)
                .WithMany()
                .HasForeignKey(x => x.OrderId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.OrderItem)
                .WithMany()
                .HasForeignKey(x => x.OrderItemId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Payment>(entity =>
        {
            entity.ToTable("Payments");
            entity.HasIndex(x => x.CreatedAt);
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Provider).HasConversion<int>().IsRequired();
            entity.Property(x => x.ProviderOrderId).HasMaxLength(64).IsRequired();
            entity.Property(x => x.ProviderPaymentId).HasMaxLength(512);
            entity.Property(x => x.Amount).HasPrecision(18, 2);
            entity.Property(x => x.Currency).HasMaxLength(3).IsRequired();
            entity.Property(x => x.Status).HasConversion<int>().IsRequired();
            entity.HasIndex(x => x.OrderId);
            entity.HasIndex(x => x.ProviderPaymentId).IsUnique().HasFilter("[ProviderPaymentId] IS NOT NULL");
            entity.HasIndex(x => x.ProviderOrderId);

            entity.HasOne(x => x.Order)
                .WithMany(x => x.Payments)
                .HasForeignKey(x => x.OrderId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<CourseEnrollment>(entity =>
        {
            entity.ToTable("CourseEnrollments");
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => new { x.CustomerId, x.CourseId, x.OrderItemId }).IsUnique();
            entity.HasIndex(x => new { x.CustomerId, x.CourseId });
            entity.HasIndex(x => x.AccessExpiryDate);

            entity.HasOne(x => x.Customer)
                .WithMany(x => x.Enrollments)
                .HasForeignKey(x => x.CustomerId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(x => x.Course)
                .WithMany()
                .HasForeignKey(x => x.CourseId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(x => x.Order)
                .WithMany()
                .HasForeignKey(x => x.OrderId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(x => x.OrderItem)
                .WithMany(x => x.Enrollments)
                .HasForeignKey(x => x.OrderItemId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<CoursePrice>(entity =>
        {
            entity.ToTable("CoursePrices");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.CountryCode).HasMaxLength(2).IsRequired();
            entity.Property(x => x.Currency).HasMaxLength(3).IsRequired();
            entity.Property(x => x.Price).HasPrecision(12, 2);
            entity.Property(x => x.Mrp).HasPrecision(12, 2);
            entity.Property(x => x.LaunchPrice).HasPrecision(12, 2);
            entity.Property(x => x.RegularPriceAfterLaunch).HasPrecision(12, 2);
            entity.Property(x => x.StudentPrice).HasPrecision(12, 2);
            entity.HasIndex(x => new { x.CourseId, x.CountryCode }).IsUnique();

            entity.HasOne(x => x.Course)
                .WithMany(x => x.MarketPrices)
                .HasForeignKey(x => x.CourseId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<CourseBundleItem>(entity =>
        {
            entity.ToTable("CourseBundleItems");
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => new { x.BundleCourseId, x.IncludedCourseId }).IsUnique();
            entity.HasIndex(x => x.BundleCourseId);

            entity.HasOne(x => x.BundleCourse)
                .WithMany(x => x.BundleItems)
                .HasForeignKey(x => x.BundleCourseId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(x => x.IncludedCourse)
                .WithMany(x => x.IncludedInBundles)
                .HasForeignKey(x => x.IncludedCourseId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<LaunchOfferCounter>(entity =>
        {
            entity.ToTable("LaunchOfferCounters");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.OfferName).HasMaxLength(200).IsRequired();
            entity.Property(x => x.PriceLabel).HasMaxLength(60).IsRequired();
            entity.Property(x => x.BadgeText).HasMaxLength(80);
            entity.Property(x => x.EndedBadgeText).HasMaxLength(80);
            entity.Property(x => x.FreeKitText).HasMaxLength(80);
            entity.HasIndex(x => x.CourseId).IsUnique();

            entity.HasOne(x => x.Course)
                .WithOne(x => x.LaunchOffer)
                .HasForeignKey<LaunchOfferCounter>(x => x.CourseId)
                .OnDelete(DeleteBehavior.Cascade);

            // Restrict, not SetNull: Courses already reaches LaunchOfferCounters via a Cascade
            // path (CourseId). A second cascading path (SetNull) from the same table triggers
            // SQL Server's "may cause cycles or multiple cascade paths" error at migration time.
            entity.HasOne(x => x.ViralProjectCourse)
                .WithMany()
                .HasForeignKey(x => x.ViralProjectCourseId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<LaunchMembership>(entity =>
        {
            entity.ToTable("LaunchMemberships");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.MemberCode).HasMaxLength(16);
            entity.HasIndex(x => x.MemberCode).IsUnique();
            // Students are numbered separately from the launch members, so the number is unique per series.
            entity.HasIndex(x => new { x.CourseId, x.IsStudent, x.MemberNumber }).IsUnique();
            entity.HasIndex(x => x.OrderItemId).IsUnique();
            entity.HasIndex(x => x.CustomerId);

            entity.HasOne(x => x.Customer)
                .WithMany()
                .HasForeignKey(x => x.CustomerId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(x => x.Course)
                .WithMany()
                .HasForeignKey(x => x.CourseId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(x => x.Order)
                .WithMany()
                .HasForeignKey(x => x.OrderId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(x => x.OrderItem)
                .WithMany()
                .HasForeignKey(x => x.OrderItemId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(x => x.ViralProjectCourse)
                .WithMany()
                .HasForeignKey(x => x.ViralProjectCourseId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasOne<StudentCode>()
                .WithMany()
                .HasForeignKey(x => x.StudentCodeId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<StudentCode>(entity =>
        {
            entity.ToTable("StudentCodes");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Code).HasMaxLength(40).IsRequired();
            entity.Property(x => x.Label).HasMaxLength(120).IsRequired();
            entity.HasIndex(x => x.Code).IsUnique();
        });

        modelBuilder.Entity<EmailNotification>(entity =>
        {
            entity.ToTable("EmailNotifications");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.IdempotencyKey).HasMaxLength(120).IsRequired();
            entity.Property(x => x.RecipientEmail).HasMaxLength(256).IsRequired();
            entity.Property(x => x.Subject).HasMaxLength(200).IsRequired();
            entity.Property(x => x.ProviderMessageId).HasMaxLength(120);
            entity.Property(x => x.LastError).HasMaxLength(1000);
            entity.Property(x => x.Type).HasConversion<int>().IsRequired();
            entity.Property(x => x.Status).HasConversion<int>().IsRequired();
            entity.HasIndex(x => x.IdempotencyKey).IsUnique();
            entity.HasIndex(x => x.Status);
            entity.HasIndex(x => x.OrderId);
            entity.HasIndex(x => x.CourseEnrollmentId);
        });

        modelBuilder.Entity<SupportInquiry>(entity =>
        {
            entity.ToTable("SupportInquiries");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Message).HasMaxLength(2000).IsRequired();
            entity.Property(x => x.IsRead).IsRequired();
            entity.Property(x => x.Reply).HasMaxLength(2000);
            entity.HasIndex(x => x.CustomerId);
            entity.HasIndex(x => x.CreatedAt);
            entity.HasIndex(x => x.IsRead);

            entity.HasOne(x => x.Customer)
                .WithMany(x => x.SupportInquiries)
                .HasForeignKey(x => x.CustomerId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<AppIssue>(entity =>
        {
            entity.ToTable("AppIssues");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Kind).HasMaxLength(16).IsRequired();
            entity.Property(x => x.Title).HasMaxLength(300).IsRequired();
            entity.Property(x => x.Details).HasMaxLength(8000);
            entity.Property(x => x.Screen).HasMaxLength(200);
            entity.Property(x => x.AppVersion).HasMaxLength(40);
            entity.Property(x => x.Platform).HasMaxLength(40);
            entity.Property(x => x.DeviceInfo).HasMaxLength(300);
            entity.HasIndex(x => x.CreatedAt);
            entity.HasIndex(x => new { x.Kind, x.IsResolved });
        });

        modelBuilder.Entity<ScreenTapCell>(entity =>
        {
            entity.ToTable("ScreenTapCells");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Screen).HasMaxLength(200).IsRequired();
            entity.HasIndex(x => new { x.Screen, x.Col, x.Row }).IsUnique();
        });

        modelBuilder.Entity<IntroVideo>(entity =>
        {
            entity.ToTable("IntroVideos");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.OriginalBlobPath).HasMaxLength(500).IsRequired();
            entity.Property(x => x.FileName).HasMaxLength(260).IsRequired();
            entity.Property(x => x.ContentType).HasMaxLength(100).IsRequired();
            entity.Property(x => x.BlobPath).HasMaxLength(500).IsRequired();
            entity.Property(x => x.TranscodeStatus).HasConversion<int>();
            entity.Property(x => x.TranscodeError).HasMaxLength(1000);
        });

        modelBuilder.Entity<ShopSettings>(entity =>
        {
            entity.ToTable("ShopSettings");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.DeliveryNotice).HasMaxLength(500);
        });

        modelBuilder.Entity<VideoProgress>(entity =>
        {
            entity.ToTable("VideoProgress");
            entity.HasIndex(x => x.UpdatedAt);
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => new { x.CustomerId, x.VideoId }).IsUnique();
            entity.HasIndex(x => new { x.CustomerId, x.CourseId });
            entity.HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<Video>().WithMany().HasForeignKey(x => x.VideoId).OnDelete(DeleteBehavior.Cascade);
        });
    }
}
