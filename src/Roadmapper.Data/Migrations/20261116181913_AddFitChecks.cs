using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Roadmapper.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddFitChecks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ComparisonSettings",
                columns: table => new
                {
                    Category = table.Column<string>(type: "TEXT", maxLength: 30, nullable: false),
                    StandardApplicationId = table.Column<int>(type: "INTEGER", nullable: true),
                    SwitchMargin = table.Column<int>(type: "INTEGER", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ComparisonSettings", x => x.Category);
                    table.ForeignKey(
                        name: "FK_ComparisonSettings_Applications_StandardApplicationId",
                        column: x => x.StandardApplicationId,
                        principalTable: "Applications",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "FitChecks",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Category = table.Column<string>(type: "TEXT", maxLength: 30, nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    TradingPartnerId = table.Column<int>(type: "INTEGER", nullable: true),
                    SiteProfileId = table.Column<int>(type: "INTEGER", nullable: true),
                    Notes = table.Column<string>(type: "TEXT", maxLength: 4000, nullable: true),
                    RecommendedApplicationId = table.Column<int>(type: "INTEGER", nullable: true),
                    Verdict = table.Column<string>(type: "TEXT", maxLength: 20, nullable: true),
                    ChosenApplicationId = table.Column<int>(type: "INTEGER", nullable: true),
                    OverrideReason = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FitChecks", x => x.Id);
                    table.ForeignKey(
                        name: "FK_FitChecks_Applications_ChosenApplicationId",
                        column: x => x.ChosenApplicationId,
                        principalTable: "Applications",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_FitChecks_SiteProfiles_SiteProfileId",
                        column: x => x.SiteProfileId,
                        principalTable: "SiteProfiles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_FitChecks_TradingPartners_TradingPartnerId",
                        column: x => x.TradingPartnerId,
                        principalTable: "TradingPartners",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "FitRequirements",
                columns: table => new
                {
                    FitCheckId = table.Column<int>(type: "INTEGER", nullable: false),
                    FeatureId = table.Column<int>(type: "INTEGER", nullable: false),
                    Importance = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FitRequirements", x => new { x.FitCheckId, x.FeatureId });
                    table.ForeignKey(
                        name: "FK_FitRequirements_CapabilityFeatures_FeatureId",
                        column: x => x.FeatureId,
                        principalTable: "CapabilityFeatures",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_FitRequirements_FitChecks_FitCheckId",
                        column: x => x.FitCheckId,
                        principalTable: "FitChecks",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ComparisonSettings_StandardApplicationId",
                table: "ComparisonSettings",
                column: "StandardApplicationId");

            migrationBuilder.CreateIndex(
                name: "IX_FitChecks_Category",
                table: "FitChecks",
                column: "Category");

            migrationBuilder.CreateIndex(
                name: "IX_FitChecks_ChosenApplicationId",
                table: "FitChecks",
                column: "ChosenApplicationId");

            migrationBuilder.CreateIndex(
                name: "IX_FitChecks_SiteProfileId",
                table: "FitChecks",
                column: "SiteProfileId");

            migrationBuilder.CreateIndex(
                name: "IX_FitChecks_TradingPartnerId",
                table: "FitChecks",
                column: "TradingPartnerId");

            migrationBuilder.CreateIndex(
                name: "IX_FitRequirements_FeatureId",
                table: "FitRequirements",
                column: "FeatureId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ComparisonSettings");

            migrationBuilder.DropTable(
                name: "FitRequirements");

            migrationBuilder.DropTable(
                name: "FitChecks");
        }
    }
}
