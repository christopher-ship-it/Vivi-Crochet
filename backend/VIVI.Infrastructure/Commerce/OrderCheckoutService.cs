using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using VIVI.Core;
using VIVI.Core.Entities;
using VIVI.Core.Enums;
using VIVI.Core.Exceptions;
using VIVI.Core.Interfaces;
using VIVI.Infrastructure.Data;

namespace VIVI.Infrastructure.Commerce;

/// <param name="StudentCode">A student code typed at checkout. Only applies to the founding bundle line.</param>
public sealed record CheckoutLineInput(
    OrderItemType ItemType,
    Guid? ProductId,
    Guid? CourseId,
    int Quantity,
    string? StudentCode = null);

public sealed record CheckoutResult(
    Order Order,
    PaymentProvider Provider,
    string? RazorpayOrderId,
    string? RazorpayKeyId,
    int AmountPaise,
    string Currency,
    DeliveryQuoteSnapshot? Delivery);

public sealed record DeliveryQuoteSnapshot(
    bool IsCoimbatore,
    string LocationLabel,
    int MinDays,
    int MaxDays,
    string Summary,
    DateTime EstimatedDeliveryDateFrom,
    DateTime EstimatedDeliveryDateTo,
    decimal ShippingAmount);

public sealed class OrderCheckoutService
{
    private readonly ViviDbContext _db;
    private readonly PricingService _pricing;
    private readonly LaunchOfferService _launchOffers;
    private readonly IRazorpayPaymentGateway _razorpay;
    private readonly RazorpayOptionsAccessor _razorpayOptions;
    private readonly IDeliveryEstimateService _delivery;
    private readonly InventoryService _inventory;
    private readonly DeliverySequenceService _sequence;
    private readonly ShippingChargeCalculator _shippingCharges;

    public OrderCheckoutService(
        ViviDbContext db,
        PricingService pricing,
        LaunchOfferService launchOffers,
        IRazorpayPaymentGateway razorpay,
        RazorpayOptionsAccessor razorpayOptions,
        IDeliveryEstimateService delivery,
        InventoryService inventory,
        DeliverySequenceService sequence,
        ShippingChargeCalculator shippingCharges)
    {
        _db = db;
        _pricing = pricing;
        _launchOffers = launchOffers;
        _razorpay = razorpay;
        _razorpayOptions = razorpayOptions;
        _delivery = delivery;
        _inventory = inventory;
        _sequence = sequence;
        _shippingCharges = shippingCharges;
    }

    public async Task<DeliveryQuoteSnapshot> QuoteDeliveryAsync(
        IReadOnlyList<CheckoutLineInput> items,
        ShippingAddressInput shipping,
        CancellationToken cancellationToken,
        Guid? customerId = null)
    {
        _delivery.EnsureOnlinePaymentOrThrow(null);
        EnsureNotMixed(items);
        if (!items.Any(i => i.ItemType == OrderItemType.Product))
            throw ViviException.Conflict("NOT_A_PHYSICAL_ORDER", "Delivery estimates apply to physical products only.");
        var currency = "INR";
        if (customerId is Guid quoteCustomerId)
        {
            var market = await LoadMarketAsync(quoteCustomerId, cancellationToken);
            EnsureProductsAllowed(market);
            currency = market.Currency;
        }

        ValidateShipping(shipping);
        var types = await LoadProductTypesAsync(items, cancellationToken);
        var shippingAmount = _shippingCharges.ForOrder(currency, types, shipping.State);
        return await BuildQuoteAsync(types, shipping, DateTime.UtcNow, customerId, null, shippingAmount, cancellationToken);
    }

    public Task<CheckoutResult> CreateCheckoutAsync(
        Guid customerId,
        IReadOnlyList<CheckoutLineInput> items,
        CancellationToken cancellationToken,
        string? paymentMethod = null,
        ShippingAddressInput? shipping = null,
        bool saveShippingAddress = true)
        => _db.RunRetryableAsync(() => CreateCheckoutCoreAsync(
            customerId, items, cancellationToken, paymentMethod, shipping, saveShippingAddress));

