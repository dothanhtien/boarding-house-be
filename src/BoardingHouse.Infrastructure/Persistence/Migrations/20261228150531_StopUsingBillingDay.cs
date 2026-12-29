using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BoardingHouse.Infrastructure.Persistence.Migrations
{
    // Empty on purpose: the previous release still reads billing_day / default_billing_day while this one is deployed.
    // TODO: drop them (leases, properties, organization_settings) and their checks in the next release, by hand:
    // the model no longer has them, so EF generates an empty migration
    public partial class StopUsingBillingDay : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
        }
    }
}
