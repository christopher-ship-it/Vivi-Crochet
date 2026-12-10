using Microsoft.EntityFrameworkCore;
using VIVI.Core.Entities;
using VIVI.Core.Enums;
using VIVI.Infrastructure.Data;

namespace VIVI.Infrastructure.Commerce;

public static class FreeKit
{
    /// <summary>The offer's kit if it can be given right now: published, in stock, no shade to choose.</summary>
    public static async Task<Product?> FindAsync(ViviDbContext db, Guid? productId, CancellationToken cancellationToken)
    {
        if (productId is null)
            return null;

        return await db.Products
            .AsNoTracking()
            .Include(p => p.Parent)
            .SingleOrDefaultAsync(
                p => p.Id == productId
                     && p.Status == ProductStatus.Published
                     && p.AvailableStock > 0
                     && !db.Products.Any(v => v.ParentProductId == p.Id && v.Status == ProductStatus.Published),
                cancellationToken);
    }
}