    private async Task<CheckoutResult> CreateCheckoutCoreAsync(
        Guid customerId,
        IReadOnlyList<CheckoutLineInput> items,
        CancellationToken cancellationToken,
        string? paymentMethod,
        ShippingAddressInput? shipping,
        bool saveShippingAddress)
    {
        if (items.Count == 0)
            throw ViviException.Conflict("EMPTY_ORDER", "Add at least one item to checkout.");

        _delivery.EnsureOnlinePaymentOrThrow(paymentMethod);
        EnsureNotMixed(items);
        await EnsureYarnLimitAsync(items, cancellationToken);

        var market = await LoadMarketAsync(customerId, cancellationToken);
        var hasPhysical = items.Any(i => i.ItemType == OrderItemType.Product);
        if (hasPhysical)
            EnsureProductsAllowed(market);

        if (hasPhysical)
        {
            if (shipping is null)
                throw ViviException.Conflict("DELIVERY_ADDRESS_REQUIRED", "Enter a delivery address for physical products.");
            ValidateShipping(shipping);
        }

        await using var transaction = _db.Database.IsRelational()
            ? await _db.Database.BeginTransactionAsync(cancellationToken)
            : null;
        var now = DateTime.UtcNow;
        var order = new Order
        {
            Id = Guid.NewGuid(),
            OrderNumber = await GenerateOrderNumberAsync(cancellationToken),
            CustomerId = customerId,
            Status = OrderStatus.PendingPayment,
            Currency = market.Currency,
            CreatedAt = now,
            UpdatedAt = now
        };

        decimal subtotal = 0;
        decimal discountTotal = 0;
        var productTypes = new List<ProductType>();

        foreach (var line in items)
        {
            var (orderItem, productType) = await BuildOrderItemAsync(line, customerId, market, cancellationToken);
            orderItem.OrderId = order.Id;
            order.Items.Add(orderItem);
            subtotal += orderItem.UnitPrice * orderItem.Quantity;
            discountTotal += orderItem.DiscountAmount;
            if (productType.HasValue)
                productTypes.Add(productType.Value);
        }

        // The free kit needs somewhere to go: without an address (older apps) the order is made without it.
        var kit = shipping is not null && market.CanOrderProducts
            ? await FindFreeKitForOrderAsync(order, cancellationToken)
            : null;
        if (kit is not null && !hasPhysical)
            ValidateShipping(shipping!);
        var hasDelivery = hasPhysical || kit is not null;

        order.Subtotal = subtotal;
        order.DiscountAmount = discountTotal;
        order.TaxAmount = 0;
        // Flat delivery charge for Crochet Essentials (Tamil Nadu vs the rest of India).
        order.ShippingAmount = hasPhysical && shipping is not null
            ? _shippingCharges.ForOrder(order.Currency, productTypes, shipping.State)
            : 0;
        // Added after the delivery charge is worked out, so the kit ships free.
        if (kit is not null)
        {
            order.Items.Add(new OrderItem
            {
                Id = Guid.NewGuid(),
                OrderId = order.Id,
                ItemType = OrderItemType.Product,
                ProductId = kit.Id,
                Quantity = 1,
                UnitPrice = 0,
                TotalAmount = 0,
                ItemNameSnapshot = $"{FormatProductSnapshotName(kit)} (free)"
            });
            productTypes.Add(kit.ProductType);
        }
        order.TotalAmount = subtotal + order.TaxAmount + order.ShippingAmount;

        if (order.TotalAmount <= 0)
            throw ViviException.Conflict("INVALID_TOTAL", "Order total must be greater than zero.");

        DeliveryQuoteSnapshot? deliveryQuote = null;
        if (hasDelivery && shipping is not null)
        {
            ApplyShipping(order, shipping);
            // Provisional: the final sequence is fixed when payment is confirmed.
            var quote = await BuildQuoteAsync(productTypes, shipping, now, customerId, null, order.ShippingAmount, cancellationToken);
            _delivery.ApplyEstimate(
                order,
                new DeliveryDateRange(quote.EstimatedDeliveryDateFrom, quote.EstimatedDeliveryDateTo),
                new DeliveryWindow(quote.MinDays, quote.MaxDays),
                quote.IsCoimbatore);
            deliveryQuote = quote;

            if (saveShippingAddress)
            {
                var customer = await _db.Customers.SingleOrDefaultAsync(c => c.Id == customerId, cancellationToken);
                if (customer is not null)
                {
                    CustomerResolver.ApplyShippingAddress(customer, shipping, shipping.Country);
                    customer.UpdatedAt = now;
                }
            }
        }

        var amountPaise = ToPaise(order.TotalAmount);
        var razorpayOrder = await _razorpay.CreateOrderAsync(order.OrderNumber, amountPaise, order.Currency, cancellationToken);
        order.RazorpayOrderId = razorpayOrder.RazorpayOrderId;
        var payment = new Payment
        {
            Id = Guid.NewGuid(),
            OrderId = order.Id,
            Provider = PaymentProvider.Razorpay,
            ProviderOrderId = razorpayOrder.RazorpayOrderId,
            Amount = order.TotalAmount,
            Currency = order.Currency,
            Status = PaymentStatus.Created,
            CreatedAt = now,
            UpdatedAt = now
        };

        _db.Orders.Add(order);
        _db.Payments.Add(payment);
        await _db.SaveChangesAsync(cancellationToken);
        if (transaction is not null)
            await transaction.CommitAsync(cancellationToken);

        return new CheckoutResult(
            order,
            PaymentProvider.Razorpay,
            razorpayOrder.RazorpayOrderId,
            _razorpayOptions.KeyId,
            amountPaise,
            order.Currency,
            deliveryQuote);
    }

