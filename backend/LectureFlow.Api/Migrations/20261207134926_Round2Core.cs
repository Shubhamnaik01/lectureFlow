using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LectureFlow.Api.Migrations
{
    /// <inheritdoc />
    public partial class Round2Core : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "MustChangePassword",
                table: "AspNetUsers",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "NormalizedName",
                table: "Batches",
                type: "text",
                nullable: true,
                computedColumnSql: "lower(btrim(\"Name\"))",
                stored: true);

            migrationBuilder.Sql("""
                CREATE EXTENSION IF NOT EXISTS btree_gist;
                ALTER TABLE "Lectures" ADD CONSTRAINT "EX_Lectures_Professor"
                EXCLUDE USING gist ("ProfessorId" WITH =, "DayOfWeek" WITH =,
                    numrange(extract(epoch from "StartTime"), extract(epoch from "EndTime"), '[)') WITH &&)
                WHERE ("Status" = 0);
                ALTER TABLE "Lectures" ADD CONSTRAINT "EX_Lectures_Batch"
                EXCLUDE USING gist ("BatchId" WITH =, "DayOfWeek" WITH =,
                    numrange(extract(epoch from "StartTime"), extract(epoch from "EndTime"), '[)') WITH &&)
                WHERE ("Status" = 0);
                """);
            migrationBuilder.CreateIndex(
                name: "IX_Batches_NormalizedName",
                table: "Batches",
                column: "NormalizedName",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""ALTER TABLE "Lectures" DROP CONSTRAINT "EX_Lectures_Professor"; ALTER TABLE "Lectures" DROP CONSTRAINT "EX_Lectures_Batch";""");
            migrationBuilder.DropIndex(
                name: "IX_Batches_NormalizedName",
                table: "Batches");

            migrationBuilder.DropColumn(
                name: "NormalizedName",
                table: "Batches");

            migrationBuilder.DropColumn(
                name: "MustChangePassword",
                table: "AspNetUsers");
        }
    }
}
