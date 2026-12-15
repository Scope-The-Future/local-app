using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Restaraunt.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class WebSockets : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "FleetSyncBaseUrl",
                table: "Points",
                type: "character varying(512)",
                maxLength: 512,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "GatewayWsUrl",
                table: "Points",
                type: "character varying(512)",
                maxLength: 512,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PointToken",
                table: "Points",
                type: "character varying(256)",
                maxLength: 256,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PushToken",
                table: "Points",
                type: "character varying(256)",
                maxLength: 256,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "IncomingUpdate",
                columns: table => new
                {
                    IncomingUpdateId = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    UpdateId = table.Column<long>(type: "bigint", nullable: true),
                    Kind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    ReceivedAt = table.Column<DateTime>(type: "timestamptz", nullable: false),
                    AppliedAt = table.Column<DateTime>(type: "timestamptz", nullable: false),
                    Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    LastError = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_IncomingUpdate", x => x.IncomingUpdateId);
                });

            migrationBuilder.CreateTable(
                name: "OutboxEvent",
                columns: table => new
                {
                    OutboxEventId = table.Column<Guid>(type: "uuid", nullable: false),
                    Type = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    DataJson = table.Column<string>(type: "text", nullable: false),
                    OccurredAt = table.Column<DateTime>(type: "timestamptz", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    Attempts = table.Column<int>(type: "integer", nullable: false),
                    NextAttemptAt = table.Column<DateTime>(type: "timestamptz", nullable: true),
                    LastError = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    SentAt = table.Column<DateTime>(type: "timestamptz", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OutboxEvent", x => x.OutboxEventId);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Points_Code",
                table: "Points",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_IncomingUpdate_UpdateId",
                table: "IncomingUpdate",
                column: "UpdateId",
                unique: true,
                filter: "\"UpdateId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_OutboxEvent_Status",
                table: "OutboxEvent",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "IX_OutboxEvent_Status_NextAttemptAt_OccurredAt",
                table: "OutboxEvent",
                columns: new[] { "Status", "NextAttemptAt", "OccurredAt" },
                filter: "\"Status\" = 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "IncomingUpdate");

            migrationBuilder.DropTable(
                name: "OutboxEvent");

            migrationBuilder.DropIndex(
                name: "IX_Points_Code",
                table: "Points");

            migrationBuilder.DropColumn(
                name: "FleetSyncBaseUrl",
                table: "Points");

            migrationBuilder.DropColumn(
                name: "GatewayWsUrl",
                table: "Points");

            migrationBuilder.DropColumn(
                name: "PointToken",
                table: "Points");

            migrationBuilder.DropColumn(
                name: "PushToken",
                table: "Points");
        }
    }
}