    private async Task<DeliveryQuoteSnapshot> BuildQuoteAsync(
        IReadOnlyList<ProductType> types,
        ShippingAddressInput shipping,
        DateTime utcAnchor,
        Guid? customerId,
        Guid? excludeOrderId,
        decimal shippingAmount,
        CancellationToken cancellationToken)
    {
        var isCoimbatore = _delivery.IsCoimbatore(shipping);
        var standard = _delivery.Combine(types.Select(t => _delivery.WindowFor(t, isCoimbatore)));
        var plan = await _sequence.PlanAsync(
            customerId,
            standard,
            utcAnchor,
            excludeOrderId,
            types.Contains(ProductType.Handmade),
            cancellationToken);
        return new DeliveryQuoteSnapshot(
            isCoimbatore,
            isCoimbatore ? "Coimbatore" : "Outside Coimbatore",
            plan.Window.MinDays,
            plan.Window.MaxDays,
            _delivery.FormatWindowSummary(plan.Window),
            plan.Dates.From,
            plan.Dates.To,
            shippingAmount);
    }

    private async Task<IReadOnlyList<ProductType>> LoadProductTypesAsync(
        IReadOnlyList<CheckoutLineInput> items,
        CancellationToken cancellationToken)
    {
        var types = new List<ProductType>();
        foreach (var line in items.Where(i => i.ItemType == OrderItemType.Product))
        {
            if (!line.ProductId.HasValue)
                throw ViviException.Conflict("INVALID_PRODUCT", "Product id is required.");
            var product = await _db.Products
                .AsNoTracking()
                .SingleOrDefaultAsync(p => p.Id == line.ProductId && p.Status == ProductStatus.Published, cancellationToken)
                ?? throw ViviException.NotFound("PRODUCT_NOT_FOUND", "Product was not found or is not published.");
            types.Add(product.ProductType);
        }

        if (types.Count == 0)
            throw ViviException.Conflict("NOT_A_PHYSICAL_ORDER", "Delivery estimates apply to physical products only.");

        return types;
    }

    private static void EnsureNotMixed(IReadOnlyList<CheckoutLineInput> items)
    {
        // Products + courses/bundles may share one Razorpay checkout (shipping applies when any
        // physical line is present). Live packages remain a separate booking flow.
        var hasPhysical = items.Any(i => i.ItemType == OrderItemType.Product);
        var hasDigital = items.Any(i => i.ItemType is OrderItemType.Course or OrderItemType.CourseBundle);
        var hasLive = items.Any(i => i.ItemType == OrderItemType.LivePackage);

        if (hasLive && (hasPhysical || hasDigital || items.Count > 1))
        {
            throw ViviException.Conflict(
                "LIVE_ORDER_SEPARATE",
                "Live Crochet Studio packages must be booked on their own checkout.");
        }
    }

