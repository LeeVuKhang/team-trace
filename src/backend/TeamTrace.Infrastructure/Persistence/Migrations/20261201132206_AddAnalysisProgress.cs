using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TeamTrace.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAnalysisProgress : Migration
    {
        private static readonly string[] CheckpointLookupColumns = ["stage", "input_hash"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "total_chunks",
                table: "analysis_run",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_analysis_checkpoint_stage_input_hash",
                table: "analysis_checkpoint",
                columns: CheckpointLookupColumns);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_analysis_checkpoint_stage_input_hash",
                table: "analysis_checkpoint");

            migrationBuilder.DropColumn(
                name: "total_chunks",
                table: "analysis_run");
        }
    }
}
