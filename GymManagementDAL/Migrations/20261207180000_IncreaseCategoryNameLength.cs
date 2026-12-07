using GymManagementDAL.Data.Contexts;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GymManagementDAL.Migrations;

[DbContext(typeof(GymDbContext))]
[Migration("20261207180000_IncreaseCategoryNameLength")]
public class IncreaseCategoryNameLength : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterColumn<string>(
            name: "CategoryName",
            table: "Categories",
            type: "varchar(80)",
            maxLength: 80,
            nullable: false,
            oldClrType: typeof(string),
            oldType: "varchar",
            oldMaxLength: 20);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Não reduzir a coluna se já houver categorias com nomes maiores que 20 caracteres.
        // Assim, um rollback nunca falha por truncamento nem perde dados silenciosamente.
        migrationBuilder.Sql(
            "IF EXISTS (SELECT 1 FROM dbo.Categories WHERE LEN(CategoryName) > 20) " +
            "THROW 51000, 'Rollback bloqueado: existem categorias com mais de 20 caracteres.', 1;");

        migrationBuilder.AlterColumn<string>(
            name: "CategoryName",
            table: "Categories",
            type: "varchar(20)",
            maxLength: 20,
            nullable: false,
            oldClrType: typeof(string),
            oldType: "varchar",
            oldMaxLength: 80);
    }
}