    public static void ValidateShipping(ShippingAddressInput shipping, string? country = null)
    {
        if (string.IsNullOrWhiteSpace(shipping.FullName))
            throw ViviException.Conflict("INVALID_ADDRESS", "Enter the recipient's full name.");

        var resolvedCountry = string.IsNullOrWhiteSpace(country) ? shipping.Country : country;
        var requireIndian =
            string.IsNullOrWhiteSpace(resolvedCountry)
            || resolvedCountry.Trim().Equals("India", StringComparison.OrdinalIgnoreCase);

        var phoneDigits = new string((shipping.PhoneNumber ?? string.Empty).Where(char.IsDigit).ToArray());
        if (requireIndian)
        {
            if (!Regex.IsMatch(phoneDigits, @"^\d{10}$"))
                throw ViviException.Conflict("INVALID_PHONE", "Enter a 10-digit Indian mobile number.");
        }
        else if (phoneDigits.Length is < 8 or > 15)
        {
            throw ViviException.Conflict(
                "INVALID_PHONE",
                "Enter a valid phone number with country code.");
        }

        if (string.IsNullOrWhiteSpace(shipping.AddressLine1))
            throw ViviException.Conflict("INVALID_ADDRESS", "Enter address line 1.");
        if (string.IsNullOrWhiteSpace(shipping.City))
            throw ViviException.Conflict("INVALID_ADDRESS", "Enter the delivery city.");
        if (string.IsNullOrWhiteSpace(shipping.State))
            throw ViviException.Conflict("INVALID_ADDRESS", "Enter the delivery state.");

        var pin = (shipping.PinCode ?? string.Empty).Trim();
        if (requireIndian)
        {
            if (!Regex.IsMatch(pin, @"^[1-9][0-9]{5}$"))
                throw ViviException.Conflict("INVALID_PIN", "Enter a valid 6-digit PIN code.");
        }
        else if (pin.Length is < 3 or > 12)
        {
            throw ViviException.Conflict("INVALID_PIN", "Enter a valid postal code.");
        }
    }

    private static void ApplyShipping(Order order, ShippingAddressInput shipping)
    {
        order.ShipFullName = shipping.FullName.Trim();
        order.ShipPhone = shipping.PhoneNumber.Trim();
        order.ShipAddressLine1 = shipping.AddressLine1.Trim();
        order.ShipAddressLine2 = string.IsNullOrWhiteSpace(shipping.AddressLine2) ? null : shipping.AddressLine2.Trim();
        order.ShipLandmark = string.IsNullOrWhiteSpace(shipping.Landmark) ? null : shipping.Landmark.Trim();
        order.ShipCity = shipping.City.Trim();
        order.ShipState = shipping.State.Trim();
        order.ShipPinCode = shipping.PinCode.Trim();
        order.ShipCountry = string.IsNullOrWhiteSpace(shipping.Country) ? "India" : shipping.Country.Trim();
    }

    /// <summary>The customer's market, from the country they chose (missing = India, for older accounts).</summary>
    private async Task<Market> LoadMarketAsync(Guid customerId, CancellationToken cancellationToken)
    {
        var customer = await _db.Customers
            .AsNoTracking()
            .Where(c => c.Id == customerId)
            .Select(c => new { c.CountryCode, c.AuthMethod })
            .SingleOrDefaultAsync(cancellationToken);
        return Markets.For(customer is null ? null : Markets.EffectiveCountry(customer.AuthMethod, customer.CountryCode));
    }

    private static void EnsureProductsAllowed(Market market)
    {
        if (!market.CanOrderProducts)
        {
            throw ViviException.Conflict(
                "PRODUCTS_NOT_AVAILABLE_IN_COUNTRY",
                "Products are available in India only. You can still buy courses.");
        }
    }

    private async Task<(OrderItem Item, ProductType? ProductType)> BuildOrderItemAsync(
        CheckoutLineInput line,
        Guid customerId,
        Market market,
        CancellationToken cancellationToken)
    {
        return line.ItemType switch
        {
            OrderItemType.Product => await BuildProductItemAsync(line, cancellationToken),
            OrderItemType.Course => (await BuildCourseItemAsync(line, OrderItemType.Course, customerId, market, cancellationToken), null),
            OrderItemType.CourseBundle => (await BuildCourseItemAsync(line, OrderItemType.CourseBundle, customerId, market, cancellationToken), null),
            OrderItemType.LivePackage => throw ViviException.Conflict(
                "USE_LIVE_BOOKING_API",
                "Book live packages via POST /api/live/bookings."),
            _ => throw ViviException.Conflict("INVALID_ITEM_TYPE", "Unsupported order item type.")
        };
    }

