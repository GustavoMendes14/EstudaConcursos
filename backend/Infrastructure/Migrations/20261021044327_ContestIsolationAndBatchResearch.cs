using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EstudaConcursos.Api.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ContestIsolationAndBatchResearch : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Topics_UserId_NormalizedName",
                table: "Topics");

            migrationBuilder.DropIndex(
                name: "IX_Topics_UserId_ParentId_NormalizedName",
                table: "Topics");

            migrationBuilder.DropIndex(
                name: "IX_Questions_UserId_Fingerprint",
                table: "Questions");

            migrationBuilder.AddColumn<Guid>(
                name: "ContestId",
                table: "Topics",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ContestId",
                table: "Sessions",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AnswerSourceUrl",
                table: "Questions",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ContestId",
                table: "Questions",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "ResearchAfterAnalysis",
                table: "Notices",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "SourceDomains",
                table: "Notices",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<Guid>(
                name: "ContestId",
                table: "Jobs",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Label",
                table: "Jobs",
                type: "character varying(150)",
                maxLength: 150,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ParentJobId",
                table: "Jobs",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ExamSources",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<string>(type: "text", nullable: false),
                    ContestId = table.Column<Guid>(type: "uuid", nullable: false),
                    TopicId = table.Column<Guid>(type: "uuid", nullable: false),
                    Title = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    Url = table.Column<string>(type: "text", nullable: false),
                    AnswerUrl = table.Column<string>(type: "text", nullable: true),
                    Note = table.Column<string>(type: "text", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExamSources", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ExamSources_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ExamSources_Notices_ContestId",
                        column: x => x.ContestId,
                        principalTable: "Notices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ExamSources_Topics_TopicId",
                        column: x => x.TopicId,
                        principalTable: "Topics",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Topics_ContestId",
                table: "Topics",
                column: "ContestId");

            migrationBuilder.CreateIndex(
                name: "IX_Topics_UserId_ContestId_NormalizedName",
                table: "Topics",
                columns: new[] { "UserId", "ContestId", "NormalizedName" },
                unique: true,
                filter: "\"ParentId\" IS NULL AND \"ContestId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Topics_UserId_NormalizedName",
                table: "Topics",
                columns: new[] { "UserId", "NormalizedName" },
                unique: true,
                filter: "\"ParentId\" IS NULL AND \"ContestId\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Topics_UserId_ParentId_NormalizedName",
                table: "Topics",
                columns: new[] { "UserId", "ParentId", "NormalizedName" },
                unique: true,
                filter: "\"ParentId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Sessions_ContestId",
                table: "Sessions",
                column: "ContestId");

            migrationBuilder.CreateIndex(
                name: "IX_Questions_ContestId",
                table: "Questions",
                column: "ContestId");

            migrationBuilder.CreateIndex(
                name: "IX_Questions_UserId_ContestId_Fingerprint",
                table: "Questions",
                columns: new[] { "UserId", "ContestId", "Fingerprint" },
                unique: true,
                filter: "\"ContestId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Questions_UserId_Fingerprint",
                table: "Questions",
                columns: new[] { "UserId", "Fingerprint" },
                unique: true,
                filter: "\"ContestId\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Jobs_ContestId",
                table: "Jobs",
                column: "ContestId");

            migrationBuilder.CreateIndex(
                name: "IX_Jobs_ParentJobId",
                table: "Jobs",
                column: "ParentJobId");

            migrationBuilder.CreateIndex(
                name: "IX_ExamSources_ContestId",
                table: "ExamSources",
                column: "ContestId");

            migrationBuilder.CreateIndex(
                name: "IX_ExamSources_TopicId",
                table: "ExamSources",
                column: "TopicId");

            migrationBuilder.CreateIndex(
                name: "IX_ExamSources_UserId_TopicId_Url",
                table: "ExamSources",
                columns: new[] { "UserId", "TopicId", "Url" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Jobs_Jobs_ParentJobId",
                table: "Jobs",
                column: "ParentJobId",
                principalTable: "Jobs",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Jobs_Notices_ContestId",
                table: "Jobs",
                column: "ContestId",
                principalTable: "Notices",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Questions_Notices_ContestId",
                table: "Questions",
                column: "ContestId",
                principalTable: "Notices",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Sessions_Notices_ContestId",
                table: "Sessions",
                column: "ContestId",
                principalTable: "Notices",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Topics_Notices_ContestId",
                table: "Topics",
                column: "ContestId",
                principalTable: "Notices",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            // Copia o acervo ligado a cada edital, incluindo os pais. IDs antigos e snapshots permanecem intactos.
            migrationBuilder.Sql("""
                CREATE TEMP TABLE contest_topic_map ON COMMIT DROP AS
                WITH RECURSIVE linked("ContestId", "OldId") AS (
                    SELECT nt."ExamNoticeId", nt."TopicId" FROM "NoticeTopic" nt
                    UNION
                    SELECT l."ContestId", t."ParentId" FROM linked l JOIN "Topics" t ON t."Id" = l."OldId"
                    WHERE t."ParentId" IS NOT NULL
                )
                SELECT l."ContestId", l."OldId", md5('contest-topic:' || l."OldId"::text || ':' || l."ContestId"::text)::uuid AS "NewId"
                FROM linked l JOIN "Topics" t ON t."Id" = l."OldId" JOIN "Notices" n ON n."Id" = l."ContestId"
                WHERE t."ContestId" IS NULL AND t."UserId" = n."UserId";

                INSERT INTO "Topics" ("Id", "UserId", "ContestId", "Name", "NormalizedName", "ParentId", "CreatedAt")
                SELECT m."NewId", t."UserId", m."ContestId", t."Name", t."NormalizedName", p."NewId", t."CreatedAt"
                FROM contest_topic_map m JOIN "Topics" t ON t."Id" = m."OldId"
                LEFT JOIN contest_topic_map p ON p."OldId" = t."ParentId" AND p."ContestId" = m."ContestId";

                CREATE TEMP TABLE contest_question_map ON COMMIT DROP AS
                SELECT DISTINCT q."Id" AS "OldId", m."ContestId",
                    md5('contest-question:' || q."Id"::text || ':' || m."ContestId"::text)::uuid AS "NewId"
                FROM "Questions" q JOIN "QuestionTopic" qt ON qt."QuestionId" = q."Id"
                JOIN contest_topic_map m ON m."OldId" = qt."TopicId"
                JOIN "Notices" n ON n."Id" = m."ContestId" WHERE q."ContestId" IS NULL AND q."UserId" = n."UserId";

                INSERT INTO "Questions" ("Id", "UserId", "ContestId", "Statement", "Origin", "Board", "Exam", "Role", "Year",
                    "SourceUrl", "SourceReference", "Fingerprint", "CorrectAlternativeId", "Available", "Version", "Model", "Rationale", "CreatedAt")
                SELECT m."NewId", q."UserId", m."ContestId", q."Statement", q."Origin", q."Board", q."Exam", q."Role", q."Year",
                    q."SourceUrl", q."SourceReference", q."Fingerprint",
                    md5('contest-option:' || q."CorrectAlternativeId"::text || ':' || m."ContestId"::text)::uuid,
                    q."Available", q."Version", q."Model", q."Rationale", q."CreatedAt"
                FROM contest_question_map m JOIN "Questions" q ON q."Id" = m."OldId";

                INSERT INTO "Alternative" ("Id", "QuestionId", "Position", "Text")
                SELECT md5('contest-option:' || a."Id"::text || ':' || m."ContestId"::text)::uuid, m."NewId", a."Position", a."Text"
                FROM contest_question_map m JOIN "Alternative" a ON a."QuestionId" = m."OldId";

                INSERT INTO "QuestionTopic" ("QuestionId", "TopicId")
                SELECT qm."NewId", tm."NewId" FROM "QuestionTopic" qt
                JOIN contest_question_map qm ON qm."OldId" = qt."QuestionId"
                JOIN contest_topic_map tm ON tm."OldId" = qt."TopicId" AND tm."ContestId" = qm."ContestId";

                UPDATE "NoticeTopic" nt SET "TopicId" = m."NewId" FROM contest_topic_map m
                WHERE nt."ExamNoticeId" = m."ContestId" AND nt."TopicId" = m."OldId";
                UPDATE "Jobs" j SET "ContestId" = n."Id" FROM "Notices" n
                WHERE j."Kind" = 0 AND j."UserId" = n."UserId" AND (j."Payload" #>> '{}') = n."Id"::text;
                UPDATE "Notices" SET "ResearchAfterAnalysis" = true;
                UPDATE "Notices" SET "SourceDomains" = 'vunesp.com.br' WHERE "Board" ILIKE '%VUNESP%' AND "SourceDomains" = '';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder) =>
            throw new NotSupportedException("A separação por concurso preserva o acervo anterior e cria cópias próprias. Para reverter, restaure o backup validado; remover as colunas misturaria dados de concursos diferentes.");
    }
}