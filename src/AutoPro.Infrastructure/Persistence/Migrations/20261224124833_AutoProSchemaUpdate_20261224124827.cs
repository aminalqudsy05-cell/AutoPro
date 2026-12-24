using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AutoPro.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AutoProSchemaUpdate_20261224124827 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (
                    SELECT [VehicleId]
                    FROM [Purchases]
                    WHERE [Status] = 2
                    GROUP BY [VehicleId]
                    HAVING COUNT(*) > 1
                )
                    THROW 51000, 'AUTO PRO: duplicate received purchases exist for a vehicle. Reconcile these records before applying this migration.', 1;
                """);

            migrationBuilder.DropIndex(
                name: "IX_Purchases_VehicleId",
                table: "Purchases");

            migrationBuilder.CreateIndex(
                name: "IX_Purchases_VehicleId",
                table: "Purchases",
                column: "VehicleId",
                unique: true,
                filter: "[Status] = 2");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Purchases_VehicleId",
                table: "Purchases");

            migrationBuilder.CreateIndex(
                name: "IX_Purchases_VehicleId",
                table: "Purchases",
                column: "VehicleId");
        }
    }
}