    /// <summary>The kit that comes with a bundle bought at the launch or student price.</summary>
    private async Task<Product?> FindFreeKitForOrderAsync(Order order, CancellationToken cancellationToken)
    {
        foreach (var item in order.Items.Where(i => i.ItemType == OrderItemType.CourseBundle))
        {
            var offer = await _db.LaunchOfferCounters
                .AsNoTracking()
                .SingleOrDefaultAsync(o => o.CourseId == item.CourseId, cancellationToken);
            if (offer is null)
                continue;

            var atLaunchPrice = offer.SellsLaunchPrice
                && offer.CompletedPurchaseCount < offer.LaunchLimit
                && item.UnitPrice == offer.LaunchPrice;
            if (atLaunchPrice || item.StudentCodeId.HasValue)
                return await FreeKit.FindAsync(_db, offer.FreeKitProductId, cancellationToken);
        }

        return null;
    }

    private const int MaxYarnQuantity = 10;

    /// <summary>Yarn is capped per order: every yarn shade/product in the order counts toward the same limit.</summary>
    private async Task EnsureYarnLimitAsync(IReadOnlyList<CheckoutLineInput> items, CancellationToken cancellationToken)
    {
        var lines = items.Where(i => i.ItemType == OrderItemType.Product && i.ProductId.HasValue).ToList();
        if (lines.Count == 0)
            return;

        var ids = lines.Select(l => l.ProductId!.Value).Distinct().ToList();
        var categories = await _db.Products
            .AsNoTracking()
            .Where(p => ids.Contains(p.Id))
            // A shade's own category is a stale copy (editing the listing doesn't update it): the listing decides.
            .Select(p => new { p.Id, Category = p.ParentProductId != null ? p.Parent!.Category : p.Category })
            .ToListAsync(cancellationToken);
        var yarnIds = categories
            .Where(p => string.Equals(p.Category?.Trim(), "Yarn", StringComparison.OrdinalIgnoreCase))
            .Select(p => p.Id)
            .ToHashSet();

        if (lines.Where(l => yarnIds.Contains(l.ProductId!.Value)).Sum(l => l.Quantity) > MaxYarnQuantity)
        {
            throw ViviException.Conflict(
                "YARN_LIMIT_EXCEEDED",
                $"You can select only a maximum of {MaxYarnQuantity} pieces per order.");
        }
    }

    private async Task<(OrderItem Item, ProductType? ProductType)> BuildProductItemAsync(
        CheckoutLineInput line,
        CancellationToken cancellationToken)
    {
        if (!line.ProductId.HasValue)
            throw ViviException.Conflict("INVALID_PRODUCT", "Product id is required.");

        if (line.Quantity < 1)
            throw ViviException.Conflict("INVALID_QUANTITY", "Product quantity must be at least 1.");

        var product = await _db.Products
            .AsNoTracking()
            .Include(p => p.Parent)
            .SingleOrDefaultAsync(p => p.Id == line.ProductId && p.Status == ProductStatus.Published, cancellationToken)
            ?? throw ViviException.NotFound("PRODUCT_NOT_FOUND", "Product was not found or is not published.");

        var hasVariants = await _db.Products.AnyAsync(
            p => p.ParentProductId == product.Id && p.Status == ProductStatus.Published,
            cancellationToken);
        if (hasVariants)
        {
            throw ViviException.Conflict(
                "SELECT_VARIANT",
                "Choose a colour/variant before adding this product to the order.");
        }

        _inventory.EnsureAvailableOrThrow(product, line.Quantity);

        var unitPrice = product.Price;
        var discount = product.Mrp.HasValue && product.Mrp > product.Price
            ? (product.Mrp.Value - product.Price) * line.Quantity
            : 0;

        var item = new OrderItem
        {
            Id = Guid.NewGuid(),
            ItemType = OrderItemType.Product,
            ProductId = product.Id,
            Quantity = line.Quantity,
            UnitPrice = unitPrice,
            DiscountAmount = discount,
            TotalAmount = unitPrice * line.Quantity,
            ItemNameSnapshot = FormatProductSnapshotName(product)
        };
        return (item, product.ProductType);
    }

