using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PTScheduler.Portal.Data.Migrations
{
    /// <inheritdoc />
    public partial class WarmAudiences : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "VideoId",
                table: "AdPromotions",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "Warm",
                table: "AdCampaigns",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "VideoId",
                table: "AdPromotions");

            migrationBuilder.DropColumn(
                name: "Warm",
                table: "AdCampaigns");
        }
    }
}
