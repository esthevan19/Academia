using GymManagementDAL.Data.Contexts;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GymManagementDAL.Migrations;

[DbContext(typeof(GymDbContext))]
[Migration("20261207193000_AddGymPhysicalAccess")]
public sealed class AddGymPhysicalAccess : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "GymAccessTokens",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false).Annotation("SqlServer:Identity", "1, 1"),
                MemberId = table.Column<int>(type: "int", nullable: false),
                TokenHash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                ExpiresAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                UsedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                UsedByUserId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                AccessGranted = table.Column<bool>(type: "bit", nullable: true),
                ResultMessage = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_GymAccessTokens", x => x.Id);
                table.ForeignKey("FK_GymAccessTokens_Members_MemberId", x => x.MemberId, "Members", "Id", onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "GymAccessLogs",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false).Annotation("SqlServer:Identity", "1, 1"),
                MemberId = table.Column<int>(type: "int", nullable: true),
                StaffUserId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                AccessGranted = table.Column<bool>(type: "bit", nullable: false),
                ResultMessage = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                TokenHash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_GymAccessLogs", x => x.Id);
                table.ForeignKey("FK_GymAccessLogs_Members_MemberId", x => x.MemberId, "Members", "Id", onDelete: ReferentialAction.SetNull);
            });

        migrationBuilder.CreateIndex(name: "IX_GymAccessTokens_MemberId", table: "GymAccessTokens", column: "MemberId");
        migrationBuilder.CreateIndex(name: "IX_GymAccessTokens_TokenHash", table: "GymAccessTokens", column: "TokenHash", unique: true);
        migrationBuilder.CreateIndex(name: "IX_GymAccessLogs_CreatedAt", table: "GymAccessLogs", column: "CreatedAt");
        migrationBuilder.CreateIndex(name: "IX_GymAccessLogs_MemberId", table: "GymAccessLogs", column: "MemberId");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "GymAccessLogs");
        migrationBuilder.DropTable(name: "GymAccessTokens");
    }
}
