using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using VIVI.Api.Auth;
using VIVI.Api.DTOs.Orders;
using VIVI.Api.Extensions;
using VIVI.Api.Mapping;
using VIVI.Core.Entities;
using VIVI.Core.Enums;
using VIVI.Core.Exceptions;
using VIVI.Core.Interfaces;
using VIVI.Infrastructure.Commerce;
using VIVI.Infrastructure.Data;
using VIVI.Infrastructure.Email;

namespace VIVI.Api.Controllers;

[ApiController]
[Route("api/admin/orders")]
[Authorize(Roles = AuthRoles.Console)]
public sealed class AdminOrdersController : ControllerBase
{
    private readonly ViviDbContext _db;
    private readonly IDeliveryEstimateService _delivery;
    private readonly TransactionalEmailService _emails;
    private readonly AdminDataCleanupService _cleanup;
    private readonly OrderCancellationService _cancellation;

    public AdminOrdersController(
        ViviDbContext db,
        IDeliveryEstimateService delivery,
        TransactionalEmailService emails,
        AdminDataCleanupService cleanup,
        OrderCancellationService cancellation)
    {
        _db = db;
        _delivery = delivery;
        _emails = emails;
        _cleanup = cleanup;
        _cancellation = cancellation;
    }

    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<AdminOrderListItemResponse>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<AdminOrderListItemResponse>>> List(CancellationToken cancellationToken)
    {
        var orders = await _db.Orders
            .AsNoTracking()
            .Include(o => o.Items).ThenInclude(i => i.Product)
            .Include(o => o.Payments)
            .Include(o => o.Customer)
            .OrderByDescending(o => o.CreatedAt)
            .Take(200)
            .ToListAsync(cancellationToken);

        return Ok(orders.Select(o => o.ToAdminListItem(_delivery)).ToList());
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(AdminOrderDetailResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<AdminOrderDetailResponse>> Get(Guid id, CancellationToken cancellationToken)
    {
        var order = await LoadAdminOrderAsync(id, cancellationToken);
        return Ok(order.ToAdminDetail(_delivery));
    }

    [HttpPut("{id:guid}/delivery-date")]
    [ProducesResponseType(typeof(AdminOrderDetailResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<AdminOrderDetailResponse>> UpdateDeliveryDate(
        Guid id,
        [FromBody] UpdateDeliveryDateRequest request,
        CancellationToken cancellationToken)
    {
        var order = await LoadAdminOrderAsync(id, cancellationToken, tracking: true);
        if (!order.Items.Any(i => i.ItemType == OrderItemType.Product))
            throw ViviException.Conflict("NOT_A_PHYSICAL_ORDER", "Delivery dates apply to physical product orders only.");

        if (!order.DeliveryEstimateMinDays.HasValue && !order.EstimatedDeliveryDateFrom.HasValue)
            throw ViviException.Conflict("DELIVERY_MISSING", "This order has no system delivery estimate to override.");

        var from = request.DeliveryDateFrom.Date;
        var to = (request.DeliveryDateTo ?? request.DeliveryDateFrom).Date;
        if (to < from)
            throw ViviException.Conflict("INVALID_DATE_RANGE", "Delivery end date cannot be before the start date.");

        var previous = _delivery.GetEffectiveDates(order);
        if (previous.From.Date == from && previous.To.Date == to)
        {
            return Ok(order.ToAdminDetail(_delivery));
        }

        var now = DateTime.UtcNow;
        var adminId = User.GetUserId();
        var history = new OrderDeliveryUpdate
        {
            Id = Guid.NewGuid(),
            OrderId = order.Id,
            PreviousDateFrom = previous.From,
            PreviousDateTo = previous.To,
            NewDateFrom = from,
            NewDateTo = to,
            Reason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim(),
            ChangedBy = adminId,
            ChangedAt = now
        };
        _db.OrderDeliveryUpdates.Add(history);

        order.ManualDeliveryDateFrom = from;
        order.ManualDeliveryDateTo = to;
        order.DeliveryDateOverrideReason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim();
        order.DeliveryDateOverriddenAt = now;
        order.DeliveryDateOverriddenBy = adminId;
        order.UpdatedAt = now;

        await _db.SaveChangesAsync(cancellationToken);
        await _emails.NotifyDeliveryDateUpdatedAsync(order.Id, cancellationToken);

        order = await LoadAdminOrderAsync(id, cancellationToken);
        return Ok(order.ToAdminDetail(_delivery));
    }

    [HttpPut("{id:guid}/status")]
    [ProducesResponseType(typeof(AdminOrderDetailResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<AdminOrderDetailResponse>> UpdateStatus(
        Guid id,
        [FromBody] UpdateOrderStatusRequest request,
        CancellationToken cancellationToken)
    {
        var order = await LoadAdminOrderAsync(id, cancellationToken, tracking: true);
        if (!order.Items.Any(i => i.ItemType == OrderItemType.Product))
            throw ViviException.Conflict("NOT_A_PHYSICAL_ORDER", "Production status applies to physical product orders only.");

        if (order.Status == request.Status)
            return Ok(order.ToAdminDetail(_delivery));

        if (!IsAllowedStatusTransition(order.Status, request.Status))
        {
            throw ViviException.Conflict(
                "INVALID_STATUS_TRANSITION",
                $"Cannot move order from {order.Status} to {request.Status}.");
        }

        order.Status = request.Status;
        order.UpdatedAt = DateTime.UtcNow;

        await _db.SaveChangesAsync(cancellationToken);
        order = await LoadAdminOrderAsync(id, cancellationToken);
        return Ok(order.ToAdminDetail(_delivery));
    }

    /// <summary>
    /// Admin-only "cancelled &amp; refunded" note. Moves no money and leaves status, stock and the customer's view alone.
    /// </summary>
    [HttpPut("{id:guid}/cancelled-refunded")]
    [ProducesResponseType(typeof(AdminOrderDetailResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<AdminOrderDetailResponse>> SetCancelledRefunded(
        Guid id,
        [FromBody] SetCancelledRefundedRequest request,
        CancellationToken cancellationToken)
    {
        var order = await LoadAdminOrderAsync(id, cancellationToken, tracking: true);
        if (!order.Items.Any(i => i.ItemType == OrderItemType.Product) || order.PaidAt == null)
            throw ViviException.Conflict("NOT_A_PAID_PRODUCT_ORDER", "Only paid product orders can be marked.");

        if (request.Marked != (order.AdminCancelledRefundedAt != null))
        {
            order.AdminCancelledRefundedAt = request.Marked ? DateTime.UtcNow : null;
            await _db.SaveChangesAsync(cancellationToken);
        }
        return Ok(order.ToAdminDetail(_delivery));
    }

    /// <summary>
    /// Refunds a paid order in full through Razorpay, marks it Cancelled, restores product stock
    /// and removes the course access it granted.
    /// </summary>
    [HttpPost("{id:guid}/cancel-refund")]
    [ProducesResponseType(typeof(AdminOrderDetailResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<AdminOrderDetailResponse>> CancelAndRefund(Guid id, CancellationToken cancellationToken)
    {
        await _cancellation.CancelAndRefundAsync(id, cancellationToken);
        var order = await LoadAdminOrderAsync(id, cancellationToken);
        return Ok(order.ToAdminDetail(_delivery));
    }

    /// <summary>
    /// Permanently deletes an order and related payments, enrollments, live bookings, and email records.
    /// Restores product stock when inventory was deducted for the order.
    /// </summary>
    [HttpDelete("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        await _cleanup.DeleteOrderAsync(id, cancellationToken);
        return NoContent();
    }

    /// <summary>
    /// Fulfillment flow for handmade/resell product orders: forward steps, plus a single step back
    /// so an admin can undo a status that was set by mistake.
    /// Shipped is the admin "Dispatched" step shown to customers.
    /// </summary>
    private static bool IsAllowedStatusTransition(OrderStatus from, OrderStatus to) =>
        (from, to) switch
        {
            (OrderStatus.Confirmed, OrderStatus.InProduction) => true,
            (OrderStatus.Confirmed, OrderStatus.Shipped) => true,
            (OrderStatus.InProduction, OrderStatus.Shipped) => true,
            (OrderStatus.InProduction, OrderStatus.Delivered) => true,
            (OrderStatus.Shipped, OrderStatus.Delivered) => true,
            // Revert one step.
            (OrderStatus.InProduction, OrderStatus.Confirmed) => true,
            (OrderStatus.Shipped, OrderStatus.InProduction) => true,
            (OrderStatus.Delivered, OrderStatus.Shipped) => true,
            _ => false
        };

    private async Task<Order> LoadAdminOrderAsync(Guid id, CancellationToken cancellationToken, bool tracking = false)
    {
        var query = tracking ? _db.Orders.AsQueryable() : _db.Orders.AsNoTracking();
        return await query
            .Include(o => o.Items)
            .Include(o => o.Payments)
            .Include(o => o.Customer)
            .Include(o => o.DeliveryDateOverriddenByUser)
            .Include(o => o.DeliveryUpdates)
            .ThenInclude(u => u.ChangedByUser)
            .SingleOrDefaultAsync(o => o.Id == id, cancellationToken)
            ?? throw ViviException.NotFound("ORDER_NOT_FOUND", "Order was not found.");
    }
}
