using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Restaraunt.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class MenuAndLocal : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Dish",
                columns: table => new
                {
                    DishId = table.Column<Guid>(type: "uuid", nullable: false),
                    Code = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    NameEn = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    Description = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    ItemType = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Category = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    Station = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    BasePrice = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    VatRate = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    PaymentSubject = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    AgeRestriction = table.Column<short>(type: "smallint", nullable: false),
                    AbvPercent = table.Column<decimal>(type: "numeric(4,1)", precision: 4, scale: 1, nullable: true),
                    CookTimeMin = table.Column<short>(type: "smallint", nullable: true),
                    ImageKey = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    Allergens = table.Column<List<string>>(type: "text[]", nullable: false),
                    MayContain = table.Column<List<string>>(type: "text[]", nullable: false),
                    Additives = table.Column<List<string>>(type: "text[]", nullable: false),
                    ContainsGmo = table.Column<bool>(type: "boolean", nullable: false),
                    IsChildrenMenu = table.Column<bool>(type: "boolean", nullable: false),
                    CanDeliver = table.Column<bool>(type: "boolean", nullable: false),
                    Tags = table.Column<List<string>>(type: "text[]", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Dish", x => x.DishId);
                    table.CheckConstraint("ck_Dish_ItemType", "\"ItemType\" IN ('dish', 'beverage', 'alcohol')");
                    table.CheckConstraint("ck_Dish_PaymentSubject", "\"PaymentSubject\" IN ('commodity', 'excise_commodity')");
                    table.CheckConstraint("ck_Dish_Station", "\"Station\" IN ('kitchen', 'bar', 'pastry')");
                    table.CheckConstraint("ck_Dish_Status", "\"Status\" IN ('draft', 'approved', 'archived')");
                    table.CheckConstraint("ck_Dish_VatRate", "\"VatRate\" IN ('none', '0', '5', '7', '10', '22')");
                });

            migrationBuilder.CreateTable(
                name: "Ingredient",
                columns: table => new
                {
                    IngredientId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Kind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Unit = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    Allergens = table.Column<List<string>>(type: "text[]", nullable: false),
                    ContainsGmo = table.Column<bool>(type: "boolean", nullable: false),
                    ProteinPer100 = table.Column<decimal>(type: "numeric(6,2)", precision: 6, scale: 2, nullable: true),
                    FatPer100 = table.Column<decimal>(type: "numeric(6,2)", precision: 6, scale: 2, nullable: true),
                    CarbsPer100 = table.Column<decimal>(type: "numeric(6,2)", precision: 6, scale: 2, nullable: true),
                    KcalPer100 = table.Column<decimal>(type: "numeric(6,1)", precision: 6, scale: 1, nullable: true),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Ingredient", x => x.IngredientId);
                    table.CheckConstraint("ck_Ingredient_Kind", "\"Kind\" IN ('raw', 'semi_finished')");
                    table.CheckConstraint("ck_Ingredient_Unit", "\"Unit\" IN ('g', 'ml')");
                });

            migrationBuilder.CreateTable(
                name: "Menu",
                columns: table => new
                {
                    MenuId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    EffectiveFrom = table.Column<DateOnly>(type: "date", nullable: false),
                    EffectiveTo = table.Column<DateOnly>(type: "date", nullable: true),
                    Currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    Website = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    ClaimsContact = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    SupervisoryBody = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Menu", x => x.MenuId);
                    table.CheckConstraint("ck_Menu_Status", "\"Status\" IN ('draft', 'approved', 'archived')");
                });

            migrationBuilder.CreateTable(
                name: "ModifierGroup",
                columns: table => new
                {
                    ModifierGroupId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    MinSelect = table.Column<short>(type: "smallint", nullable: false),
                    MaxSelect = table.Column<short>(type: "smallint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ModifierGroup", x => x.ModifierGroupId);
                });

            migrationBuilder.CreateTable(
                name: "MenuOverride",
                columns: table => new
                {
                    DishId = table.Column<Guid>(type: "uuid", nullable: false),
                    LocalPrice = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: true),
                    IsAvailable = table.Column<bool>(type: "boolean", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MenuOverride", x => x.DishId);
                    table.ForeignKey(
                        name: "FK_MenuOverride_Dish_DishId",
                        column: x => x.DishId,
                        principalTable: "Dish",
                        principalColumn: "DishId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Recipe",
                columns: table => new
                {
                    RecipeId = table.Column<Guid>(type: "uuid", nullable: false),
                    DishId = table.Column<Guid>(type: "uuid", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    Yield = table.Column<decimal>(type: "numeric(8,2)", precision: 8, scale: 2, nullable: false),
                    YieldUnit = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    SemiFinishedYield = table.Column<decimal>(type: "numeric(8,2)", precision: 8, scale: 2, nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamptz", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Recipe", x => x.RecipeId);
                    table.CheckConstraint("ck_Recipe_YieldUnit", "\"YieldUnit\" IN ('g', 'ml')");
                    table.ForeignKey(
                        name: "FK_Recipe_Dish_DishId",
                        column: x => x.DishId,
                        principalTable: "Dish",
                        principalColumn: "DishId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "DishModifierGroup",
                columns: table => new
                {
                    DishId = table.Column<Guid>(type: "uuid", nullable: false),
                    ModifierGroupId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DishModifierGroup", x => new { x.DishId, x.ModifierGroupId });
                    table.ForeignKey(
                        name: "FK_DishModifierGroup_Dish_DishId",
                        column: x => x.DishId,
                        principalTable: "Dish",
                        principalColumn: "DishId",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_DishModifierGroup_ModifierGroup_ModifierGroupId",
                        column: x => x.ModifierGroupId,
                        principalTable: "ModifierGroup",
                        principalColumn: "ModifierGroupId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ModifierOption",
                columns: table => new
                {
                    ModifierOptionId = table.Column<Guid>(type: "uuid", nullable: false),
                    ModifierGroupId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    PriceDelta = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    AddsAllergens = table.Column<List<string>>(type: "text[]", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ModifierOption", x => x.ModifierOptionId);
                    table.ForeignKey(
                        name: "FK_ModifierOption_ModifierGroup_ModifierGroupId",
                        column: x => x.ModifierGroupId,
                        principalTable: "ModifierGroup",
                        principalColumn: "ModifierGroupId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "RecipeLine",
                columns: table => new
                {
                    RecipeId = table.Column<Guid>(type: "uuid", nullable: false),
                    IngredientId = table.Column<Guid>(type: "uuid", nullable: false),
                    Gross = table.Column<decimal>(type: "numeric(8,2)", precision: 8, scale: 2, nullable: false),
                    Net = table.Column<decimal>(type: "numeric(8,2)", precision: 8, scale: 2, nullable: false),
                    Unit = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RecipeLine", x => new { x.RecipeId, x.IngredientId });
                    table.CheckConstraint("ck_RecipeLine_Unit", "\"Unit\" IN ('g', 'ml')");
                    table.ForeignKey(
                        name: "FK_RecipeLine_Ingredient_IngredientId",
                        column: x => x.IngredientId,
                        principalTable: "Ingredient",
                        principalColumn: "IngredientId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RecipeLine_Recipe_RecipeId",
                        column: x => x.RecipeId,
                        principalTable: "Recipe",
                        principalColumn: "RecipeId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Dish_Code",
                table: "Dish",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DishModifierGroup_ModifierGroupId",
                table: "DishModifierGroup",
                column: "ModifierGroupId");

            migrationBuilder.CreateIndex(
                name: "IX_ModifierOption_ModifierGroupId",
                table: "ModifierOption",
                column: "ModifierGroupId");

            migrationBuilder.CreateIndex(
                name: "IX_Recipe_DishId",
                table: "Recipe",
                column: "DishId",
                filter: "\"IsActive\" = true");

            migrationBuilder.CreateIndex(
                name: "IX_Recipe_DishId_Version",
                table: "Recipe",
                columns: new[] { "DishId", "Version" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_RecipeLine_IngredientId",
                table: "RecipeLine",
                column: "IngredientId");

            migrationBuilder.CreateIndex(
                name: "IX_RecipeLine_RecipeId",
                table: "RecipeLine",
                column: "RecipeId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DishModifierGroup");

            migrationBuilder.DropTable(
                name: "Menu");

            migrationBuilder.DropTable(
                name: "MenuOverride");

            migrationBuilder.DropTable(
                name: "ModifierOption");

            migrationBuilder.DropTable(
                name: "RecipeLine");

            migrationBuilder.DropTable(
                name: "ModifierGroup");

            migrationBuilder.DropTable(
                name: "Ingredient");

            migrationBuilder.DropTable(
                name: "Recipe");

            migrationBuilder.DropTable(
                name: "Dish");
        }
    }
}
