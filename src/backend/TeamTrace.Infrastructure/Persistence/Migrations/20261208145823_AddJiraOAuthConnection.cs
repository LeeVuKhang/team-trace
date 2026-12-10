using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TeamTrace.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddJiraOAuthConnection : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "jira_cloud_id",
                table: "integration_connection",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "jira_oauth_grant",
                table: "integration_connection",
                type: "text",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "jira_cloud_id",
                table: "integration_connection");

            migrationBuilder.DropColumn(
                name: "jira_oauth_grant",
                table: "integration_connection");
        }
    }
}
