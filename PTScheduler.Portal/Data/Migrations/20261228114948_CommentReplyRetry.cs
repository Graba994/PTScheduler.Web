using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PTScheduler.Portal.Data.Migrations
{
    /// <inheritdoc />
    public partial class CommentReplyRetry : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ReplyError",
                table: "InstagramComments",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "ReplyNeedsYou",
                table: "InstagramComments",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "ReplyNextAt",
                table: "InstagramComments",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ReplyTries",
                table: "InstagramComments",
                type: "integer",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ReplyError",
                table: "InstagramComments");

            migrationBuilder.DropColumn(
                name: "ReplyNeedsYou",
                table: "InstagramComments");

            migrationBuilder.DropColumn(
                name: "ReplyNextAt",
                table: "InstagramComments");

            migrationBuilder.DropColumn(
                name: "ReplyTries",
                table: "InstagramComments");
        }
    }
}
