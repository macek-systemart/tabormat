using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tabormat.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ApplicationMessagesAndConsents : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "RegistrationConfirmedAt",
                table: "Users",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RegistrationNotice",
                table: "Users",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "RegistrationNoticeVersion",
                table: "Users",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "RegistrationOrganizerId",
                table: "Users",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "RegistrationPolicyVersion",
                table: "Users",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RegistrationNotice",
                table: "OrganizerPrivacyPolicies",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "RegistrationNoticeVersion",
                table: "OrganizerPrivacyPolicies",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "PendingRegistrationEmail",
                table: "ExternalSignInRequests",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ConsentSettings",
                table: "Camps",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "TermsVersion",
                table: "Camps",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<string>(
                name: "Evidence",
                table: "ApplicationConsents",
                type: "jsonb",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ApplicationConversations",
                columns: table => new
                {
                    ApplicationId = table.Column<Guid>(type: "uuid", nullable: false),
                    Status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    LastSequence = table.Column<int>(type: "integer", nullable: false),
                    LastMessageAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ParentNotifiedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    OrganizerNotifiedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ApplicationConversations", x => x.ApplicationId);
                    table.ForeignKey(
                        name: "FK_ApplicationConversations_Applications_ApplicationId",
                        column: x => x.ApplicationId,
                        principalTable: "Applications",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "OrganizerConsentRevisions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OrganizerId = table.Column<Guid>(type: "uuid", nullable: false),
                    TemplateId = table.Column<Guid>(type: "uuid", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    Name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    Text = table.Column<string>(type: "character varying(10000)", maxLength: 10000, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrganizerConsentRevisions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OrganizerConsentRevisions_Organizers_OrganizerId",
                        column: x => x.OrganizerId,
                        principalTable: "Organizers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ConversationDrafts",
                columns: table => new
                {
                    ApplicationId = table.Column<Guid>(type: "uuid", nullable: false),
                    OwnerId = table.Column<Guid>(type: "uuid", nullable: false),
                    Version = table.Column<Guid>(type: "uuid", nullable: false),
                    LastSequence = table.Column<int>(type: "integer", nullable: false),
                    Body = table.Column<string>(type: "character varying(10000)", maxLength: 10000, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ConversationDrafts", x => x.ApplicationId);
                    table.ForeignKey(
                        name: "FK_ConversationDrafts_ApplicationConversations_ApplicationId",
                        column: x => x.ApplicationId,
                        principalTable: "ApplicationConversations",
                        principalColumn: "ApplicationId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ConversationMessages",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ApplicationId = table.Column<Guid>(type: "uuid", nullable: false),
                    Sequence = table.Column<int>(type: "integer", nullable: false),
                    AuthorId = table.Column<Guid>(type: "uuid", nullable: false),
                    FromOrganizer = table.Column<bool>(type: "boolean", nullable: false),
                    ClientMessageId = table.Column<Guid>(type: "uuid", nullable: false),
                    RequestHash = table.Column<byte[]>(type: "bytea", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Body = table.Column<string>(type: "character varying(10000)", maxLength: 10000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ConversationMessages", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ConversationMessages_ApplicationConversations_ApplicationId",
                        column: x => x.ApplicationId,
                        principalTable: "ApplicationConversations",
                        principalColumn: "ApplicationId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ConversationReaders",
                columns: table => new
                {
                    ApplicationId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    LastReadSequence = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ConversationReaders", x => new { x.ApplicationId, x.UserId });
                    table.ForeignKey(
                        name: "FK_ConversationReaders_ApplicationConversations_ApplicationId",
                        column: x => x.ApplicationId,
                        principalTable: "ApplicationConversations",
                        principalColumn: "ApplicationId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ConversationAttachments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    MessageId = table.Column<Guid>(type: "uuid", nullable: false),
                    FileName = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    StoragePath = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    ContentType = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Size = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ConversationAttachments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ConversationAttachments_ConversationMessages_MessageId",
                        column: x => x.MessageId,
                        principalTable: "ConversationMessages",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ApplicationConversations_LastMessageAt_ApplicationId",
                table: "ApplicationConversations",
                columns: new[] { "LastMessageAt", "ApplicationId" });

            migrationBuilder.CreateIndex(
                name: "IX_ApplicationConversations_Status_LastMessageAt_ApplicationId",
                table: "ApplicationConversations",
                columns: new[] { "Status", "LastMessageAt", "ApplicationId" });

            migrationBuilder.CreateIndex(
                name: "IX_ConversationAttachments_MessageId",
                table: "ConversationAttachments",
                column: "MessageId");

            migrationBuilder.CreateIndex(
                name: "IX_ConversationMessages_ApplicationId_AuthorId_ClientMessageId",
                table: "ConversationMessages",
                columns: new[] { "ApplicationId", "AuthorId", "ClientMessageId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ConversationMessages_ApplicationId_Sequence",
                table: "ConversationMessages",
                columns: new[] { "ApplicationId", "Sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OrganizerConsentRevisions_OrganizerId_TemplateId_Version",
                table: "OrganizerConsentRevisions",
                columns: new[] { "OrganizerId", "TemplateId", "Version" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ConversationAttachments");

            migrationBuilder.DropTable(
                name: "ConversationDrafts");

            migrationBuilder.DropTable(
                name: "ConversationReaders");

            migrationBuilder.DropTable(
                name: "OrganizerConsentRevisions");

            migrationBuilder.DropTable(
                name: "ConversationMessages");

            migrationBuilder.DropTable(
                name: "ApplicationConversations");

            migrationBuilder.DropColumn(
                name: "RegistrationConfirmedAt",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "RegistrationNotice",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "RegistrationNoticeVersion",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "RegistrationOrganizerId",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "RegistrationPolicyVersion",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "RegistrationNotice",
                table: "OrganizerPrivacyPolicies");

            migrationBuilder.DropColumn(
                name: "RegistrationNoticeVersion",
                table: "OrganizerPrivacyPolicies");

            migrationBuilder.DropColumn(
                name: "PendingRegistrationEmail",
                table: "ExternalSignInRequests");

            migrationBuilder.DropColumn(
                name: "ConsentSettings",
                table: "Camps");

            migrationBuilder.DropColumn(
                name: "TermsVersion",
                table: "Camps");

            migrationBuilder.DropColumn(
                name: "Evidence",
                table: "ApplicationConsents");
        }
    }
}
