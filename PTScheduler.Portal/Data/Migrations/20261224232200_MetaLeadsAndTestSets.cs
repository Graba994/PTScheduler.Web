using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PTScheduler.Portal.Data.Migrations
{
    /// <inheritdoc />
    public partial class MetaLeadsAndTestSets : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "LeadFormId",
                table: "AdPromotions",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Leads",
                table: "AdPromotions",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "LeadsAt",
                table: "AdPromotions",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SetsJson",
                table: "AdPromotions",
                type: "character varying(4000)",
                maxLength: 4000,
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.AddColumn<bool>(
                name: "TestSets",
                table: "AdCampaigns",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "LeadFormId",
                table: "AdPromotions");

            migrationBuilder.DropColumn(
                name: "Leads",
                table: "AdPromotions");

            migrationBuilder.DropColumn(
                name: "LeadsAt",
                table: "AdPromotions");

            migrationBuilder.DropColumn(
                name: "SetsJson",
                table: "AdPromotions");

            migrationBuilder.DropColumn(
                name: "TestSets",
                table: "AdCampaigns");
        }
    }
}
