using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using VIVI.Api.Auth;
using VIVI.Api.DTOs.Customers;
using VIVI.Api.Mapping;
using VIVI.Core;
using VIVI.Core.Enums;
using VIVI.Infrastructure.Commerce;
using VIVI.Infrastructure.Data;

namespace VIVI.Api.Controllers;

/// <summary>Admin view of mobile app customers (anyone who signed in via phone OTP).</summary>
[ApiController]
[Route("api/admin/customers")]
[Authorize(Roles = AuthRoles.Console)]
public sealed class AdminCustomersController : ControllerBase
{
    private readonly ViviDbContext _db;
    private readonly AdminDataCleanupService _cleanup;

    public AdminCustomersController(ViviDbContext db, AdminDataCleanupService cleanup)
    {
        _db = db;
        _cleanup = cleanup;
    }

    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<AdminCustomerListItemResponse>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<AdminCustomerListItemResponse>>> List(
        [FromQuery] string? q,
        CancellationToken cancellationToken)
    {
        var query = _db.Customers
            .AsNoTracking()
            .Include(c => c.User)
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(q))
        {
            var term = q.Trim().ToLowerInvariant();
            // IDs are typed in any case, with or without the dash ("vc k7m2qx", "VVKQTD007").
            var code = PublicIds.Normalize(q).Replace("-", string.Empty);
            var searchCodes = code.Length >= 3; // "vc" alone would match every customer
            query = query.Where(c =>
                c.FullName.ToLower().Contains(term)
                || (c.PhoneNumber != null && c.PhoneNumber.Contains(term))
                || (c.Email != null && c.Email.ToLower().Contains(term))
                || (c.ShipFullName != null && c.ShipFullName.ToLower().Contains(term))
                || (searchCodes
                    && c.CustomerCode != null
                    && c.CustomerCode.Replace("-", "").Contains(code))
                || (searchCodes
                    && _db.LaunchMemberships.Any(m =>
                        m.CustomerId == c.Id
                        && m.MemberCode != null
                        && m.MemberCode.Replace("-", "").Contains(code))));
        }

        var customers = await query
            .OrderByDescending(c => c.UpdatedAt)
            .ThenByDescending(c => c.CreatedAt)
            .Take(500)
            .ToListAsync(cancellationToken);

        var customerIds = customers.Select(c => c.Id).ToList();
        var orderCounts = await _db.Orders
            .AsNoTracking()
            .Where(o => customerIds.Contains(o.CustomerId))
            .GroupBy(o => o.CustomerId)
            .Select(g => new { CustomerId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.CustomerId, x => x.Count, cancellationToken);

        var memberCodes = await _db.LaunchMemberships
            .AsNoTracking()
            .Where(m => customerIds.Contains(m.CustomerId) && m.MemberCode != null)
            .Select(m => new { m.CustomerId, m.MemberCode })
            .ToListAsync(cancellationToken);
        var memberCodeByCustomer = memberCodes
            .GroupBy(m => m.CustomerId)
            .ToDictionary(g => g.Key, g => g.First().MemberCode);

        // Platforms come from the push tokens the app registered, so customers who never allowed notifications show none.
        var platformRows = await _db.DevicePushTokens
            .AsNoTracking()
            .Where(t => customerIds.Contains(t.CustomerId))
            .Select(t => new { t.CustomerId, t.Platform })
            .Distinct()
            .ToListAsync(cancellationToken);
        var platformsByCustomer = platformRows
            .GroupBy(t => t.CustomerId)
            .ToDictionary(
                g => g.Key,
                g => (IReadOnlyList<string>)g
                    .Select(t => t.Platform.Trim().ToLowerInvariant())
                    .Where(p => p is "ios" or "android")
                    .Distinct()
                    .OrderBy(p => p)
                    .ToList());

        return Ok(customers.Select(c =>
        {
            var email = c.Email?.Trim() ?? string.Empty;
            var isSynthetic = email.EndsWith("@vivicrochet.dev", StringComparison.OrdinalIgnoreCase);
            return new AdminCustomerListItemResponse
            {
                Id = c.Id,
                CustomerCode = c.CustomerCode,
                MemberCode = memberCodeByCustomer.GetValueOrDefault(c.Id),
                FullName = CommerceMapper.DisplayCustomerName(c),
                PhoneNumber = c.PhoneNumber ?? string.Empty,
                Email = isSynthetic ? string.Empty : email,
                IsActive = c.IsActive && (c.User?.IsActive ?? true),
                SignedUpAt = c.CreatedAt,
                LastActiveAt = c.UpdatedAt > (c.User?.UpdatedAt ?? DateTime.MinValue)
                    ? c.UpdatedAt
                    : (c.User?.UpdatedAt ?? c.UpdatedAt),
                OrderCount = orderCounts.GetValueOrDefault(c.Id),
                AppVersion = c.AppVersion,
                Track = c.AuthMethod == CustomerAuthMethod.EmailPassword ? "International" : "India",
                Age = c.Age,
                Country = string.IsNullOrWhiteSpace(c.Country) ? null : c.Country.Trim(),
                State = string.IsNullOrWhiteSpace(c.State) ? null : c.State.Trim(),
                City = string.IsNullOrWhiteSpace(c.City) ? null : c.City.Trim(),
                Platforms = platformsByCustomer.GetValueOrDefault(c.Id) is { Count: > 0 } fromTokens
                    ? fromTokens
                    : PlatformFromAppVersion(c.AppVersion),
            };
        }).ToList());
    }

    /// <summary>Fallback for customers without a push token: the app reports "Android 1.0.18 / …" or "iOS 1.0.18 / …".</summary>
    private static IReadOnlyList<string> PlatformFromAppVersion(string? appVersion) =>
        appVersion?.StartsWith("iOS", StringComparison.OrdinalIgnoreCase) == true ? new[] { "ios" }
        : appVersion?.StartsWith("Android", StringComparison.OrdinalIgnoreCase) == true ? new[] { "android" }
        : Array.Empty<string>();

    /// <summary>
    /// Platforms per customer (from registered push tokens), keyed by phone and email, so any admin screen
    /// that shows a customer name can add the Android / iOS icon without its own API change.
    /// </summary>
    [HttpGet("platforms")]
    public async Task<ActionResult<IReadOnlyList<CustomerPlatformsResponse>>> Platforms(CancellationToken cancellationToken)
    {
        var rows = await _db.DevicePushTokens
            .AsNoTracking()
            .Where(t => t.Customer != null)
            .Select(t => new { t.CustomerId, t.Platform, Phone = t.Customer!.PhoneNumber, Email = t.Customer!.Email })
            .Distinct()
            .ToListAsync(cancellationToken);

        return Ok(rows
            .GroupBy(r => r.CustomerId)
            .Select(g => new CustomerPlatformsResponse
            {
                Phone = g.First().Phone ?? string.Empty,
                Email = g.First().Email ?? string.Empty,
                Platforms = g.Select(r => r.Platform.Trim().ToLowerInvariant())
                    .Where(x => x is "ios" or "android")
                    .Distinct()
                    .OrderBy(x => x)
                    .ToList(),
            })
            .Where(r => r.Platforms.Count > 0)
            .ToList());
    }

    /// <summary>
    /// Permanently deletes the customer, login account, orders, enrollments, bookings, and support queries.
    /// </summary>
    [HttpDelete("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        await _cleanup.DeleteCustomerAsync(id, cancellationToken);
        return NoContent();
    }
}
