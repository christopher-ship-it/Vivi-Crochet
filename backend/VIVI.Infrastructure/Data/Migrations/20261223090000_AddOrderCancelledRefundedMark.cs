using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using VIVI.Infrastructure.Data;

#nullable disable

namespace VIVI.Infrastructure.Data.Migrations;

/// <summary>Adds the admin-only "cancelled and refunded" mark on orders. Idempotent.</summary>
[DbContext(typeof(ViviDbContext))]
[Migration("20261223090000_AddOrderCancelledRefundedMark")]
public sealed class AddOrderCancelledRefundedMark : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            IF OBJECT_ID(N'[Orders]', N'U') IS NOT NULL
               AND COL_LENGTH('Orders', 'AdminCancelledRefundedAt') IS NULL
                ALTER TABLE [Orders] ADD [AdminCancelledRefundedAt] datetime2 NULL;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            IF COL_LENGTH('Orders', 'AdminCancelledRefundedAt') IS NOT NULL
                ALTER TABLE [Orders] DROP COLUMN [AdminCancelledRefundedAt];
            """);
    }
}
