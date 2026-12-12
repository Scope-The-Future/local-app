using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Restaraunt.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class OrderDishName : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "DishName",
                table: "OrderItem",
                type: "text",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "DishName",
                table: "OrderItem");
        }
    }
}
