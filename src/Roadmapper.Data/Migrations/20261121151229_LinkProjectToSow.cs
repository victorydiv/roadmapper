using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Roadmapper.Data.Migrations
{
    /// <inheritdoc />
    public partial class LinkProjectToSow : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "SowId",
                table: "DevProjects",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_DevProjects_SowId",
                table: "DevProjects",
                column: "SowId",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_DevProjects_Sows_SowId",
                table: "DevProjects",
                column: "SowId",
                principalTable: "Sows",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_DevProjects_Sows_SowId",
                table: "DevProjects");

            migrationBuilder.DropIndex(
                name: "IX_DevProjects_SowId",
                table: "DevProjects");

            migrationBuilder.DropColumn(
                name: "SowId",
                table: "DevProjects");
        }
    }
}
