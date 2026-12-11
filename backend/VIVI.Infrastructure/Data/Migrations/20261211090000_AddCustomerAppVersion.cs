using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using VIVI.Infrastructure.Data;

#nullable disable

namespace VIVI.Infrastructure.Data.Migrations;

/// <summary>Adds the app version each customer last reported. Idempotent.</summary>
[DbContext(typeof(ViviDbContext))]
[Migration("20261211090000_AddCustomerAppVersion")]
public sealed class AddCustomerAppVersion : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            IF OBJECT_ID(N'[Customers]', N'U') IS NOT NULL
               AND COL_LENGTH('Customers', 'AppVersion') IS NULL
                ALTER TABLE [Customers] ADD [AppVersion] nvarchar(60) NULL;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            IF COL_LENGTH('Customers', 'AppVersion') IS NOT NULL
                ALTER TABLE [Customers] DROP COLUMN [AppVersion];
            """);
    }
}
