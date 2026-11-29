using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace sloppr.Migrations
{
    /// <inheritdoc />
    public partial class RemoveJsonSnapshots : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ApplicationSettings");

            migrationBuilder.DropColumn(
                name: "ContentJson",
                table: "Recipes");

            migrationBuilder.DropColumn(
                name: "ContentJson",
                table: "CookbookEntryVersions");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ContentJson",
                table: "Recipes",
                type: "TEXT",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "ContentJson",
                table: "CookbookEntryVersions",
                type: "TEXT",
                nullable: false,
                defaultValue: "");

            migrationBuilder.CreateTable(
                name: "ApplicationSettings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false),
                    DefaultRecipeTemplateName = table.Column<string>(type: "TEXT", nullable: true),
                    HasMigratedCookbookToMarkdown = table.Column<bool>(type: "INTEGER", nullable: false),
                    HasMigratedRecipesToFiles = table.Column<bool>(type: "INTEGER", nullable: false),
                    HasSeededRecipeTemplates = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ApplicationSettings", x => x.Id);
                    table.CheckConstraint("CK_Settings_SingleRow", "[Id] = 1");
                });

            migrationBuilder.InsertData(
                table: "ApplicationSettings",
                columns: new[] { "Id", "DefaultRecipeTemplateName", "HasMigratedCookbookToMarkdown", "HasMigratedRecipesToFiles", "HasSeededRecipeTemplates" },
                values: new object[] { 1, null, false, false, false });
        }
    }
}
