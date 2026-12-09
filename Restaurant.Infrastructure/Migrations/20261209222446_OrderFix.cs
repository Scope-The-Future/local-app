using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Restaraunt.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class OrderFix : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_OrderItem_Dish_DishId",
                table: "OrderItem");

            migrationBuilder.DropTable(
                name: "OrderItemModifier");

            migrationBuilder.DropCheckConstraint(
                name: "ck_Order_Type",
                table: "Order");

            migrationBuilder.DropColumn(
                name: "DishName",
                table: "OrderItem");

            migrationBuilder.DropColumn(
                name: "LineTotal",
                table: "OrderItem");

            migrationBuilder.DropColumn(
                name: "ItemsCount",
                table: "Order");

            migrationBuilder.DropColumn(
                name: "UpdatedAt",
                table: "Order");

            // ФИКС #2a: Quantity -> Qty (а не StationId). Сохраняем количество и его тип (integer).
            migrationBuilder.RenameColumn(
                name: "Quantity",
                table: "OrderItem",
                newName: "Qty");

            migrationBuilder.RenameColumn(
                name: "DishId",
                table: "OrderItem",
                newName: "MenuItemId");

            migrationBuilder.RenameColumn(
                name: "Comment",
                table: "OrderItem",
                newName: "Notes");

            migrationBuilder.RenameIndex(
                name: "IX_OrderItem_DishId",
                table: "OrderItem",
                newName: "IX_OrderItem_MenuItemId");

            migrationBuilder.RenameColumn(
                name: "Type",
                table: "Order",
                newName: "Source");

            migrationBuilder.RenameColumn(
                name: "Comment",
                table: "Order",
                newName: "CancelReason");

            migrationBuilder.AddColumn<DateTime>(
                name: "AcceptedAt",
                table: "OrderItem",
                type: "timestamptz",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CancelReason",
                table: "OrderItem",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "CancelledAt",
                table: "OrderItem",
                type: "timestamptz",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Course",
                table: "OrderItem",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "CreatedAt",
                table: "OrderItem",
                type: "timestamptz",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            migrationBuilder.AddColumn<Guid>(
                name: "OperationId",
                table: "OrderItem",
                type: "uuid",
                nullable: true);

            // ФИКС #2b: StationId — НОВАЯ колонка smallint NOT NULL DEFAULT 1.
            // Тип smallint совпадает с PreparationStation.Id (FK корректный).
            // DEFAULT 1 backfill'ит legacy-позиции на kitchen (валидный FK после seed'а Station).
            // (Колонка Qty больше не добавляется отдельно — она получена переименованием из Quantity.)
            migrationBuilder.AddColumn<short>(
                name: "StationId",
                table: "OrderItem",
                type: "smallint",
                nullable: false,
                defaultValue: (short)1);

            migrationBuilder.AddColumn<DateTime>(
                name: "ReadyAt",
                table: "OrderItem",
                type: "timestamptz",
                nullable: true);

            migrationBuilder.AddColumn<short>(
                name: "Seat",
                table: "OrderItem",
                type: "smallint",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ServedAt",
                table: "OrderItem",
                type: "timestamptz",
                nullable: true);

            // ФИКС #3: default "accepted" (валидное значение из ck_OrderItem_Status) вместо "".
            migrationBuilder.AddColumn<string>(
                name: "Status",
                table: "OrderItem",
                type: "character varying(32)",
                maxLength: 32,
                nullable: false,
                defaultValue: "accepted");

            migrationBuilder.AddColumn<DateTime>(
                name: "UpdatedAt",
                table: "OrderItem",
                type: "timestamptz",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            // ФИКС #1: varchar -> integer требует явного USING (PG не приводит автоматически).
            // Старые значения Number — числовые строки ("42"), приведение безопасно.
            // NOT NULL сохраняется автоматически (ALTER TYPE не меняет nullability).
            migrationBuilder.Sql(
                "ALTER TABLE \"Order\" ALTER COLUMN \"Number\" TYPE integer USING \"Number\"::integer;");

            migrationBuilder.AddColumn<short>(
                name: "Covers",
                table: "Order",
                type: "smallint",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "CreatedBy",
                table: "Order",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "OperationId",
                table: "Order",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            // ФИКС #4: legacy-заказы получили Guid.Empty после AddColumn -> коллизия на уникальном индексе.
            // Раздаём каждому legacy-заказу свежий uuid ДО создания индекса. На пустой БД UPDATE затронет 0 строк.
            // (gen_random_uuid() встроена в PG >= 13; при PG < 13 нужно расширение pgcrypto.)
            migrationBuilder.Sql(
                "UPDATE \"Order\" SET \"OperationId\" = gen_random_uuid() " +
                "WHERE \"OperationId\" = '00000000-0000-0000-0000-000000000000';");

            migrationBuilder.CreateTable(
                name: "Station",
                columns: table => new
                {
                    Id = table.Column<short>(type: "smallint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Code = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Name = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Station", x => x.Id);
                    table.CheckConstraint("ck_Station_Code", "\"Code\" <> ''");
                    table.CheckConstraint("ck_Station_Name", "\"Name\" <> ''");
                });

            migrationBuilder.CreateTable(
                name: "StopList",
                columns: table => new
                {
                    MenuItemId = table.Column<Guid>(type: "uuid", nullable: false),
                    Reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamptz", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StopList", x => x.MenuItemId);
                    table.ForeignKey(
                        name: "FK_StopList_Dish_MenuItemId",
                        column: x => x.MenuItemId,
                        principalTable: "Dish",
                        principalColumn: "DishId",
                        onDelete: ReferentialAction.Cascade);
                });

            // ФИКС #5: добавлена pastry (3) — PreparationStation.cs требует сид 1=kitchen, 2=bar, 3=pastry.
            migrationBuilder.InsertData(
                table: "Station",
                columns: new[] { "Id", "Code", "Name" },
                values: new object[,]
                {
                    { (short)1, "kitchen", "Кухня" },
                    { (short)2, "bar", "Бар" },
                    { (short)3, "pastry", "Кондитерский цех" }
                });

            migrationBuilder.CreateIndex(
                name: "IX_OrderItem_OperationId",
                table: "OrderItem",
                column: "OperationId",
                unique: true,
                filter: "\"OperationId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_OrderItem_StationId",
                table: "OrderItem",
                column: "StationId");

            migrationBuilder.CreateIndex(
                name: "IX_OrderItem_StationId_Status_Course_CreatedAt",
                table: "OrderItem",
                columns: new[] { "StationId", "Status", "Course", "CreatedAt" });

            migrationBuilder.AddCheckConstraint(
                name: "ck_OrderItem_Qty",
                table: "OrderItem",
                sql: "\"Qty\" > 0");

            migrationBuilder.AddCheckConstraint(
                name: "ck_OrderItem_Status",
                table: "OrderItem",
                sql: "\"Status\" IN ('accepted', 'in_progress', 'ready', 'served', 'cancelled')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_OrderItem_UnitPrice",
                table: "OrderItem",
                sql: "\"UnitPrice\" >= 0");

            migrationBuilder.CreateIndex(
                name: "IX_Order_OperationId",
                table: "Order",
                column: "OperationId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Order_Status",
                table: "Order",
                column: "Status");

            migrationBuilder.AddCheckConstraint(
                name: "ck_Order_ClosedAt",
                table: "Order",
                sql: "\"ClosedAt\" IS NULL OR \"ClosedAt\" >= \"CreatedAt\"");

            migrationBuilder.AddCheckConstraint(
                name: "ck_Order_Number",
                table: "Order",
                sql: "\"Number\" > 0");

            // ФИКС #6: legacy-заказы несут в Source старые значения ('dine_in'/'takeaway'/'delivery'),
            // а новый ck_Order_Source допускает только 'hall'/'online'. Маппим ДО добавления check.
            // dine_in -> hall (официант в зале); takeaway/delivery -> online (вне зала).
            // На пустой БД UPDATE затронет 0 строк.
            migrationBuilder.Sql(
                "UPDATE \"Order\" SET \"Source\" = " +
                "CASE WHEN \"Source\" = 'dine_in' THEN 'hall' ELSE 'online' END " +
                "WHERE \"Source\" IN ('dine_in', 'takeaway', 'delivery');");

            migrationBuilder.AddCheckConstraint(
                name: "ck_Order_Source",
                table: "Order",
                sql: "\"Source\" IN ('hall', 'online')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_Order_TotalAmount",
                table: "Order",
                sql: "\"TotalAmount\" >= 0");

            migrationBuilder.CreateIndex(
                name: "IX_Station_Code",
                table: "Station",
                column: "Code",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_OrderItem_Dish_MenuItemId",
                table: "OrderItem",
                column: "MenuItemId",
                principalTable: "Dish",
                principalColumn: "DishId",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_OrderItem_Station_StationId",
                table: "OrderItem",
                column: "StationId",
                principalTable: "Station",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        /// <remarks>
        /// Down симметричен Up с учётом исправлений #1/#2. Data-migration UPDATE'ы (backfill'ы
        /// OperationId и Source) намеренно не откатываются — обратное преобразование 'hall'/'online' ->
        /// 'dine_in'/'takeaway'/'delivery' неоднозначно и бессмысленно для rollback'а схемы.
        /// </remarks>
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_OrderItem_Dish_MenuItemId",
                table: "OrderItem");

            migrationBuilder.DropForeignKey(
                name: "FK_OrderItem_Station_StationId",
                table: "OrderItem");

            migrationBuilder.DropTable(
                name: "Station");

            migrationBuilder.DropTable(
                name: "StopList");

            migrationBuilder.DropIndex(
                name: "IX_OrderItem_OperationId",
                table: "OrderItem");

            migrationBuilder.DropIndex(
                name: "IX_OrderItem_StationId",
                table: "OrderItem");

            migrationBuilder.DropIndex(
                name: "IX_OrderItem_StationId_Status_Course_CreatedAt",
                table: "OrderItem");

            migrationBuilder.DropCheckConstraint(
                name: "ck_OrderItem_Qty",
                table: "OrderItem");

            migrationBuilder.DropCheckConstraint(
                name: "ck_OrderItem_Status",
                table: "OrderItem");

            migrationBuilder.DropCheckConstraint(
                name: "ck_OrderItem_UnitPrice",
                table: "OrderItem");

            migrationBuilder.DropIndex(
                name: "IX_Order_OperationId",
                table: "Order");

            migrationBuilder.DropIndex(
                name: "IX_Order_Status",
                table: "Order");

            migrationBuilder.DropCheckConstraint(
                name: "ck_Order_ClosedAt",
                table: "Order");

            migrationBuilder.DropCheckConstraint(
                name: "ck_Order_Number",
                table: "Order");

            migrationBuilder.DropCheckConstraint(
                name: "ck_Order_Source",
                table: "Order");

            migrationBuilder.DropCheckConstraint(
                name: "ck_Order_TotalAmount",
                table: "Order");

            migrationBuilder.DropColumn(
                name: "AcceptedAt",
                table: "OrderItem");

            migrationBuilder.DropColumn(
                name: "CancelReason",
                table: "OrderItem");

            migrationBuilder.DropColumn(
                name: "CancelledAt",
                table: "OrderItem");

            migrationBuilder.DropColumn(
                name: "Course",
                table: "OrderItem");

            migrationBuilder.DropColumn(
                name: "CreatedAt",
                table: "OrderItem");

            migrationBuilder.DropColumn(
                name: "OperationId",
                table: "OrderItem");

            // ФИКС #2 (Down): StationId — это добавленная колонка, её и дропаем (а не Qty).
            migrationBuilder.DropColumn(
                name: "StationId",
                table: "OrderItem");

            migrationBuilder.DropColumn(
                name: "ReadyAt",
                table: "OrderItem");

            migrationBuilder.DropColumn(
                name: "Seat",
                table: "OrderItem");

            migrationBuilder.DropColumn(
                name: "ServedAt",
                table: "OrderItem");

            migrationBuilder.DropColumn(
                name: "Status",
                table: "OrderItem");

            migrationBuilder.DropColumn(
                name: "UpdatedAt",
                table: "OrderItem");

            migrationBuilder.DropColumn(
                name: "Covers",
                table: "Order");

            migrationBuilder.DropColumn(
                name: "CreatedBy",
                table: "Order");

            migrationBuilder.DropColumn(
                name: "OperationId",
                table: "Order");

            // ФИКС #2 (Down): Qty -> Quantity (обратный rename).
            migrationBuilder.RenameColumn(
                name: "Qty",
                table: "OrderItem",
                newName: "Quantity");

            migrationBuilder.RenameColumn(
                name: "Notes",
                table: "OrderItem",
                newName: "Comment");

            migrationBuilder.RenameColumn(
                name: "MenuItemId",
                table: "OrderItem",
                newName: "DishId");

            migrationBuilder.RenameIndex(
                name: "IX_OrderItem_MenuItemId",
                table: "OrderItem",
                newName: "IX_OrderItem_DishId");

            migrationBuilder.RenameColumn(
                name: "Source",
                table: "Order",
                newName: "Type");

            migrationBuilder.RenameColumn(
                name: "CancelReason",
                table: "Order",
                newName: "Comment");

            migrationBuilder.AddColumn<string>(
                name: "DishName",
                table: "OrderItem",
                type: "character varying(120)",
                maxLength: 120,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<decimal>(
                name: "LineTotal",
                table: "OrderItem",
                type: "numeric(10,2)",
                precision: 10,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            // ФИКС #1 (Down): int -> varchar(16) с явным USING (симметрично Up; не полагаемся на
            // автоматический assignment-cast, который в разных минорных версиях PG ведёт себя по-разному).
            migrationBuilder.Sql(
                "ALTER TABLE \"Order\" ALTER COLUMN \"Number\" TYPE character varying(16) USING \"Number\"::varchar;");

            migrationBuilder.AddColumn<short>(
                name: "ItemsCount",
                table: "Order",
                type: "smallint",
                nullable: false,
                defaultValue: (short)0);

            migrationBuilder.AddColumn<DateTime>(
                name: "UpdatedAt",
                table: "Order",
                type: "timestamptz",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            migrationBuilder.CreateTable(
                name: "OrderItemModifier",
                columns: table => new
                {
                    OrderItemModifierId = table.Column<Guid>(type: "uuid", nullable: false),
                    ModifierOptionId = table.Column<Guid>(type: "uuid", nullable: false),
                    OrderItemId = table.Column<Guid>(type: "uuid", nullable: false),
                    OptionName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    PriceDelta = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    Quantity = table.Column<short>(type: "smallint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrderItemModifier", x => x.OrderItemModifierId);
                    table.ForeignKey(
                        name: "FK_OrderItemModifier_ModifierOption_ModifierOptionId",
                        column: x => x.ModifierOptionId,
                        principalTable: "ModifierOption",
                        principalColumn: "ModifierOptionId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_OrderItemModifier_OrderItem_OrderItemId",
                        column: x => x.OrderItemId,
                        principalTable: "OrderItem",
                        principalColumn: "OrderItemId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_Order_Type",
                table: "Order",
                sql: "\"Type\" IN ('dine_in', 'takeaway', 'delivery')");

            migrationBuilder.CreateIndex(
                name: "IX_OrderItemModifier_ModifierOptionId",
                table: "OrderItemModifier",
                column: "ModifierOptionId");

            migrationBuilder.CreateIndex(
                name: "IX_OrderItemModifier_OrderItemId",
                table: "OrderItemModifier",
                column: "OrderItemId");

            migrationBuilder.AddForeignKey(
                name: "FK_OrderItem_Dish_DishId",
                table: "OrderItem",
                column: "DishId",
                principalTable: "Dish",
                principalColumn: "DishId",
                onDelete: ReferentialAction.Restrict);
        }
    }
}