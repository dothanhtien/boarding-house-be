using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BoardingHouse.Infrastructure.Persistence.Migrations
{
    // Empty on purpose: the previous release still reads billing_day / default_billing_day while this one is deployed,
    // so the nullable columns and their checks stay until a later release drops them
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
