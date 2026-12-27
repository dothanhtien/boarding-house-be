using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BoardingHouse.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddNotificationTriggers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "auto_send_invoices",
                table: "organization_settings",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "invoice_reminder_days_before",
                table: "organization_settings",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "invoice_reminders",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    invoice_id = table.Column<Guid>(type: "uuid", nullable: false),
                    channel = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_invoice_reminders", x => x.id);
                    table.ForeignKey(
                        name: "fk_invoice_reminders_invoices_invoice_id",
                        column: x => x.invoice_id,
                        principalTable: "invoices",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "lease_expiry_notices",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    lease_id = table.Column<Guid>(type: "uuid", nullable: false),
                    end_date = table.Column<DateOnly>(type: "date", nullable: false),
                    days_before = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_lease_expiry_notices", x => x.id);
                    table.ForeignKey(
                        name: "fk_lease_expiry_notices_leases_lease_id",
                        column: x => x.lease_id,
                        principalTable: "leases",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "task_notices",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    task_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_task_notices", x => x.id);
                    table.ForeignKey(
                        name: "fk_task_notices_tasks_task_id",
                        column: x => x.task_id,
                        principalTable: "tasks",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_organization_settings_invoice_reminder_days_before",
                table: "organization_settings",
                sql: "invoice_reminder_days_before IS NULL OR (invoice_reminder_days_before BETWEEN 1 AND 15)");

            migrationBuilder.CreateIndex(
                name: "ix_invoice_reminders_invoice_id_created_at",
                table: "invoice_reminders",
                columns: new[] { "invoice_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_lease_expiry_notices_lease_id_end_date_days_before",
                table: "lease_expiry_notices",
                columns: new[] { "lease_id", "end_date", "days_before" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_task_notices_task_id_kind",
                table: "task_notices",
                columns: new[] { "task_id", "kind" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "invoice_reminders");

            migrationBuilder.DropTable(
                name: "lease_expiry_notices");

            migrationBuilder.DropTable(
                name: "task_notices");

            migrationBuilder.DropCheckConstraint(
                name: "ck_organization_settings_invoice_reminder_days_before",
                table: "organization_settings");

            migrationBuilder.DropColumn(
                name: "auto_send_invoices",
                table: "organization_settings");

            migrationBuilder.DropColumn(
                name: "invoice_reminder_days_before",
                table: "organization_settings");
        }
    }
}
