using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace PTScheduler.Portal.Data.Migrations
{
    /// <inheritdoc />
    public partial class PricePromotions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "PromotionAppliedAt",
                table: "Tenants",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "PromotionEndedAt",
                table: "Tenants",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PromotionId",
                table: "Tenants",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PromotionKind",
                table: "Tenants",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PromotionMonths",
                table: "Tenants",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "PromotionName",
                table: "Tenants",
                type: "character varying(140)",
                maxLength: 140,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PromotionPercent",
                table: "Tenants",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "PromotionTrialDays",
                table: "Tenants",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "PromotionId",
                table: "LaunchSignups",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PromoCode",
                table: "AdCampaigns",
                type: "text",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "PricePromotions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Name = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    Code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Percent = table.Column<int>(type: "integer", nullable: false),
                    Months = table.Column<int>(type: "integer", nullable: false),
                    TrialDays = table.Column<int>(type: "integer", nullable: false),
                    PlanIds = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    StartsAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    EndsAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    MaxSeats = table.Column<int>(type: "integer", nullable: false),
                    ReserveFromWaitlist = table.Column<bool>(type: "boolean", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    Banner = table.Column<bool>(type: "boolean", nullable: false),
                    BannerText = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    StripeCouponsJson = table.Column<string>(type: "text", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PricePromotions", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Tenants_PromotionId",
                table: "Tenants",
                column: "PromotionId");

            migrationBuilder.CreateIndex(
                name: "IX_LaunchSignups_PromotionId",
                table: "LaunchSignups",
                column: "PromotionId");

            migrationBuilder.CreateIndex(
                name: "IX_PricePromotions_Code",
                table: "PricePromotions",
                column: "Code",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PricePromotions");

            migrationBuilder.DropIndex(
                name: "IX_Tenants_PromotionId",
                table: "Tenants");

            migrationBuilder.DropIndex(
                name: "IX_LaunchSignups_PromotionId",
                table: "LaunchSignups");

            migrationBuilder.DropColumn(
                name: "PromotionAppliedAt",
                table: "Tenants");

            migrationBuilder.DropColumn(
                name: "PromotionEndedAt",
                table: "Tenants");

            migrationBuilder.DropColumn(
                name: "PromotionId",
                table: "Tenants");

            migrationBuilder.DropColumn(
                name: "PromotionKind",
                table: "Tenants");

            migrationBuilder.DropColumn(
                name: "PromotionMonths",
                table: "Tenants");

            migrationBuilder.DropColumn(
                name: "PromotionName",
                table: "Tenants");

            migrationBuilder.DropColumn(
                name: "PromotionPercent",
                table: "Tenants");

            migrationBuilder.DropColumn(
                name: "PromotionTrialDays",
                table: "Tenants");

            migrationBuilder.DropColumn(
                name: "PromotionId",
                table: "LaunchSignups");

            migrationBuilder.DropColumn(
                name: "PromoCode",
                table: "AdCampaigns");
        }
    }
}
