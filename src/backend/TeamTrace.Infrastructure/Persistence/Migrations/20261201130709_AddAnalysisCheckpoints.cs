using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TeamTrace.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAnalysisCheckpoints : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "analysis_checkpoint",
                columns: table => new
                {
                    run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    stage = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    number = table.Column<int>(type: "integer", nullable: false),
                    input_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    output = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_analysis_checkpoint", x => new { x.run_id, x.stage, x.number });
                    table.CheckConstraint("analysis_checkpoint_stage", "stage IN ('extract', 'reconcile') AND number > 0");
                    table.ForeignKey(
                        name: "FK_analysis_checkpoint_analysis_run_run_id",
                        column: x => x.run_id,
                        principalTable: "analysis_run",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "analysis_checkpoint");
        }
    }
}