    private static string FormatProductSnapshotName(Product product)
    {
        var baseName = product.Parent?.Name ?? product.Name;
        var option = product.ColourName?.Trim();
        var code = product.ProductCode?.Trim();
        if (!string.IsNullOrEmpty(option) && !string.IsNullOrEmpty(code))
            return $"{baseName} · {option} ({code})";
        if (!string.IsNullOrEmpty(option))
            return $"{baseName} · {option}";
        if (!string.IsNullOrEmpty(code) && product.ParentProductId is not null)
            return $"{baseName} ({code})";
        return product.Name;
    }

    private async Task<OrderItem> BuildCourseItemAsync(
        CheckoutLineInput line,
        OrderItemType itemType,
        Guid customerId,
        Market market,
        CancellationToken cancellationToken)
    {
        if (!line.CourseId.HasValue)
            throw ViviException.Conflict("INVALID_COURSE", "Course id is required.");

        if (line.Quantity != 1)
            throw ViviException.Conflict("INVALID_QUANTITY", "Course quantity must be 1.");

        var course = await _db.Courses
            .AsNoTracking()
            .Include(c => c.LaunchOffer)
            .Include(c => c.BundleItems)
            .SingleOrDefaultAsync(c => c.Id == line.CourseId && c.Status == CourseStatus.Published, cancellationToken)
            ?? throw ViviException.NotFound("COURSE_NOT_FOUND", "Course was not found or is not published.");

        if (itemType == OrderItemType.CourseBundle && course.Type != CourseType.Bundle)
            throw ViviException.Conflict("NOT_A_BUNDLE", "This course is not a bundle.");

        if (itemType == OrderItemType.Course && course.Type == CourseType.Bundle)
            itemType = OrderItemType.CourseBundle;

        var (unitPrice, isRenewal, basePrice, _) = await _pricing.ResolveCheckoutUnitPriceAsync(
            course,
            customerId,
            cancellationToken,
            market);

        // A student code on the bundle sets the student price. It never touches the launch slots.
        // A renewal keeps its own (lower) price, so a code is ignored there.
        Guid? studentCodeId = null;
        if (!isRenewal && course.Type == CourseType.Bundle && !string.IsNullOrWhiteSpace(line.StudentCode))
        {
            var studentPrice = await _launchOffers.GetStudentPriceOrThrowAsync(course.Id, market, cancellationToken);
            var code = await _launchOffers.ResolveStudentCodeOrThrowAsync(line.StudentCode, customerId, cancellationToken);
            studentCodeId = code.Id;
            unitPrice = studentPrice;
            basePrice = studentPrice;
        }
        else if (!isRenewal)
        {
            await _launchOffers.EnsureSlotAvailableForCheckoutOrThrowAsync(course, unitPrice, customerId, market, cancellationToken);
        }

        // The list price used for the "you save" discount comes from the same market as the price.
        decimal? marketMrp = market.UsesBasePrices
            ? course.Mrp
            : (await _pricing.GetMarketPriceAsync(course.Id, market, cancellationToken))?.Mrp;
        var listForDiscount = marketMrp ?? (isRenewal ? basePrice : unitPrice);
        var discount = listForDiscount > unitPrice ? listForDiscount - unitPrice : 0;

        return new OrderItem
        {
            Id = Guid.NewGuid(),
            ItemType = itemType,
            CourseId = course.Id,
            Quantity = 1,
            UnitPrice = unitPrice,
            DiscountAmount = discount,
            TotalAmount = unitPrice,
            StudentCodeId = studentCodeId,
            ItemNameSnapshot = isRenewal ? $"{course.Name} (renewal)" : course.Name
        };
    }

    private static int ToPaise(decimal amount) => (int)Math.Round(amount * 100m, MidpointRounding.AwayFromZero);

    private async Task<string> GenerateOrderNumberAsync(CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            var candidate = $"VIVI-{DateTime.UtcNow:yyyyMMdd}-{Random.Shared.Next(100000, 999999)}";
            var exists = await _db.Orders.AnyAsync(o => o.OrderNumber == candidate, cancellationToken);
            if (!exists)
                return candidate;
        }

        return $"VIVI-{Guid.NewGuid():N}"[..24].ToUpperInvariant();
    }
}

public sealed class RazorpayOptionsAccessor
{
    public string KeyId { get; init; } = string.Empty;
}
