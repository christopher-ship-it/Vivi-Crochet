using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using VIVI.Infrastructure.Data;

#nullable disable

namespace VIVI.Infrastructure.Data.Migrations;

/// <summary>Adds the admin-editable "free beginner kit" caption and product to LaunchOfferCounters. Idempotent.</summary>
[DbContext(typeof(ViviDbContext))]
[Migration("20261210090000_AddOfferFreeKitText")]
public sealed class AddOfferFreeKitText : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            IF OBJECT_ID(N'[LaunchOfferCounters]', N'U') IS NOT NULL
               AND COL_LENGTH('LaunchOfferCounters', 'FreeKitText') IS NULL
                ALTER TABLE [LaunchOfferCounters] ADD [FreeKitText] nvarchar(80) NULL;

            IF OBJECT_ID(N'[LaunchOfferCounters]', N'U') IS NOT NULL
               AND COL_LENGTH('LaunchOfferCounters', 'FreeKitProductId') IS NULL
                ALTER TABLE [LaunchOfferCounters] ADD [FreeKitProductId] uniqueidentifier NULL;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            IF COL_LENGTH('LaunchOfferCounters', 'FreeKitText') IS NOT NULL
                ALTER TABLE [LaunchOfferCounters] DROP COLUMN [FreeKitText];
            IF COL_LENGTH('LaunchOfferCounters', 'FreeKitProductId') IS NOT NULL
                ALTER TABLE [LaunchOfferCounters] DROP COLUMN [FreeKitProductId];
            """);
    }
}
