using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Roadmapper.Data.Migrations
{
    /// <inheritdoc />
    public partial class BillUploadedSows : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<int>(
                name: "SowId",
                table: "SowBilling",
                type: "INTEGER",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "INTEGER");

            migrationBuilder.AddColumn<int>(
                name: "DevCategoryId",
                table: "SowBilling",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DevProjectId",
                table: "SowBilling",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_SowBilling_DevCategoryId",
                table: "SowBilling",
                column: "DevCategoryId");

            migrationBuilder.CreateIndex(
                name: "IX_SowBilling_DevProjectId",
                table: "SowBilling",
                column: "DevProjectId");

            migrationBuilder.AddCheckConstraint(
                name: "CK_SowBilling_OneTarget",
                table: "SowBilling",
                sql: "(\"SowId\" IS NULL) <> (\"DevProjectId\" IS NULL)");

            migrationBuilder.AddForeignKey(
                name: "FK_SowBilling_DevCostCategories_DevCategoryId",
                table: "SowBilling",
                column: "DevCategoryId",
                principalTable: "DevCostCategories",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_SowBilling_DevProjects_DevProjectId",
                table: "SowBilling",
                column: "DevProjectId",
                principalTable: "DevProjects",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_SowBilling_DevCostCategories_DevCategoryId",
                table: "SowBilling");

            migrationBuilder.DropForeignKey(
                name: "FK_SowBilling_DevProjects_DevProjectId",
                table: "SowBilling");

            migrationBuilder.DropIndex(
                name: "IX_SowBilling_DevCategoryId",
                table: "SowBilling");

            migrationBuilder.DropIndex(
                name: "IX_SowBilling_DevProjectId",
                table: "SowBilling");

            migrationBuilder.DropCheckConstraint(
                name: "CK_SowBilling_OneTarget",
                table: "SowBilling");

            migrationBuilder.DropColumn(
                name: "DevCategoryId",
                table: "SowBilling");

            migrationBuilder.DropColumn(
                name: "DevProjectId",
                table: "SowBilling");

            migrationBuilder.AlterColumn<int>(
                name: "SowId",
                table: "SowBilling",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "INTEGER",
                oldNullable: true);
        }
    }
}
