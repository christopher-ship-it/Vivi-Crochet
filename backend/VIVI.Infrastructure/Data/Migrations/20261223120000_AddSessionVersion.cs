using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VIVI.Infrastructure.Data.Migrations;

[DbContext(typeof(ViviDbContext))]
[Migration("20261223120000_AddSessionVersion")]
public partial class AddSessionVersion : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""
            IF COL_LENGTH('AdminUsers', 'SessionVersion') IS NULL
                ALTER TABLE [AdminUsers] ADD [SessionVersion] int NOT NULL
                    CONSTRAINT [DF_AdminUsers_SessionVersion] DEFAULT (0);
            """);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""
            ALTER TABLE [AdminUsers] DROP CONSTRAINT [DF_AdminUsers_SessionVersion];
            ALTER TABLE [AdminUsers] DROP COLUMN [SessionVersion];
            """);
}
