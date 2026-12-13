using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Lab04.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Semesters",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    DayCount = table.Column<int>(type: "integer", nullable: false),
                    SkipPleasure = table.Column<int>(type: "integer", nullable: false),
                    PiePleasure = table.Column<int>(type: "integer", nullable: false),
                    Seed = table.Column<int>(type: "integer", nullable: false),
                    QuestionSeed = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Semesters", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Days",
                columns: table => new
                {
                    SemesterId = table.Column<int>(type: "integer", nullable: false),
                    Day = table.Column<int>(type: "integer", nullable: false),
                    TotalPleasure = table.Column<long>(type: "bigint", nullable: false),
                    ExpelledSubject = table.Column<int>(type: "integer", nullable: true),
                    IsExpelled = table.Column<bool>(type: "boolean", nullable: false, computedColumnSql: "\"ExpelledSubject\" IS NOT NULL", stored: true),
                    Attendance = table.Column<bool[]>(type: "boolean[]", nullable: false),
                    Asked = table.Column<bool[]>(type: "boolean[]", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Days", x => new { x.SemesterId, x.Day });
                    table.ForeignKey(
                        name: "FK_Days_Semesters_SemesterId",
                        column: x => x.SemesterId,
                        principalTable: "Semesters",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "TeacherRules",
                columns: table => new
                {
                    SemesterId = table.Column<int>(type: "integer", nullable: false),
                    Subject = table.Column<int>(type: "integer", nullable: false),
                    Rule = table.Column<string>(type: "text", nullable: false),
                    SubjectA = table.Column<int>(type: "integer", nullable: false),
                    SubjectB = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TeacherRules", x => new { x.SemesterId, x.Subject });
                    table.ForeignKey(
                        name: "FK_TeacherRules_Semesters_SemesterId",
                        column: x => x.SemesterId,
                        principalTable: "Semesters",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Days");

            migrationBuilder.DropTable(
                name: "TeacherRules");

            migrationBuilder.DropTable(
                name: "Semesters");
        }
    }
}
