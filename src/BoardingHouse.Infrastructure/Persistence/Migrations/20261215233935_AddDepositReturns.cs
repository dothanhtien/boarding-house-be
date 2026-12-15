using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BoardingHouse.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddDepositReturns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "deposit_returns",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    lease_id = table.Column<Guid>(type: "uuid", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false, defaultValue: "PENDING"),
                    deposit_original = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    deduction_amount = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    deduction_reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    returned_amount = table.Column<decimal>(type: "numeric(18,2)", nullable: true),
                    returned_at = table.Column<DateOnly>(type: "date", nullable: true),
                    processed_by = table.Column<Guid>(type: "uuid", nullable: true),
                    note = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_deposit_returns", x => x.id);
                    table.CheckConstraint("ck_deposit_returns_completed", "(status = 'COMPLETED') = (returned_amount IS NOT NULL AND returned_at IS NOT NULL AND processed_by IS NOT NULL) AND (returned_amount IS NULL OR returned_amount = deposit_original - deduction_amount)");
                    table.CheckConstraint("ck_deposit_returns_deduction_amount", "deduction_amount >= 0 AND deduction_amount <= deposit_original");
                    table.CheckConstraint("ck_deposit_returns_deduction_reason", "deduction_amount = 0 OR deduction_reason IS NOT NULL");
                    table.CheckConstraint("ck_deposit_returns_deposit_original", "deposit_original > 0");
                    table.ForeignKey(
                        name: "fk_deposit_returns_leases_lease_id",
                        column: x => x.lease_id,
                        principalTable: "leases",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_deposit_returns_organizations_organization_id",
                        column: x => x.organization_id,
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_deposit_returns_users_processed_by",
                        column: x => x.processed_by,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_payments_deposit_return_id",
                table: "payments",
                column: "deposit_return_id");

            migrationBuilder.CreateIndex(
                name: "ix_deposit_returns_lease_id_live",
                table: "deposit_returns",
                column: "lease_id",
                unique: true,
                filter: "status <> 'CANCELLED'");

            migrationBuilder.CreateIndex(
                name: "ix_deposit_returns_organization_id_status",
                table: "deposit_returns",
                columns: new[] { "organization_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_deposit_returns_processed_by",
                table: "deposit_returns",
                column: "processed_by");

            migrationBuilder.AddForeignKey(
                name: "fk_payments_deposit_returns_deposit_return_id",
                table: "payments",
                column: "deposit_return_id",
                principalTable: "deposit_returns",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_payments_deposit_returns_deposit_return_id",
                table: "payments");

            migrationBuilder.DropTable(
                name: "deposit_returns");

            migrationBuilder.DropIndex(
                name: "ix_payments_deposit_return_id",
                table: "payments");
        }
    }
}
