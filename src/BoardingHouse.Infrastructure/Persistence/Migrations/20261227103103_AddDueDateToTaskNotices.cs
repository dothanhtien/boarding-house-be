using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BoardingHouse.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddDueDateToTaskNotices : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_task_notices_task_id_kind",
                table: "task_notices");

            migrationBuilder.AddColumn<DateOnly>(
                name: "due_date",
                table: "task_notices",
                type: "date",
                nullable: false,
                defaultValue: new DateOnly(1, 1, 1));

            migrationBuilder.Sql("ALTER TABLE task_notices ALTER COLUMN due_date DROP DEFAULT;");

            migrationBuilder.CreateIndex(
                name: "ix_task_notices_task_id_kind_due_date",
                table: "task_notices",
                columns: new[] { "task_id", "kind", "due_date" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_task_notices_task_id_kind_due_date",
                table: "task_notices");

            migrationBuilder.DropColumn(
                name: "due_date",
                table: "task_notices");

            migrationBuilder.CreateIndex(
                name: "ix_task_notices_task_id_kind",
                table: "task_notices",
                columns: new[] { "task_id", "kind" },
                unique: true);
        }
    }
}
