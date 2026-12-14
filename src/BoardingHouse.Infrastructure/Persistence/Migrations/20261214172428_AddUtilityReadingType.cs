using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BoardingHouse.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddUtilityReadingType : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_utility_readings_room_id_reading_month_service_id",
                table: "utility_readings");

            migrationBuilder.DropCheckConstraint(
                name: "ck_utility_readings_reading_month",
                table: "utility_readings");

            migrationBuilder.AlterColumn<DateOnly>(
                name: "reading_month",
                table: "utility_readings",
                type: "date",
                nullable: true,
                oldClrType: typeof(DateOnly),
                oldType: "date");

            migrationBuilder.AddColumn<string>(
                name: "type",
                table: "utility_readings",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "PERIODIC");

            migrationBuilder.CreateIndex(
                name: "ix_utility_readings_room_id_reading_month_service_id",
                table: "utility_readings",
                columns: new[] { "room_id", "reading_month", "service_id" },
                unique: true,
                filter: "deleted_at IS NULL AND type = 'PERIODIC'");

            migrationBuilder.AddCheckConstraint(
                name: "ck_utility_readings_billed_lease_id",
                table: "utility_readings",
                sql: "(type <> 'MOVE_IN' OR billed_lease_id IS NULL) AND (type <> 'MOVE_OUT' OR billed_lease_id IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_utility_readings_reading_month",
                table: "utility_readings",
                sql: "(type = 'PERIODIC') = (reading_month IS NOT NULL) AND (reading_month IS NULL OR EXTRACT(DAY FROM reading_month) = 1)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_utility_readings_room_id_reading_month_service_id",
                table: "utility_readings");

            migrationBuilder.DropCheckConstraint(
                name: "ck_utility_readings_billed_lease_id",
                table: "utility_readings");

            migrationBuilder.DropCheckConstraint(
                name: "ck_utility_readings_reading_month",
                table: "utility_readings");

            migrationBuilder.DropColumn(
                name: "type",
                table: "utility_readings");

            migrationBuilder.AlterColumn<DateOnly>(
                name: "reading_month",
                table: "utility_readings",
                type: "date",
                nullable: false,
                defaultValue: new DateOnly(1, 1, 1),
                oldClrType: typeof(DateOnly),
                oldType: "date",
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_utility_readings_room_id_reading_month_service_id",
                table: "utility_readings",
                columns: new[] { "room_id", "reading_month", "service_id" },
                unique: true,
                filter: "deleted_at IS NULL");

            migrationBuilder.AddCheckConstraint(
                name: "ck_utility_readings_reading_month",
                table: "utility_readings",
                sql: "EXTRACT(DAY FROM reading_month) = 1");
        }
    }
}
