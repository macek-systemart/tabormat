using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Tabormat.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class Initial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterDatabase()
                .Annotation("Npgsql:PostgresExtension:unaccent", ",,");

            migrationBuilder.CreateTable(
                name: "EmailOutboxAttachmentSets",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Payload = table.Column<string>(type: "text", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EmailOutboxAttachmentSets", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "EmailTemplates",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Code = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Subject = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Body = table.Column<string>(type: "character varying(10000)", maxLength: 10000, nullable: false),
                    TextBody = table.Column<string>(type: "character varying(10000)", maxLength: 10000, nullable: false),
                    AvailableVariables = table.Column<string[]>(type: "text[]", nullable: false),
                    IsSystem = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EmailTemplates", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "HealthInsuranceCompanies",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HealthInsuranceCompanies", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "InvoiceNumberCounters",
                columns: table => new
                {
                    SeriesKey = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    LastValue = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InvoiceNumberCounters", x => x.SeriesKey);
                });

            migrationBuilder.CreateTable(
                name: "LegalTextDetails",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    HostingProviderName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    EmailServiceProviderName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LegalTextDetails", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "LoginAccountThrottles",
                columns: table => new
                {
                    AccountKey = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    FailureCount = table.Column<int>(type: "integer", nullable: false),
                    WindowStart = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LoginAccountThrottles", x => x.AccountKey);
                });

            migrationBuilder.CreateTable(
                name: "LoginResetGrants",
                columns: table => new
                {
                    AccountKey = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ClientNetwork = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ExpiresAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LoginResetGrants", x => new { x.AccountKey, x.ClientNetwork });
                });

            migrationBuilder.CreateTable(
                name: "LoginThrottles",
                columns: table => new
                {
                    AccountKey = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ClientNetwork = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    FailureCount = table.Column<int>(type: "integer", nullable: false),
                    WindowStart = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    LockedUntil = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LoginThrottles", x => new { x.AccountKey, x.ClientNetwork });
                });

            migrationBuilder.CreateTable(
                name: "OAuthClients",
                columns: table => new
                {
                    ClientId = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    Source = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    ClientUri = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    RedirectUris = table.Column<string[]>(type: "text[]", nullable: false),
                    MetadataFetchedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    LastUsedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OAuthClients", x => x.ClientId);
                });

            migrationBuilder.CreateTable(
                name: "PasswordResetRequests",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Email = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    RequestedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    AttemptCount = table.Column<int>(type: "integer", nullable: false),
                    NextAttemptAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ProcessedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PasswordResetRequests", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Users",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Email = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    PasswordHash = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    SecurityStamp = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    Role = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    EmailVerifiedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    DeletedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Users", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "EmailOutboxMessages",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    MessageId = table.Column<Guid>(type: "uuid", nullable: false),
                    Priority = table.Column<int>(type: "integer", nullable: false),
                    Payload = table.Column<string>(type: "text", nullable: false),
                    AttachmentSetId = table.Column<Guid>(type: "uuid", nullable: true),
                    OrganizerId = table.Column<Guid>(type: "uuid", nullable: true),
                    AttemptCount = table.Column<int>(type: "integer", nullable: false),
                    NextAttemptAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    LastError = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    DeadAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    AwaitsMailSetup = table.Column<bool>(type: "boolean", nullable: false),
                    LeaseUntil = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    LeaseToken = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EmailOutboxMessages", x => x.Id);
                    table.ForeignKey(
                        name: "FK_EmailOutboxMessages_EmailOutboxAttachmentSets_AttachmentSet~",
                        column: x => x.AttachmentSetId,
                        principalTable: "EmailOutboxAttachmentSets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "EmailVerificationCodes",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    CodeHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ExpiresAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Attempts = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                    UsedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    RevokedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EmailVerificationCodes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_EmailVerificationCodes_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "McpAuditEntries",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    GrantId = table.Column<Guid>(type: "uuid", nullable: true),
                    ClientName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Tool = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    TargetType = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    TargetId = table.Column<Guid>(type: "uuid", nullable: true),
                    Outcome = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    StatusCode = table.Column<int>(type: "integer", nullable: true),
                    Reason = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    Affected = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_McpAuditEntries", x => x.Id);
                    table.ForeignKey(
                        name: "FK_McpAuditEntries_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "McpGrants",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    ClientId = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    ClientName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    ClientSource = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    ClientIdHost = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    VerifiedVendor = table.Column<bool>(type: "boolean", nullable: false),
                    ReturnHost = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    Scopes = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Role = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    SecurityStamp = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    LastUsedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    RevokedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    RevokedReason = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_McpGrants", x => x.Id);
                    table.ForeignKey(
                        name: "FK_McpGrants_OAuthClients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "OAuthClients",
                        principalColumn: "ClientId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_McpGrants_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "McpProposals",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    GrantId = table.Column<Guid>(type: "uuid", nullable: true),
                    ClientName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Kind = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    TargetType = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    TargetId = table.Column<Guid>(type: "uuid", nullable: true),
                    Payload = table.Column<string>(type: "character varying(100000)", maxLength: 100000, nullable: false),
                    TargetFingerprint = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Status = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    DecidedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    NotifiedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_McpProposals", x => x.Id);
                    table.ForeignKey(
                        name: "FK_McpProposals_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "OAuthAuthorizationRequests",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    IdHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ClientId = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    RedirectUri = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: false),
                    State = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    CodeChallenge = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    Scopes = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ExpiresAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: true),
                    ConsumedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OAuthAuthorizationRequests", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OAuthAuthorizationRequests_OAuthClients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "OAuthClients",
                        principalColumn: "ClientId",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_OAuthAuthorizationRequests_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Organizers",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    OrganizationName = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    ShortName = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    Website = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    ContactEmail = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    ContactPhone = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    LogoPath = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    BrandColor = table.Column<string>(type: "character varying(7)", maxLength: 7, nullable: true),
                    IsVatPayer = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    InvoiceNumberTemplate = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false, defaultValue: "{RRRR}{NNNN}"),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Organizers", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Organizers_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "PasswordResetTokens",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Token = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    ExpiresAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UsedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PasswordResetTokens", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PasswordResetTokens_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "RefreshTokens",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    TokenHash = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    ExpiresAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    RevokedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    FamilyId = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    SessionExpiresAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RefreshTokens", x => x.Id);
                    table.ForeignKey(
                        name: "FK_RefreshTokens_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "McpDocumentLinks",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TokenHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    GrantId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    TargetId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ExpiresAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Opens = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_McpDocumentLinks", x => x.Id);
                    table.ForeignKey(
                        name: "FK_McpDocumentLinks_McpGrants_GrantId",
                        column: x => x.GrantId,
                        principalTable: "McpGrants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "McpTokens",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    GrantId = table.Column<Guid>(type: "uuid", nullable: false),
                    Type = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    TokenHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ExpiresAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ConsumedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    RedirectUri = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: true),
                    CodeChallenge = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_McpTokens", x => x.Id);
                    table.ForeignKey(
                        name: "FK_McpTokens_McpGrants_GrantId",
                        column: x => x.GrantId,
                        principalTable: "McpGrants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Camps",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OrganizerId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    EventType = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false, defaultValue: "Camp"),
                    StartDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    EndDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Capacity = table.Column<int>(type: "integer", nullable: false),
                    Price = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    Currency = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false, defaultValue: "CZK"),
                    Description = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    WebsiteUrl = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    Location = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    MinAge = table.Column<int>(type: "integer", nullable: true),
                    MaxAge = table.Column<int>(type: "integer", nullable: true),
                    IsRegistrationOpen = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    ShowCapacity = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    AllowWaitlist = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    WaitlistOfferDays = table.Column<int>(type: "integer", nullable: false, defaultValue: 3),
                    RegistrationOpenFrom = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    RegistrationOpenTo = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    RequireBirthNumber = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    TermsEnabled = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    TermsText = table.Column<string>(type: "character varying(10000)", maxLength: 10000, nullable: true),
                    SendDocumentReceivedEmail = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    ParentInfoHtml = table.Column<string>(type: "character varying(50000)", maxLength: 50000, nullable: true),
                    ParentEditDeadline = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    PhotoPath = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    InvoiceSeriesEnabled = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    InvoiceNumberTemplate = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    InvoiceEventCode = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Camps", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Camps_Organizers_OrganizerId",
                        column: x => x.OrganizerId,
                        principalTable: "Organizers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "InboundMessages",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OrganizerId = table.Column<Guid>(type: "uuid", nullable: false),
                    Source = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Size = table.Column<long>(type: "bigint", nullable: false),
                    RawPath = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    ReceivedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Attempts = table.Column<int>(type: "integer", nullable: false),
                    LastAttemptAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    LastError = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    ProcessedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InboundMessages", x => x.Id);
                    table.ForeignKey(
                        name: "FK_InboundMessages_Organizers_OrganizerId",
                        column: x => x.OrganizerId,
                        principalTable: "Organizers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "OrganizerBillingInfos",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OrganizerId = table.Column<Guid>(type: "uuid", nullable: false),
                    BillingName = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    ICO = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    DIC = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    Street = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    City = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    PostalCode = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Country = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false, defaultValue: "CZ"),
                    BankAccount = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    BankAccountIBAN = table.Column<string>(type: "character varying(34)", maxLength: 34, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrganizerBillingInfos", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OrganizerBillingInfos_Organizers_OrganizerId",
                        column: x => x.OrganizerId,
                        principalTable: "Organizers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "OrganizerMailboxes",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OrganizerId = table.Column<Guid>(type: "uuid", nullable: false),
                    Protocol = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    Host = table.Column<string>(type: "character varying(253)", maxLength: 253, nullable: false),
                    Port = table.Column<int>(type: "integer", nullable: false),
                    Security = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Username = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    PasswordCipher = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: true),
                    Folder = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Enabled = table.Column<bool>(type: "boolean", nullable: false),
                    EnabledAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    VerifiedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    BaselineAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    UidValidity = table.Column<long>(type: "bigint", nullable: true),
                    LastUid = table.Column<long>(type: "bigint", nullable: true),
                    UidValidityResetAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    LastPolledAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    LastSuccessAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    LastErrorCategory = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    ConsecutiveFailures = table.Column<int>(type: "integer", nullable: false),
                    DisabledReason = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    NextPollAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    LeaseUntil = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    SkippedTooLargeCount = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrganizerMailboxes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OrganizerMailboxes_Organizers_OrganizerId",
                        column: x => x.OrganizerId,
                        principalTable: "Organizers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "OrganizerMailSettings",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OrganizerId = table.Column<Guid>(type: "uuid", nullable: false),
                    Host = table.Column<string>(type: "character varying(253)", maxLength: 253, nullable: true),
                    Port = table.Column<int>(type: "integer", nullable: true),
                    Security = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Username = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    PasswordCipher = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: true),
                    OwnFromEmail = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: true),
                    OwnFromName = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    ReplyMode = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    VerifiedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    LastFailureAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    LastFailureCategory = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    NotifyOnNewMail = table.Column<bool>(type: "boolean", nullable: false),
                    LastNewMailNotifiedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ChangeNotification = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false, defaultValue: "Digest"),
                    SignatureHtml = table.Column<string>(type: "character varying(20000)", maxLength: 20000, nullable: true),
                    IncludeEventBlock = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrganizerMailSettings", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OrganizerMailSettings_Organizers_OrganizerId",
                        column: x => x.OrganizerId,
                        principalTable: "Organizers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "OrganizerPrivacyPolicies",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OrganizerId = table.Column<Guid>(type: "uuid", nullable: false),
                    Content = table.Column<string>(type: "character varying(50000)", maxLength: 50000, nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false, defaultValue: 1),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrganizerPrivacyPolicies", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OrganizerPrivacyPolicies_Organizers_OrganizerId",
                        column: x => x.OrganizerId,
                        principalTable: "Organizers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "OrganizerPrivacyPolicyRevisions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OrganizerId = table.Column<Guid>(type: "uuid", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    Content = table.Column<string>(type: "character varying(50000)", maxLength: 50000, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrganizerPrivacyPolicyRevisions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OrganizerPrivacyPolicyRevisions_Organizers_OrganizerId",
                        column: x => x.OrganizerId,
                        principalTable: "Organizers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "OrganizerReplySnippets",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OrganizerId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Body = table.Column<string>(type: "character varying(10000)", maxLength: 10000, nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    AiClientName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrganizerReplySnippets", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OrganizerReplySnippets_Organizers_OrganizerId",
                        column: x => x.OrganizerId,
                        principalTable: "Organizers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Applications",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CampId = table.Column<Guid>(type: "uuid", nullable: false),
                    ParentId = table.Column<Guid>(type: "uuid", nullable: false),
                    Status = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false, defaultValue: "New"),
                    SubmittedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    RejectedFromWaitlist = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    RejectionReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CompletionMessage = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    CompletionRequestedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ResubmittedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Applications", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Applications_Camps_CampId",
                        column: x => x.CampId,
                        principalTable: "Camps",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_Applications_Users_ParentId",
                        column: x => x.ParentId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "CampEmailTemplates",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CampId = table.Column<Guid>(type: "uuid", nullable: false),
                    EmailTemplateId = table.Column<Guid>(type: "uuid", nullable: false),
                    Subject = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Body = table.Column<string>(type: "character varying(10000)", maxLength: 10000, nullable: false),
                    IsHtmlMode = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CampEmailTemplates", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CampEmailTemplates_Camps_CampId",
                        column: x => x.CampId,
                        principalTable: "Camps",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_CampEmailTemplates_EmailTemplates_EmailTemplateId",
                        column: x => x.EmailTemplateId,
                        principalTable: "EmailTemplates",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "CampRequiredDocuments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CampId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    DocumentType = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false, defaultValue: "Jine"),
                    SubmissionRequired = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    AllowedFileTypes = table.Column<string[]>(type: "text[]", nullable: false),
                    ValidityMonths = table.Column<int>(type: "integer", nullable: true),
                    RequiresOriginal = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    RequiresIssueDate = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CampRequiredDocuments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CampRequiredDocuments_Camps_CampId",
                        column: x => x.CampId,
                        principalTable: "Camps",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "CampTransportOptions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CampId = table.Column<Guid>(type: "uuid", nullable: false),
                    Direction = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Place = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Time = table.Column<TimeOnly>(type: "time without time zone", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CampTransportOptions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CampTransportOptions_Camps_CampId",
                        column: x => x.CampId,
                        principalTable: "Camps",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "CustomFields",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CampId = table.Column<Guid>(type: "uuid", nullable: false),
                    FieldType = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    Label = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    IsRequired = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    IsSensitive = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    EditableAfterSubmit = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                    ValidationMinLength = table.Column<int>(type: "integer", nullable: true),
                    ValidationMaxLength = table.Column<int>(type: "integer", nullable: true),
                    ValidationRegex = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    ValidationMinValue = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    ValidationMaxValue = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    ValidationMinDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ValidationMaxDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ValidationMaxSelectCount = table.Column<int>(type: "integer", nullable: true),
                    ValidationAllowedFileTypes = table.Column<string[]>(type: "text[]", nullable: true),
                    ValidationMaxFileSizeMB = table.Column<int>(type: "integer", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CustomFields", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CustomFields_Camps_CampId",
                        column: x => x.CampId,
                        principalTable: "Camps",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "EmailSendLogs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CampId = table.Column<Guid>(type: "uuid", nullable: false),
                    SentByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    EmailTemplateId = table.Column<Guid>(type: "uuid", nullable: true),
                    Subject = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Body = table.Column<string>(type: "character varying(5000)", maxLength: 5000, nullable: false),
                    FiltersJson = table.Column<string>(type: "text", nullable: true),
                    ApplicationIdsJson = table.Column<string>(type: "text", nullable: true),
                    RecipientCount = table.Column<int>(type: "integer", nullable: false),
                    SentAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EmailSendLogs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_EmailSendLogs_Camps_CampId",
                        column: x => x.CampId,
                        principalTable: "Camps",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_EmailSendLogs_EmailTemplates_EmailTemplateId",
                        column: x => x.EmailTemplateId,
                        principalTable: "EmailTemplates",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_EmailSendLogs_Users_SentByUserId",
                        column: x => x.SentByUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "OrganizerMailboxSeenUids",
                columns: table => new
                {
                    MailboxId = table.Column<Guid>(type: "uuid", nullable: false),
                    Uidl = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    SeenAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    MissingSince = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrganizerMailboxSeenUids", x => new { x.MailboxId, x.Uidl });
                    table.ForeignKey(
                        name: "FK_OrganizerMailboxSeenUids_OrganizerMailboxes_MailboxId",
                        column: x => x.MailboxId,
                        principalTable: "OrganizerMailboxes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ApplicationChangeLogs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ApplicationId = table.Column<Guid>(type: "uuid", nullable: false),
                    ChangedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ActorUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    Actor = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    FieldKey = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    FieldLabel = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    OldValue = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    NewValue = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    ValuesHidden = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    ChangeRequestId = table.Column<Guid>(type: "uuid", nullable: true),
                    NotifiedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ApplicationChangeLogs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ApplicationChangeLogs_Applications_ApplicationId",
                        column: x => x.ApplicationId,
                        principalTable: "Applications",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ApplicationChangeRequests",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ApplicationId = table.Column<Guid>(type: "uuid", nullable: false),
                    RequestedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    FirstName = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    LastName = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    DateOfBirth = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    BirthNumber = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    BirthNumberRequested = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    HealthInsuranceCompanyId = table.Column<Guid>(type: "uuid", nullable: true),
                    HealthInsuranceCompanyOther = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    HealthInsuranceRequested = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    DecidedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    DecidedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    DecisionNote = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ApplicationChangeRequests", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ApplicationChangeRequests_Applications_ApplicationId",
                        column: x => x.ApplicationId,
                        principalTable: "Applications",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ApplicationConsents",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ApplicationId = table.Column<Guid>(type: "uuid", nullable: false),
                    DataProcessingConsent = table.Column<bool>(type: "boolean", nullable: false),
                    CampTermsConsent = table.Column<bool>(type: "boolean", nullable: false),
                    ParentNote = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    DataProcessingConsentAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CampTermsConsentAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CampTermsSnapshot = table.Column<string>(type: "character varying(10000)", maxLength: 10000, nullable: true),
                    OrganizerPrivacyPolicyConsent = table.Column<bool>(type: "boolean", nullable: false),
                    OrganizerPrivacyPolicyConsentAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    OrganizerPrivacyPolicyVersion = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ApplicationConsents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ApplicationConsents_Applications_ApplicationId",
                        column: x => x.ApplicationId,
                        principalTable: "Applications",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ApplicationEmailLogs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ApplicationId = table.Column<Guid>(type: "uuid", nullable: false),
                    Subject = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    BodyPreview = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    EmailType = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    SentAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    SentByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    TemplateCode = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    EmailMessageId = table.Column<Guid>(type: "uuid", nullable: true),
                    DeliveryStatus = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false, defaultValue: "Unknown"),
                    ProviderMessageId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ApplicationEmailLogs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ApplicationEmailLogs_Applications_ApplicationId",
                        column: x => x.ApplicationId,
                        principalTable: "Applications",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ApplicationEmailLogs_Users_SentByUserId",
                        column: x => x.SentByUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "ChildInfos",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ApplicationId = table.Column<Guid>(type: "uuid", nullable: false),
                    FirstName = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    LastName = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    DateOfBirth = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Gender = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    Nationality = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: false, defaultValue: "CZ"),
                    BirthNumber = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    HealthInsuranceCompanyId = table.Column<Guid>(type: "uuid", nullable: true),
                    HealthInsuranceCompanyOther = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    HealthRestrictions = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChildInfos", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ChildInfos_Applications_ApplicationId",
                        column: x => x.ApplicationId,
                        principalTable: "Applications",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "InboundEmails",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OrganizerId = table.Column<Guid>(type: "uuid", nullable: false),
                    CampId = table.Column<Guid>(type: "uuid", nullable: true),
                    ApplicationId = table.Column<Guid>(type: "uuid", nullable: true),
                    AssignmentSource = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Source = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    InboundMessageId = table.Column<Guid>(type: "uuid", nullable: false),
                    MessageIdHeader = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    InReplyTo = table.Column<string>(type: "text", nullable: true),
                    References = table.Column<string>(type: "text", nullable: false),
                    FromAddress = table.Column<string>(type: "character varying(320)", maxLength: 320, nullable: false),
                    FromName = table.Column<string>(type: "text", nullable: false),
                    To = table.Column<string>(type: "text", nullable: false),
                    Cc = table.Column<string>(type: "text", nullable: false),
                    ReplyTo = table.Column<string>(type: "text", nullable: true),
                    Subject = table.Column<string>(type: "text", nullable: false),
                    Preview = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    TextBody = table.Column<string>(type: "text", nullable: false),
                    HtmlBody = table.Column<string>(type: "text", nullable: false),
                    SentDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ReceivedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ReadAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ArchivedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    IsSpam = table.Column<bool>(type: "boolean", nullable: false),
                    IsAutomatic = table.Column<bool>(type: "boolean", nullable: false),
                    RawPath = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    Size = table.Column<long>(type: "bigint", nullable: false),
                    RawSha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    SenderVerification = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    SenderVerificationDetail = table.Column<string>(type: "jsonb", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InboundEmails", x => x.Id);
                    table.ForeignKey(
                        name: "FK_InboundEmails_Applications_ApplicationId",
                        column: x => x.ApplicationId,
                        principalTable: "Applications",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_InboundEmails_Camps_CampId",
                        column: x => x.CampId,
                        principalTable: "Camps",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_InboundEmails_InboundMessages_InboundMessageId",
                        column: x => x.InboundMessageId,
                        principalTable: "InboundMessages",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_InboundEmails_Organizers_OrganizerId",
                        column: x => x.OrganizerId,
                        principalTable: "Organizers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Invoices",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ApplicationId = table.Column<Guid>(type: "uuid", nullable: false),
                    OrganizerId = table.Column<Guid>(type: "uuid", nullable: false),
                    InvoiceNumber = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    PaidAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false, defaultValue: 0m),
                    Currency = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false, defaultValue: "CZK"),
                    DueDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    VariableSymbol = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    Status = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false, defaultValue: "Draft"),
                    IsGenerated = table.Column<bool>(type: "boolean", nullable: false),
                    FilePath = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    IssuedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    SentAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    PaidAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CancelledAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CancelReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    ReminderCount = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                    LastReminderSentAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    SupplierName = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    SupplierICO = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    SupplierDIC = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    SupplierStreet = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    SupplierCity = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    SupplierPostalCode = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    SupplierCountry = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true),
                    SupplierBankAccount = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    SupplierBankAccountIBAN = table.Column<string>(type: "character varying(34)", maxLength: 34, nullable: true),
                    SupplierIsVatPayer = table.Column<bool>(type: "boolean", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Invoices", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Invoices_Applications_ApplicationId",
                        column: x => x.ApplicationId,
                        principalTable: "Applications",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_Invoices_Organizers_OrganizerId",
                        column: x => x.OrganizerId,
                        principalTable: "Organizers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "PrimaryGuardians",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ApplicationId = table.Column<Guid>(type: "uuid", nullable: false),
                    FirstName = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    LastName = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    Relationship = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    Email = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    Phone = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    Address = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PrimaryGuardians", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PrimaryGuardians_Applications_ApplicationId",
                        column: x => x.ApplicationId,
                        principalTable: "Applications",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "SecondaryGuardians",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ApplicationId = table.Column<Guid>(type: "uuid", nullable: false),
                    FirstName = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    LastName = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    Relationship = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    Email = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    Phone = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SecondaryGuardians", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SecondaryGuardians_Applications_ApplicationId",
                        column: x => x.ApplicationId,
                        principalTable: "Applications",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "WaitlistOffers",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ApplicationId = table.Column<Guid>(type: "uuid", nullable: false),
                    OfferedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    OfferedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    ExpiresAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    ClosedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WaitlistOffers", x => x.Id);
                    table.ForeignKey(
                        name: "FK_WaitlistOffers_Applications_ApplicationId",
                        column: x => x.ApplicationId,
                        principalTable: "Applications",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_WaitlistOffers_Users_OfferedByUserId",
                        column: x => x.OfferedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "ApplicationDocuments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ApplicationId = table.Column<Guid>(type: "uuid", nullable: false),
                    RequiredDocumentId = table.Column<Guid>(type: "uuid", nullable: false),
                    FileName = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    StoragePath = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    FileSize = table.Column<long>(type: "bigint", nullable: false),
                    ContentType = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Status = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false, defaultValue: "PendingReview"),
                    ReviewComment = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    ReviewedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ReviewedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    UploadedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    IssuedOn = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ValidityAcceptedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ValidityAcceptedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    OriginalPresentedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    OriginalReturnedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ReusedFromDocumentId = table.Column<Guid>(type: "uuid", nullable: true),
                    UploadedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ApplicationDocuments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ApplicationDocuments_ApplicationDocuments_ReusedFromDocumen~",
                        column: x => x.ReusedFromDocumentId,
                        principalTable: "ApplicationDocuments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_ApplicationDocuments_Applications_ApplicationId",
                        column: x => x.ApplicationId,
                        principalTable: "Applications",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ApplicationDocuments_CampRequiredDocuments_RequiredDocument~",
                        column: x => x.RequiredDocumentId,
                        principalTable: "CampRequiredDocuments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ApplicationDocuments_Users_ReviewedByUserId",
                        column: x => x.ReviewedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_ApplicationDocuments_Users_UploadedByUserId",
                        column: x => x.UploadedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_ApplicationDocuments_Users_ValidityAcceptedByUserId",
                        column: x => x.ValidityAcceptedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "ApplicationLogistics",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ApplicationId = table.Column<Guid>(type: "uuid", nullable: false),
                    OutboundOptionId = table.Column<Guid>(type: "uuid", nullable: true),
                    OutboundOwnTransport = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    ReturnOptionId = table.Column<Guid>(type: "uuid", nullable: true),
                    ReturnOwnTransport = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    Note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    EarlyPickupStatus = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false, defaultValue: "None"),
                    EarlyPickupDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    EarlyPickupTime = table.Column<TimeOnly>(type: "time without time zone", nullable: true),
                    EarlyPickupReason = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    EarlyPickupRequestedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    EarlyPickupDecidedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    EarlyPickupDecidedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    SelfDepartureConsent = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    SelfDepartureConsentAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    SelfDepartureConsentVersion = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ApplicationLogistics", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ApplicationLogistics_Applications_ApplicationId",
                        column: x => x.ApplicationId,
                        principalTable: "Applications",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ApplicationLogistics_CampTransportOptions_OutboundOptionId",
                        column: x => x.OutboundOptionId,
                        principalTable: "CampTransportOptions",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ApplicationLogistics_CampTransportOptions_ReturnOptionId",
                        column: x => x.ReturnOptionId,
                        principalTable: "CampTransportOptions",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "CustomFieldOptions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CustomFieldId = table.Column<Guid>(type: "uuid", nullable: false),
                    Value = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Label = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CustomFieldOptions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CustomFieldOptions_CustomFields_CustomFieldId",
                        column: x => x.CustomFieldId,
                        principalTable: "CustomFields",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "CustomFieldValues",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ApplicationId = table.Column<Guid>(type: "uuid", nullable: false),
                    CustomFieldId = table.Column<Guid>(type: "uuid", nullable: false),
                    StringValue = table.Column<string>(type: "text", nullable: true),
                    NumberValue = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    DateValue = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    BoolValue = table.Column<bool>(type: "boolean", nullable: true),
                    FileValue = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    MultiSelectValues = table.Column<string>(type: "jsonb", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CustomFieldValues", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CustomFieldValues_Applications_ApplicationId",
                        column: x => x.ApplicationId,
                        principalTable: "Applications",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_CustomFieldValues_CustomFields_CustomFieldId",
                        column: x => x.CustomFieldId,
                        principalTable: "CustomFields",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ApplicationFiles",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ApplicationId = table.Column<Guid>(type: "uuid", nullable: false),
                    FileName = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    ContentType = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Size = table.Column<long>(type: "bigint", nullable: false),
                    StoragePath = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    Source = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    SourceInboundEmailId = table.Column<Guid>(type: "uuid", nullable: true),
                    UploadedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    Note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ApplicationFiles", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ApplicationFiles_Applications_ApplicationId",
                        column: x => x.ApplicationId,
                        principalTable: "Applications",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ApplicationFiles_InboundEmails_SourceInboundEmailId",
                        column: x => x.SourceInboundEmailId,
                        principalTable: "InboundEmails",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_ApplicationFiles_Users_UploadedByUserId",
                        column: x => x.UploadedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "InboundEmailAttachments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    InboundEmailId = table.Column<Guid>(type: "uuid", nullable: false),
                    FileName = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    ContentType = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    Size = table.Column<long>(type: "bigint", nullable: false),
                    PartIndex = table.Column<int>(type: "integer", nullable: false),
                    ContentId = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    IsInline = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InboundEmailAttachments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_InboundEmailAttachments_InboundEmails_InboundEmailId",
                        column: x => x.InboundEmailId,
                        principalTable: "InboundEmails",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "InboundEmailReplies",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    InboundEmailId = table.Column<Guid>(type: "uuid", nullable: false),
                    SentAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Recipient = table.Column<string>(type: "character varying(320)", maxLength: 320, nullable: false),
                    Subject = table.Column<string>(type: "text", nullable: false),
                    Body = table.Column<string>(type: "text", nullable: false),
                    SentByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    EmailMessageId = table.Column<Guid>(type: "uuid", nullable: false),
                    DeliveryStatus = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InboundEmailReplies", x => x.Id);
                    table.ForeignKey(
                        name: "FK_InboundEmailReplies_InboundEmails_InboundEmailId",
                        column: x => x.InboundEmailId,
                        principalTable: "InboundEmails",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_InboundEmailReplies_Users_SentByUserId",
                        column: x => x.SentByUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "InboxReplyDrafts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    InboundEmailId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    ClientName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Body = table.Column<string>(type: "character varying(10000)", maxLength: 10000, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InboxReplyDrafts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_InboxReplyDrafts_InboundEmails_InboundEmailId",
                        column: x => x.InboundEmailId,
                        principalTable: "InboundEmails",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_InboxReplyDrafts_Users_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Payments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    InvoiceId = table.Column<Guid>(type: "uuid", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    Currency = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false, defaultValue: "CZK"),
                    Status = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false, defaultValue: "Unpaid"),
                    PaymentMethod = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    TransactionId = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    PaidAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    RefundedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    RefundReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    RecordedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Payments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Payments_Invoices_InvoiceId",
                        column: x => x.InvoiceId,
                        principalTable: "Invoices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_Payments_Users_RecordedByUserId",
                        column: x => x.RecordedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "AuthorizedPickupPersons",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ApplicationLogisticsId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Relationship = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    Phone = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AuthorizedPickupPersons", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AuthorizedPickupPersons_ApplicationLogistics_ApplicationLog~",
                        column: x => x.ApplicationLogisticsId,
                        principalTable: "ApplicationLogistics",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "InboundEmailReplyAttachments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    InboundEmailReplyId = table.Column<Guid>(type: "uuid", nullable: false),
                    FileName = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    Size = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InboundEmailReplyAttachments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_InboundEmailReplyAttachments_InboundEmailReplies_InboundEma~",
                        column: x => x.InboundEmailReplyId,
                        principalTable: "InboundEmailReplies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.InsertData(
                table: "EmailTemplates",
                columns: new[] { "Id", "AvailableVariables", "Body", "Code", "CreatedAt", "IsSystem", "Name", "Subject", "TextBody", "UpdatedAt" },
                values: new object[,]
                {
                    { new Guid("a0000000-0000-0000-0000-000000000001"), new[] { "childName", "childSurname", "campName", "campTerm", "campStartDate", "campEndDate", "campParentInfo", "organizerName", "organizerEmail", "organizerPhone", "signature", "applicationUrl", "parentApplicationUrl" }, "<!DOCTYPE html><html lang=\"cs\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1.0\"><title>{{campName}}</title></head><body style=\"margin:0;padding:0;background-color:#f4f5f7;font-family:Arial,Helvetica,sans-serif;\"><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" width=\"100%\" style=\"background-color:#f4f5f7;\"><tr><td align=\"center\" style=\"padding:24px 16px;\"><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" width=\"600\" style=\"max-width:600px;width:100%;background-color:#ffffff;border-radius:8px;overflow:hidden;\"><tr><td style=\"background-color:#1e3a5f;padding:24px 32px;text-align:center;\"><h1 style=\"margin:0;color:#ffffff;font-size:20px;font-weight:700;line-height:1.4;\">{{organizerName}}</h1></td></tr><tr><td style=\"padding:32px;color:#1a1a1a;font-size:15px;line-height:1.6;\"><p style=\"margin:0 0 16px 0;\">Dobrý den,</p><p style=\"margin:0 0 16px 0;\">rádi Vám potvrzujeme, že přihláška dítěte <strong>{{childName}} {{childSurname}}</strong> (<strong>{{campName}}</strong>, {{campTerm}}) byla úspěšně přijata a <strong>čeká na schválení pořadatelem</strong>.</p><p style=\"margin:0 0 16px 0;\">Jakmile pořadatel Vaši přihlášku posoudí, budeme Vás informovat e-mailem o výsledku. Aktuální stav přihlášky můžete kdykoli zkontrolovat kliknutím na tlačítko níže.</p><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" style=\"margin:0 0 16px 0;\"><tr><td align=\"center\" style=\"background-color:#1e3a5f;border-radius:6px;\"><a href=\"{{parentApplicationUrl}}\" style=\"display:inline-block;padding:12px 24px;color:#ffffff;text-decoration:none;font-weight:600;font-size:14px;\">Zobrazit přihlášku</a></td></tr></table><p style=\"margin:0 0 4px 0;\">Děkujeme za Vaši důvěru a těšíme se na Vaše dítě!</p><p style=\"margin:0;\">S přátelským pozdravem</p></td></tr><tr><td style=\"padding:0 32px 28px 32px;\">{{signature}}</td></tr></table></td></tr></table></body></html>", "application_confirmed", new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc), true, "Potvrzení přijetí přihlášky", "Přihláška přijata ke zpracování – {{campName}}", "Dobrý den,\n\nrádi Vám potvrzujeme, že přihláška dítěte {{childName}} {{childSurname}} ({{campName}}, {{campTerm}}) byla úspěšně přijata a čeká na schválení pořadatelem.\n\nJakmile pořadatel Vaši přihlášku posoudí, budeme Vás informovat e-mailem o výsledku. Aktuální stav přihlášky můžete zkontrolovat na:\n{{parentApplicationUrl}}\n\nDěkujeme za Vaši důvěru a těšíme se na Vaše dítě!\n\nS přátelským pozdravem\n{{signature}}", new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc) },
                    { new Guid("a0000000-0000-0000-0000-000000000002"), new[] { "childName", "childSurname", "campName", "campTerm", "campStartDate", "campEndDate", "campParentInfo", "paymentNote", "organizerName", "organizerEmail", "organizerPhone", "signature", "applicationUrl", "parentApplicationUrl" }, "<!DOCTYPE html><html lang=\"cs\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1.0\"><title>{{campName}}</title></head><body style=\"margin:0;padding:0;background-color:#f4f5f7;font-family:Arial,Helvetica,sans-serif;\"><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" width=\"100%\" style=\"background-color:#f4f5f7;\"><tr><td align=\"center\" style=\"padding:24px 16px;\"><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" width=\"600\" style=\"max-width:600px;width:100%;background-color:#ffffff;border-radius:8px;overflow:hidden;\"><tr><td style=\"background-color:#1e3a5f;padding:24px 32px;text-align:center;\"><h1 style=\"margin:0;color:#ffffff;font-size:20px;font-weight:700;line-height:1.4;\">{{organizerName}}</h1></td></tr><tr><td style=\"padding:32px;color:#1a1a1a;font-size:15px;line-height:1.6;\"><p style=\"margin:0 0 16px 0;\">Dobrý den,</p><p style=\"margin:0 0 16px 0;\">máme radost, že Vám můžeme oznámit schválení přihlášky dítěte <strong>{{childName}} {{childSurname}}</strong> (<strong>{{campName}}</strong>, {{campTerm}}).</p><p style=\"margin:0 0 16px 0;\">{{paymentNote}}</p><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" style=\"margin:0 0 16px 0;\"><tr><td align=\"center\" style=\"background-color:#1e3a5f;border-radius:6px;\"><a href=\"{{parentApplicationUrl}}\" style=\"display:inline-block;padding:12px 24px;color:#ffffff;text-decoration:none;font-weight:600;font-size:14px;\">Zobrazit přihlášku</a></td></tr></table><p style=\"margin:0 0 4px 0;\">Těšíme se na setkání!</p><p style=\"margin:0;\">S přátelským pozdravem</p></td></tr><tr><td style=\"padding:0 32px 28px 32px;\">{{signature}}</td></tr></table></td></tr></table></body></html>", "application_approved", new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc), true, "Schválení přihlášky", "Přihláška schválena – {{campName}}", "Dobrý den,\n\nmáme radost, že Vám můžeme oznámit schválení přihlášky dítěte {{childName}} {{childSurname}} ({{campName}}, {{campTerm}}).\n\n{{paymentNote}}\n\nZobrazit přihlášku: {{parentApplicationUrl}}\n\nTěšíme se na setkání!\n\nS přátelským pozdravem\n{{signature}}", new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc) },
                    { new Guid("a0000000-0000-0000-0000-000000000003"), new[] { "childName", "childSurname", "campName", "rejectionReason", "organizerName", "organizerEmail", "organizerPhone", "signature", "applicationUrl", "parentApplicationUrl" }, "<!DOCTYPE html><html lang=\"cs\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1.0\"><title>{{campName}}</title></head><body style=\"margin:0;padding:0;background-color:#f4f5f7;font-family:Arial,Helvetica,sans-serif;\"><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" width=\"100%\" style=\"background-color:#f4f5f7;\"><tr><td align=\"center\" style=\"padding:24px 16px;\"><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" width=\"600\" style=\"max-width:600px;width:100%;background-color:#ffffff;border-radius:8px;overflow:hidden;\"><tr><td style=\"background-color:#1e3a5f;padding:24px 32px;text-align:center;\"><h1 style=\"margin:0;color:#ffffff;font-size:20px;font-weight:700;line-height:1.4;\">{{organizerName}}</h1></td></tr><tr><td style=\"padding:32px;color:#1a1a1a;font-size:15px;line-height:1.6;\"><p style=\"margin:0 0 16px 0;\">Dobrý den,</p><p style=\"margin:0 0 16px 0;\">s lítostí Vám oznamujeme, že přihláška dítěte <strong>{{childName}} {{childSurname}}</strong> (<strong>{{campName}}</strong>) byla zamítnuta.</p><p style=\"margin:0 0 16px 0;padding:12px 16px;background-color:#fef2f2;border-left:4px solid #ef4444;border-radius:0 6px 6px 0;color:#991b1b;\"><strong>Důvod zamítnutí:</strong> {{rejectionReason}}</p><p style=\"margin:0 0 16px 0;\">Pokud máte jakékoli dotazy nebo se domníváte, že došlo k omylu, neváhejte nás kontaktovat.</p><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" style=\"margin:0 0 16px 0;\"><tr><td align=\"center\" style=\"background-color:#1e3a5f;border-radius:6px;\"><a href=\"{{parentApplicationUrl}}\" style=\"display:inline-block;padding:12px 24px;color:#ffffff;text-decoration:none;font-weight:600;font-size:14px;\">Zobrazit přihlášku</a></td></tr></table><p style=\"margin:0;\">S pozdravem</p></td></tr><tr><td style=\"padding:0 32px 28px 32px;\">{{signature}}</td></tr></table></td></tr></table></body></html>", "application_rejected", new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc), true, "Zamítnutí přihlášky", "Přihláška zamítnuta – {{campName}}", "Dobrý den,\n\ns lítostí Vám oznamujeme, že přihláška dítěte {{childName}} {{childSurname}} ({{campName}}) byla zamítnuta.\n\nDůvod zamítnutí: {{rejectionReason}}\n\nPokud máte jakékoli dotazy nebo se domníváte, že došlo k omylu, neváhejte nás kontaktovat.\n\nZobrazit přihlášku: {{parentApplicationUrl}}\n\nS pozdravem\n{{signature}}", new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc) },
                    { new Guid("a0000000-0000-0000-0000-000000000004"), new[] { "childName", "childSurname", "campName", "completionMessage", "organizerName", "organizerEmail", "organizerPhone", "signature", "applicationUrl", "parentApplicationUrl" }, "<!DOCTYPE html><html lang=\"cs\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1.0\"><title>{{campName}}</title></head><body style=\"margin:0;padding:0;background-color:#f4f5f7;font-family:Arial,Helvetica,sans-serif;\"><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" width=\"100%\" style=\"background-color:#f4f5f7;\"><tr><td align=\"center\" style=\"padding:24px 16px;\"><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" width=\"600\" style=\"max-width:600px;width:100%;background-color:#ffffff;border-radius:8px;overflow:hidden;\"><tr><td style=\"background-color:#1e3a5f;padding:24px 32px;text-align:center;\"><h1 style=\"margin:0;color:#ffffff;font-size:20px;font-weight:700;line-height:1.4;\">{{organizerName}}</h1></td></tr><tr><td style=\"padding:32px;color:#1a1a1a;font-size:15px;line-height:1.6;\"><p style=\"margin:0 0 16px 0;\">Dobrý den,</p><p style=\"margin:0 0 16px 0;\">přihláška dítěte <strong>{{childName}} {{childSurname}}</strong> (<strong>{{campName}}</strong>) vyžaduje doplnění informací, aby mohla být zpracována.</p><p style=\"margin:0 0 16px 0;padding:12px 16px;background-color:#fef3c7;border-left:4px solid #f59e0b;border-radius:0 6px 6px 0;color:#92400e;\"><strong>Zpráva od pořadatele:</strong><br>{{completionMessage}}</p><p style=\"margin:0 0 16px 0;\">Klikněte prosím na tlačítko níže, zkontrolujte přihlášku a doplňte potřebné údaje či dokumenty.</p><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" style=\"margin:0 0 16px 0;\"><tr><td align=\"center\" style=\"background-color:#1e3a5f;border-radius:6px;\"><a href=\"{{parentApplicationUrl}}\" style=\"display:inline-block;padding:12px 24px;color:#ffffff;text-decoration:none;font-weight:600;font-size:14px;\">Zobrazit přihlášku</a></td></tr></table><p style=\"margin:0 0 4px 0;\">Děkujeme za spolupráci.</p><p style=\"margin:0;\">S pozdravem</p></td></tr><tr><td style=\"padding:0 32px 28px 32px;\">{{signature}}</td></tr></table></td></tr></table></body></html>", "application_pending_completion", new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc), true, "Čekání na doplnění přihlášky", "Přihláška k doplnění – {{campName}}", "Dobrý den,\n\npřihláška dítěte {{childName}} {{childSurname}} ({{campName}}) vyžaduje doplnění informací, aby mohla být zpracována.\n\nZpráva od pořadatele:\n{{completionMessage}}\n\nZkontrolujte prosím přihlášku a doplňte potřebné údaje či dokumenty:\n{{parentApplicationUrl}}\n\nDěkujeme za spolupráci.\n\nS pozdravem\n{{signature}}", new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc) },
                    { new Guid("a0000000-0000-0000-0000-000000000005"), new[] { "childName", "childSurname", "campName", "amount", "dueDate", "organizerName", "organizerEmail", "organizerPhone", "signature", "applicationUrl", "parentApplicationUrl" }, "<!DOCTYPE html><html lang=\"cs\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1.0\"><title>{{campName}}</title></head><body style=\"margin:0;padding:0;background-color:#f4f5f7;font-family:Arial,Helvetica,sans-serif;\"><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" width=\"100%\" style=\"background-color:#f4f5f7;\"><tr><td align=\"center\" style=\"padding:24px 16px;\"><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" width=\"600\" style=\"max-width:600px;width:100%;background-color:#ffffff;border-radius:8px;overflow:hidden;\"><tr><td style=\"background-color:#1e3a5f;padding:24px 32px;text-align:center;\"><h1 style=\"margin:0;color:#ffffff;font-size:20px;font-weight:700;line-height:1.4;\">{{organizerName}}</h1></td></tr><tr><td style=\"padding:32px;color:#1a1a1a;font-size:15px;line-height:1.6;\"><p style=\"margin:0 0 16px 0;\">Dobrý den,</p><p style=\"margin:0 0 16px 0;\">zasíláme Vám fakturu za účast dítěte <strong>{{childName}} {{childSurname}}</strong> (<strong>{{campName}}</strong>). Faktura je přiložena k tomuto e-mailu.</p><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" style=\"margin:0 0 16px 0;width:100%;border:1px solid #e5e7eb;border-radius:6px;overflow:hidden;\"><tr style=\"background-color:#f8f9fa;\"><td style=\"padding:10px 16px;color:#6b7280;width:40%;\">Částka k úhradě</td><td style=\"padding:10px 16px;font-weight:700;font-size:16px;\">{{amount}}&nbsp;Kč</td></tr><tr><td style=\"padding:10px 16px;color:#6b7280;border-top:1px solid #e5e7eb;\">Datum splatnosti</td><td style=\"padding:10px 16px;font-weight:600;border-top:1px solid #e5e7eb;\">{{dueDate}}</td></tr></table><p style=\"margin:0 0 16px 0;\">Prosíme o uhrazení faktury do data splatnosti. Pokud jste platbu již provedli, považujte tento e-mail za bezpředmětný.</p><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" style=\"margin:0 0 16px 0;\"><tr><td align=\"center\" style=\"background-color:#1e3a5f;border-radius:6px;\"><a href=\"{{parentApplicationUrl}}\" style=\"display:inline-block;padding:12px 24px;color:#ffffff;text-decoration:none;font-weight:600;font-size:14px;\">Zobrazit přihlášku</a></td></tr></table><p style=\"margin:0;\">S pozdravem</p></td></tr><tr><td style=\"padding:0 32px 28px 32px;\">{{signature}}</td></tr></table></td></tr></table></body></html>", "invoice_sent", new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc), true, "Odeslání faktury", "Faktura – {{campName}}", "Dobrý den,\n\nzasíláme Vám fakturu za účast dítěte {{childName}} {{childSurname}} ({{campName}}). Faktura je přiložena k tomuto e-mailu.\n\nČástka k úhradě: {{amount}} Kč\nDatum splatnosti: {{dueDate}}\n\nProsíme o uhrazení faktury do data splatnosti. Pokud jste platbu již provedli, považujte tento e-mail za bezpředmětný.\n\nZobrazit přihlášku: {{parentApplicationUrl}}\n\nS pozdravem\n{{signature}}", new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc) },
                    { new Guid("a0000000-0000-0000-0000-000000000006"), new[] { "childName", "childSurname", "campName", "amount", "dueDate", "organizerName", "organizerEmail", "organizerPhone", "signature", "applicationUrl", "parentApplicationUrl" }, "<!DOCTYPE html><html lang=\"cs\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1.0\"><title>{{campName}}</title></head><body style=\"margin:0;padding:0;background-color:#f4f5f7;font-family:Arial,Helvetica,sans-serif;\"><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" width=\"100%\" style=\"background-color:#f4f5f7;\"><tr><td align=\"center\" style=\"padding:24px 16px;\"><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" width=\"600\" style=\"max-width:600px;width:100%;background-color:#ffffff;border-radius:8px;overflow:hidden;\"><tr><td style=\"background-color:#1e3a5f;padding:24px 32px;text-align:center;\"><h1 style=\"margin:0;color:#ffffff;font-size:20px;font-weight:700;line-height:1.4;\">{{organizerName}}</h1></td></tr><tr><td style=\"padding:32px;color:#1a1a1a;font-size:15px;line-height:1.6;\"><p style=\"margin:0 0 16px 0;\">Dobrý den,</p><p style=\"margin:0 0 16px 0;\">dovolujeme si Vás upozornit, že faktura pro dítě <strong>{{childName}} {{childSurname}}</strong> (<strong>{{campName}}</strong>) dosud nebyla uhrazena.</p><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" style=\"margin:0 0 16px 0;width:100%;border:1px solid #e5e7eb;border-radius:6px;overflow:hidden;\"><tr style=\"background-color:#fef2f2;\"><td style=\"padding:10px 16px;color:#6b7280;width:40%;\">Dlužná částka</td><td style=\"padding:10px 16px;font-weight:700;font-size:16px;color:#dc2626;\">{{amount}}&nbsp;Kč</td></tr><tr><td style=\"padding:10px 16px;color:#6b7280;border-top:1px solid #e5e7eb;\">Datum splatnosti</td><td style=\"padding:10px 16px;font-weight:600;border-top:1px solid #e5e7eb;color:#dc2626;\">{{dueDate}}</td></tr></table><p style=\"margin:0 0 16px 0;\">Prosíme o co nejrychlejší úhradu. Pokud jste platbu mezitím zaslali, děkujeme a tento e-mail prosím ignorujte.</p><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" style=\"margin:0 0 16px 0;\"><tr><td align=\"center\" style=\"background-color:#1e3a5f;border-radius:6px;\"><a href=\"{{parentApplicationUrl}}\" style=\"display:inline-block;padding:12px 24px;color:#ffffff;text-decoration:none;font-weight:600;font-size:14px;\">Zobrazit přihlášku</a></td></tr></table><p style=\"margin:0;\">S pozdravem</p></td></tr><tr><td style=\"padding:0 32px 28px 32px;\">{{signature}}</td></tr></table></td></tr></table></body></html>", "invoice_reminder", new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc), true, "Upomínka k faktuře", "Upomínka k faktuře – {{campName}}", "Dobrý den,\n\ndovolujeme si Vás upozornit, že faktura pro dítě {{childName}} {{childSurname}} ({{campName}}) dosud nebyla uhrazena.\n\nDlužná částka: {{amount}} Kč\nDatum splatnosti: {{dueDate}}\n\nProsíme o co nejrychlejší úhradu. Pokud jste platbu mezitím zaslali, děkujeme a tento e-mail prosím ignorujte.\n\nZobrazit přihlášku: {{parentApplicationUrl}}\n\nS pozdravem\n{{signature}}", new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc) },
                    { new Guid("a0000000-0000-0000-0000-000000000007"), new[] { "childName", "childSurname", "campName", "amount", "organizerName", "organizerEmail", "organizerPhone", "signature", "applicationUrl", "parentApplicationUrl" }, "<!DOCTYPE html><html lang=\"cs\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1.0\"><title>{{campName}}</title></head><body style=\"margin:0;padding:0;background-color:#f4f5f7;font-family:Arial,Helvetica,sans-serif;\"><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" width=\"100%\" style=\"background-color:#f4f5f7;\"><tr><td align=\"center\" style=\"padding:24px 16px;\"><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" width=\"600\" style=\"max-width:600px;width:100%;background-color:#ffffff;border-radius:8px;overflow:hidden;\"><tr><td style=\"background-color:#1e3a5f;padding:24px 32px;text-align:center;\"><h1 style=\"margin:0;color:#ffffff;font-size:20px;font-weight:700;line-height:1.4;\">{{organizerName}}</h1></td></tr><tr><td style=\"padding:32px;color:#1a1a1a;font-size:15px;line-height:1.6;\"><p style=\"margin:0 0 16px 0;\">Dobrý den,</p><p style=\"margin:0 0 16px 0;\">potvrzujeme přijetí Vaší platby za účast dítěte <strong>{{childName}} {{childSurname}}</strong> (<strong>{{campName}}</strong>).</p><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" style=\"margin:0 0 16px 0;width:100%;border:1px solid #e5e7eb;border-radius:6px;overflow:hidden;\"><tr style=\"background-color:#f0fdf4;\"><td style=\"padding:10px 16px;color:#6b7280;width:40%;\">Uhrazená částka</td><td style=\"padding:10px 16px;font-weight:700;font-size:16px;color:#16a34a;\">{{amount}}&nbsp;Kč</td></tr></table><p style=\"margin:0 0 16px 0;\">Děkujeme! Před začátkem akce Vám zašleme pokyny k nástupu a další praktické informace.</p><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" style=\"margin:0 0 16px 0;\"><tr><td align=\"center\" style=\"background-color:#1e3a5f;border-radius:6px;\"><a href=\"{{parentApplicationUrl}}\" style=\"display:inline-block;padding:12px 24px;color:#ffffff;text-decoration:none;font-weight:600;font-size:14px;\">Zobrazit přihlášku</a></td></tr></table><p style=\"margin:0;\">S přátelským pozdravem</p></td></tr><tr><td style=\"padding:0 32px 28px 32px;\">{{signature}}</td></tr></table></td></tr></table></body></html>", "payment_confirmed", new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc), true, "Potvrzení platby", "Platba přijata – {{campName}}", "Dobrý den,\n\npotvrzujeme přijetí Vaší platby za účast dítěte {{childName}} {{childSurname}} ({{campName}}).\n\nUhrazená částka: {{amount}} Kč\n\nDěkujeme! Před začátkem akce Vám zašleme pokyny k nástupu a další praktické informace.\n\nZobrazit přihlášku: {{parentApplicationUrl}}\n\nS přátelským pozdravem\n{{signature}}", new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc) },
                    { new Guid("a0000000-0000-0000-0000-000000000008"), new[] { "childName", "childSurname", "campName", "documentName", "organizerName", "organizerEmail", "organizerPhone", "signature", "applicationUrl", "parentApplicationUrl" }, "<!DOCTYPE html><html lang=\"cs\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1.0\"><title>{{campName}}</title></head><body style=\"margin:0;padding:0;background-color:#f4f5f7;font-family:Arial,Helvetica,sans-serif;\"><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" width=\"100%\" style=\"background-color:#f4f5f7;\"><tr><td align=\"center\" style=\"padding:24px 16px;\"><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" width=\"600\" style=\"max-width:600px;width:100%;background-color:#ffffff;border-radius:8px;overflow:hidden;\"><tr><td style=\"background-color:#1e3a5f;padding:24px 32px;text-align:center;\"><h1 style=\"margin:0;color:#ffffff;font-size:20px;font-weight:700;line-height:1.4;\">{{organizerName}}</h1></td></tr><tr><td style=\"padding:32px;color:#1a1a1a;font-size:15px;line-height:1.6;\"><p style=\"margin:0 0 16px 0;\">Dobrý den,</p><p style=\"margin:0 0 16px 0;\">rádi Vám oznamujeme, že dokument &bdquo;<strong>{{documentName}}</strong>&ldquo; přiložený k přihlášce dítěte <strong>{{childName}} {{childSurname}}</strong> (<strong>{{campName}}</strong>) byl zkontrolován a <strong style=\"color:#16a34a;\">schválen</strong>.</p><p style=\"margin:0 0 16px 0;\">S tímto dokumentem není třeba nic dalšího řešit.</p><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" style=\"margin:0 0 16px 0;\"><tr><td align=\"center\" style=\"background-color:#1e3a5f;border-radius:6px;\"><a href=\"{{parentApplicationUrl}}\" style=\"display:inline-block;padding:12px 24px;color:#ffffff;text-decoration:none;font-weight:600;font-size:14px;\">Zobrazit přihlášku</a></td></tr></table><p style=\"margin:0;\">S pozdravem</p></td></tr><tr><td style=\"padding:0 32px 28px 32px;\">{{signature}}</td></tr></table></td></tr></table></body></html>", "document_approved", new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc), true, "Schválení dokumentu", "Dokument schválen – {{documentName}} ({{campName}})", "Dobrý den,\n\nrádi Vám oznamujeme, že dokument \"{{documentName}}\" přiložený k přihlášce dítěte {{childName}} {{childSurname}} ({{campName}}) byl zkontrolován a schválen.\n\nS tímto dokumentem není třeba nic dalšího řešit.\n\nZobrazit přihlášku: {{parentApplicationUrl}}\n\nS pozdravem\n{{signature}}", new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc) },
                    { new Guid("a0000000-0000-0000-0000-000000000009"), new[] { "childName", "childSurname", "campName", "documentName", "rejectionReason", "organizerName", "organizerEmail", "organizerPhone", "signature", "applicationUrl", "parentApplicationUrl" }, "<!DOCTYPE html><html lang=\"cs\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1.0\"><title>{{campName}}</title></head><body style=\"margin:0;padding:0;background-color:#f4f5f7;font-family:Arial,Helvetica,sans-serif;\"><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" width=\"100%\" style=\"background-color:#f4f5f7;\"><tr><td align=\"center\" style=\"padding:24px 16px;\"><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" width=\"600\" style=\"max-width:600px;width:100%;background-color:#ffffff;border-radius:8px;overflow:hidden;\"><tr><td style=\"background-color:#1e3a5f;padding:24px 32px;text-align:center;\"><h1 style=\"margin:0;color:#ffffff;font-size:20px;font-weight:700;line-height:1.4;\">{{organizerName}}</h1></td></tr><tr><td style=\"padding:32px;color:#1a1a1a;font-size:15px;line-height:1.6;\"><p style=\"margin:0 0 16px 0;\">Dobrý den,</p><p style=\"margin:0 0 16px 0;\">dokument &bdquo;<strong>{{documentName}}</strong>&ldquo; přiložený k přihlášce dítěte <strong>{{childName}} {{childSurname}}</strong> (<strong>{{campName}}</strong>) bohužel <strong style=\"color:#dc2626;\">nesplnil požadavky</strong> a nebyl schválen.</p><p style=\"margin:0 0 16px 0;padding:12px 16px;background-color:#fef2f2;border-left:4px solid #ef4444;border-radius:0 6px 6px 0;color:#991b1b;\"><strong>Důvod:</strong> {{rejectionReason}}</p><p style=\"margin:0 0 16px 0;\">Prosíme, nahrajte opravený dokument co nejdříve, abychom mohli přihlášku zpracovat.</p><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" style=\"margin:0 0 16px 0;\"><tr><td align=\"center\" style=\"background-color:#1e3a5f;border-radius:6px;\"><a href=\"{{parentApplicationUrl}}\" style=\"display:inline-block;padding:12px 24px;color:#ffffff;text-decoration:none;font-weight:600;font-size:14px;\">Zobrazit přihlášku</a></td></tr></table><p style=\"margin:0;\">S pozdravem</p></td></tr><tr><td style=\"padding:0 32px 28px 32px;\">{{signature}}</td></tr></table></td></tr></table></body></html>", "document_rejected", new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc), true, "Zamítnutí dokumentu", "Dokument je potřeba opravit – {{documentName}} ({{campName}})", "Dobrý den,\n\ndokument \"{{documentName}}\" přiložený k přihlášce dítěte {{childName}} {{childSurname}} ({{campName}}) bohužel nesplnil požadavky a nebyl schválen.\n\nDůvod: {{rejectionReason}}\n\nProsíme, nahrajte opravený dokument co nejdříve, abychom mohli přihlášku zpracovat.\n\nZobrazit přihlášku: {{parentApplicationUrl}}\n\nS pozdravem\n{{signature}}", new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc) },
                    { new Guid("a0000000-0000-0000-0000-00000000000c"), new[] { "resetLink", "email", "organizerName" }, "<!DOCTYPE html><html lang=\"cs\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1.0\"><title>Tabormat</title></head><body style=\"margin:0;padding:0;background-color:#f4f5f7;font-family:Arial,Helvetica,sans-serif;\"><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" width=\"100%\" style=\"background-color:#f4f5f7;\"><tr><td align=\"center\" style=\"padding:24px 16px;\"><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" width=\"600\" style=\"max-width:600px;width:100%;background-color:#ffffff;border-radius:8px;overflow:hidden;\"><tr><td style=\"background-color:#1e3a5f;padding:24px 32px;text-align:center;\"><h1 style=\"margin:0;color:#ffffff;font-size:20px;font-weight:700;line-height:1.4;\">{{organizerName}}</h1></td></tr><tr><td style=\"padding:32px;color:#1a1a1a;font-size:15px;line-height:1.6;\"><p style=\"margin:0 0 16px 0;\">Dobrý den,</p><p style=\"margin:0 0 16px 0;\">obdrželi jsme žádost o obnovení hesla pro účet <strong>{{email}}</strong>.</p><p style=\"margin:0 0 16px 0;\">Pro nastavení nového hesla klikněte na tlačítko níže:</p><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" style=\"margin:0 auto 16px auto;\"><tr><td align=\"center\" style=\"background-color:#1e3a5f;border-radius:6px;\"><a href=\"{{resetLink}}\" style=\"display:inline-block;padding:12px 24px;color:#ffffff;text-decoration:none;font-weight:600;font-size:14px;\">Nastavit nové heslo</a></td></tr></table><p style=\"margin:0 0 16px 0;padding:12px 16px;background-color:#fef3c7;border-left:4px solid #f59e0b;border-radius:0 6px 6px 0;color:#92400e;font-size:13px;\"><strong>Upozornění:</strong> Odkaz je platný po dobu 24 hodin. Po uplynutí této doby bude nutné požádat o reset hesla znovu.</p><p style=\"margin:0 0 8px 0;color:#6b7280;font-size:13px;\">Pokud jste o reset hesla nežádali, tento e-mail můžete ignorovat. Vaše heslo zůstane beze změny.</p><p style=\"margin:0;\">S pozdravem</p></td></tr><tr><td style=\"background-color:#f8f9fa;padding:24px 32px;border-top:1px solid #e5e7eb;\"><p style=\"margin:0;color:#6b7280;font-size:13px;line-height:1.5;text-align:center;\">Tento e-mail byl odeslán automaticky systémem Tabormat.</p></td></tr></table></td></tr></table></body></html>", "password-reset", new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc), true, "Reset hesla", "Tabormat – žádost o reset hesla", "Dobrý den,\n\nobdrželi jsme žádost o obnovení hesla pro účet {{email}}.\n\nPro nastavení nového hesla použijte následující odkaz:\n{{resetLink}}\n\nUpozornění: Odkaz je platný po dobu 24 hodin. Po uplynutí této doby bude nutné požádat o reset hesla znovu.\n\nPokud jste o reset hesla nežádali, tento e-mail můžete ignorovat. Vaše heslo zůstane beze změny.\n\nS pozdravem\nTabormat", new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc) },
                    { new Guid("a0000000-0000-0000-0000-00000000000d"), new[] { "childName", "childSurname", "campName", "organizerName", "organizerEmail", "organizerPhone", "signature", "applicationUrl", "parentApplicationUrl" }, "<!DOCTYPE html><html lang=\"cs\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1.0\"><title>{{campName}}</title></head><body style=\"margin:0;padding:0;background-color:#f4f5f7;font-family:Arial,Helvetica,sans-serif;\"><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" width=\"100%\" style=\"background-color:#f4f5f7;\"><tr><td align=\"center\" style=\"padding:24px 16px;\"><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" width=\"600\" style=\"max-width:600px;width:100%;background-color:#ffffff;border-radius:8px;overflow:hidden;\"><tr><td style=\"background-color:#1e3a5f;padding:24px 32px;text-align:center;\"><h1 style=\"margin:0;color:#ffffff;font-size:20px;font-weight:700;line-height:1.4;\">{{organizerName}}</h1></td></tr><tr><td style=\"padding:32px;color:#1a1a1a;font-size:15px;line-height:1.6;\"><p style=\"margin:0 0 16px 0;\">Dobrý den,</p><p style=\"margin:0 0 16px 0;\">potvrzujeme, že přihláška dítěte <strong>{{childName}} {{childSurname}}</strong> (<strong>{{campName}}</strong>) byla <strong>zrušena</strong>.</p><p style=\"margin:0 0 16px 0;\">Pokud ke zrušení došlo omylem nebo máte jakékoli dotazy, neváhejte nás kontaktovat.</p><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" style=\"margin:0 0 16px 0;\"><tr><td align=\"center\" style=\"background-color:#1e3a5f;border-radius:6px;\"><a href=\"{{parentApplicationUrl}}\" style=\"display:inline-block;padding:12px 24px;color:#ffffff;text-decoration:none;font-weight:600;font-size:14px;\">Zobrazit přihlášku</a></td></tr></table><p style=\"margin:0;\">S pozdravem</p></td></tr><tr><td style=\"padding:0 32px 28px 32px;\">{{signature}}</td></tr></table></td></tr></table></body></html>", "application_cancelled", new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc), true, "Zrušení přihlášky", "Přihláška zrušena – {{campName}}", "Dobrý den,\n\npotvrzujeme, že přihláška dítěte {{childName}} {{childSurname}} ({{campName}}) byla zrušena.\n\nPokud ke zrušení došlo omylem nebo máte jakékoli dotazy, neváhejte nás kontaktovat.\n\nZobrazit přihlášku: {{parentApplicationUrl}}\n\nS pozdravem\n{{signature}}", new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc) },
                    { new Guid("a0000000-0000-0000-0000-00000000000e"), new[] { "campName", "cancelReason", "organizerName", "organizerEmail", "organizerPhone", "signature", "applicationUrl", "parentApplicationUrl" }, "<!DOCTYPE html><html lang=\"cs\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1.0\"><title>{{campName}}</title></head><body style=\"margin:0;padding:0;background-color:#f4f5f7;font-family:Arial,Helvetica,sans-serif;\"><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" width=\"100%\" style=\"background-color:#f4f5f7;\"><tr><td align=\"center\" style=\"padding:24px 16px;\"><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" width=\"600\" style=\"max-width:600px;width:100%;background-color:#ffffff;border-radius:8px;overflow:hidden;\"><tr><td style=\"background-color:#1e3a5f;padding:24px 32px;text-align:center;\"><h1 style=\"margin:0;color:#ffffff;font-size:20px;font-weight:700;line-height:1.4;\">{{organizerName}}</h1></td></tr><tr><td style=\"padding:32px;color:#1a1a1a;font-size:15px;line-height:1.6;\"><p style=\"margin:0 0 16px 0;\">Dobrý den,</p><p style=\"margin:0 0 16px 0;\">oznamujeme Vám, že faktura (<strong>{{campName}}</strong>) byla <strong>stornována</strong>.</p><p style=\"margin:0 0 16px 0;padding:12px 16px;background-color:#fef3c7;border-left:4px solid #f59e0b;border-radius:0 6px 6px 0;color:#92400e;\"><strong>Důvod storna:</strong> {{cancelReason}}</p><p style=\"margin:0 0 16px 0;\">Pokud máte jakékoli dotazy, neváhejte nás kontaktovat.</p><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" style=\"margin:0 0 16px 0;\"><tr><td align=\"center\" style=\"background-color:#1e3a5f;border-radius:6px;\"><a href=\"{{parentApplicationUrl}}\" style=\"display:inline-block;padding:12px 24px;color:#ffffff;text-decoration:none;font-weight:600;font-size:14px;\">Zobrazit přihlášku</a></td></tr></table><p style=\"margin:0;\">S pozdravem</p></td></tr><tr><td style=\"padding:0 32px 28px 32px;\">{{signature}}</td></tr></table></td></tr></table></body></html>", "invoice_cancelled", new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc), true, "Storno faktury", "Faktura stornována – {{campName}}", "Dobrý den,\n\noznamujeme Vám, že faktura ({{campName}}) byla stornována.\n\nDůvod storna: {{cancelReason}}\n\nPokud máte jakékoli dotazy, neváhejte nás kontaktovat.\n\nZobrazit přihlášku: {{parentApplicationUrl}}\n\nS pozdravem\n{{signature}}", new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc) },
                    { new Guid("a0000000-0000-0000-0000-00000000000f"), new[] { "campName", "amount", "currency", "refundReason", "organizerName", "organizerEmail", "organizerPhone", "signature", "applicationUrl", "parentApplicationUrl" }, "<!DOCTYPE html><html lang=\"cs\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1.0\"><title>{{campName}}</title></head><body style=\"margin:0;padding:0;background-color:#f4f5f7;font-family:Arial,Helvetica,sans-serif;\"><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" width=\"100%\" style=\"background-color:#f4f5f7;\"><tr><td align=\"center\" style=\"padding:24px 16px;\"><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" width=\"600\" style=\"max-width:600px;width:100%;background-color:#ffffff;border-radius:8px;overflow:hidden;\"><tr><td style=\"background-color:#1e3a5f;padding:24px 32px;text-align:center;\"><h1 style=\"margin:0;color:#ffffff;font-size:20px;font-weight:700;line-height:1.4;\">{{organizerName}}</h1></td></tr><tr><td style=\"padding:32px;color:#1a1a1a;font-size:15px;line-height:1.6;\"><p style=\"margin:0 0 16px 0;\">Dobrý den,</p><p style=\"margin:0 0 16px 0;\">oznamujeme Vám, že Vaše platba (<strong>{{campName}}</strong>) byla <strong>vrácena</strong>.</p><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" style=\"margin:0 0 16px 0;width:100%;border:1px solid #e5e7eb;border-radius:6px;overflow:hidden;\"><tr style=\"background-color:#fef2f2;\"><td style=\"padding:10px 16px;color:#6b7280;width:40%;\">Vrácená částka</td><td style=\"padding:10px 16px;font-weight:700;font-size:16px;\">{{amount}}&nbsp;{{currency}}</td></tr></table><p style=\"margin:0 0 16px 0;padding:12px 16px;background-color:#fef3c7;border-left:4px solid #f59e0b;border-radius:0 6px 6px 0;color:#92400e;\"><strong>Důvod vrácení:</strong> {{refundReason}}</p><p style=\"margin:0 0 16px 0;\">Pokud máte jakékoli dotazy, neváhejte nás kontaktovat.</p><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" style=\"margin:0 0 16px 0;\"><tr><td align=\"center\" style=\"background-color:#1e3a5f;border-radius:6px;\"><a href=\"{{parentApplicationUrl}}\" style=\"display:inline-block;padding:12px 24px;color:#ffffff;text-decoration:none;font-weight:600;font-size:14px;\">Zobrazit přihlášku</a></td></tr></table><p style=\"margin:0;\">S pozdravem</p></td></tr><tr><td style=\"padding:0 32px 28px 32px;\">{{signature}}</td></tr></table></td></tr></table></body></html>", "payment_refunded", new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc), true, "Vrácení platby", "Platba vrácena – {{campName}}", "Dobrý den,\n\noznamujeme Vám, že Vaše platba ({{campName}}) byla vrácena.\n\nVrácená částka: {{amount}} {{currency}}\nDůvod vrácení: {{refundReason}}\n\nPokud máte jakékoli dotazy, neváhejte nás kontaktovat.\n\nZobrazit přihlášku: {{parentApplicationUrl}}\n\nS pozdravem\n{{signature}}", new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc) },
                    { new Guid("a0000000-0000-0000-0000-000000000010"), new[] { "subject", "body", "organizerName", "organizerEmail", "organizerPhone", "signature" }, "<!DOCTYPE html><html lang=\"cs\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1.0\"><title>{{campName}}</title></head><body style=\"margin:0;padding:0;background-color:#f4f5f7;font-family:Arial,Helvetica,sans-serif;\"><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" width=\"100%\" style=\"background-color:#f4f5f7;\"><tr><td align=\"center\" style=\"padding:24px 16px;\"><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" width=\"600\" style=\"max-width:600px;width:100%;background-color:#ffffff;border-radius:8px;overflow:hidden;\"><tr><td style=\"background-color:#1e3a5f;padding:24px 32px;text-align:center;\"><h1 style=\"margin:0;color:#ffffff;font-size:20px;font-weight:700;line-height:1.4;\">{{organizerName}}</h1></td></tr><tr><td style=\"padding:32px;color:#1a1a1a;font-size:15px;line-height:1.6;\">{{body}}</td></tr><tr><td style=\"padding:0 32px 28px 32px;\">{{signature}}</td></tr></table></td></tr></table></body></html>", "bulk_email", new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc), true, "Hromadný e-mail", "{{subject}}", "{{body}}\n\nS pozdravem\n{{signature}}", new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc) },
                    { new Guid("a0000000-0000-0000-0000-000000000011"), new[] { "code", "verifyLink", "email", "validMinutes", "organizerName" }, "<!DOCTYPE html><html lang=\"cs\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1.0\"><title>Tabormat</title></head><body style=\"margin:0;padding:0;background-color:#f4f5f7;font-family:Arial,Helvetica,sans-serif;\"><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" width=\"100%\" style=\"background-color:#f4f5f7;\"><tr><td align=\"center\" style=\"padding:24px 16px;\"><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" width=\"600\" style=\"max-width:600px;width:100%;background-color:#ffffff;border-radius:8px;overflow:hidden;\"><tr><td style=\"background-color:#1e3a5f;padding:24px 32px;text-align:center;\"><h1 style=\"margin:0;color:#ffffff;font-size:20px;font-weight:700;line-height:1.4;\">{{organizerName}}</h1></td></tr><tr><td style=\"padding:32px;color:#1a1a1a;font-size:15px;line-height:1.6;\"><p style=\"margin:0 0 16px 0;\">Dobrý den,</p><p style=\"margin:0 0 16px 0;\">pro dokončení registrace účtu <strong>{{email}}</strong> zadejte na stránce registrace tento ověřovací kód:</p><p style=\"margin:0 0 16px 0;text-align:center;font-size:28px;font-weight:700;letter-spacing:6px;color:#1e3a5f;\">{{code}}</p><p style=\"margin:0 0 16px 0;\">Nebo klikněte na tlačítko, tím e-mail ověříte a přihlásíte se:</p><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" style=\"margin:0 auto 16px auto;\"><tr><td align=\"center\" style=\"background-color:#1e3a5f;border-radius:6px;\"><a href=\"{{verifyLink}}\" style=\"display:inline-block;padding:12px 24px;color:#ffffff;text-decoration:none;font-weight:600;font-size:14px;\">Ověřit e-mail a přihlásit se</a></td></tr></table><p style=\"margin:0 0 16px 0;padding:12px 16px;background-color:#fef3c7;border-left:4px solid #f59e0b;border-radius:0 6px 6px 0;color:#92400e;font-size:13px;\"><strong>Upozornění:</strong> Kód platí {{validMinutes}} minut. Potom si na stránce registrace nebo přihlášení pošlete nový.</p><p style=\"margin:0 0 8px 0;color:#6b7280;font-size:13px;\">Pokud jste se neregistrovali, e-mail ignorujte a kód nikam nezadávejte. Bez ověření se k účtu nikdo nepřihlásí.</p><p style=\"margin:0;\">S pozdravem</p></td></tr><tr><td style=\"background-color:#f8f9fa;padding:24px 32px;border-top:1px solid #e5e7eb;\"><p style=\"margin:0;color:#6b7280;font-size:13px;line-height:1.5;text-align:center;\">Tento e-mail byl odeslán automaticky systémem Tabormat.</p></td></tr></table></td></tr></table></body></html>", "email-verification", new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc), true, "Ověření e-mailu", "Tabormat – ověřte svůj e-mail", "Dobrý den,\n\npro dokončení registrace účtu {{email}} zadejte na stránce registrace tento ověřovací kód:\n\n{{code}}\n\nNebo otevřete tento odkaz, tím e-mail ověříte a přihlásíte se:\n{{verifyLink}}\n\nUpozornění: Kód platí {{validMinutes}} minut. Potom si na stránce registrace nebo přihlášení pošlete nový.\n\nPokud jste se neregistrovali, e-mail ignorujte a kód nikam nezadávejte. Bez ověření se k účtu nikdo nepřihlásí.\n\nS pozdravem\nTabormat", new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc) },
                    { new Guid("a0000000-0000-0000-0000-000000000012"), new[] { "email", "loginLink", "forgotPasswordLink", "organizerName" }, "<!DOCTYPE html><html lang=\"cs\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1.0\"><title>Tabormat</title></head><body style=\"margin:0;padding:0;background-color:#f4f5f7;font-family:Arial,Helvetica,sans-serif;\"><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" width=\"100%\" style=\"background-color:#f4f5f7;\"><tr><td align=\"center\" style=\"padding:24px 16px;\"><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" width=\"600\" style=\"max-width:600px;width:100%;background-color:#ffffff;border-radius:8px;overflow:hidden;\"><tr><td style=\"background-color:#1e3a5f;padding:24px 32px;text-align:center;\"><h1 style=\"margin:0;color:#ffffff;font-size:20px;font-weight:700;line-height:1.4;\">{{organizerName}}</h1></td></tr><tr><td style=\"padding:32px;color:#1a1a1a;font-size:15px;line-height:1.6;\"><p style=\"margin:0 0 16px 0;\">Dobrý den,</p><p style=\"margin:0 0 16px 0;\">někdo, pravděpodobně vy, se právě registroval s adresou <strong>{{email}}</strong>. Účet s touto adresou už máte, nový proto nevznikl.</p><p style=\"margin:0 0 16px 0;\">Přihlaste se ke svému účtu:</p><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" style=\"margin:0 auto 16px auto;\"><tr><td align=\"center\" style=\"background-color:#1e3a5f;border-radius:6px;\"><a href=\"{{loginLink}}\" style=\"display:inline-block;padding:12px 24px;color:#ffffff;text-decoration:none;font-weight:600;font-size:14px;\">Přihlásit se</a></td></tr></table><p style=\"margin:0 0 16px 0;\">Heslo si nepamatujete? Nastavte si nové: <a href=\"{{forgotPasswordLink}}\" style=\"color:#1e3a5f;\">Zapomenuté heslo</a>.</p><p style=\"margin:0 0 8px 0;color:#6b7280;font-size:13px;\">Pokud jste se neregistrovali, e-mail ignorujte. Váš účet ani heslo se nezměnily.</p><p style=\"margin:0;\">S pozdravem</p></td></tr><tr><td style=\"background-color:#f8f9fa;padding:24px 32px;border-top:1px solid #e5e7eb;\"><p style=\"margin:0;color:#6b7280;font-size:13px;line-height:1.5;text-align:center;\">Tento e-mail byl odeslán automaticky systémem Tabormat.</p></td></tr></table></td></tr></table></body></html>", "registration-existing-account", new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc), true, "Registrace existujícího účtu", "Tabormat – účet s tímto e-mailem už máte", "Dobrý den,\n\nněkdo, pravděpodobně vy, se právě registroval s adresou {{email}}. Účet s touto adresou už máte, nový proto nevznikl.\n\nPřihlaste se ke svému účtu:\n{{loginLink}}\n\nHeslo si nepamatujete? Nastavte si nové:\n{{forgotPasswordLink}}\n\nPokud jste se neregistrovali, e-mail ignorujte. Váš účet ani heslo se nezměnily.\n\nS pozdravem\nTabormat", new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc) },
                    { new Guid("a0000000-0000-0000-0000-000000000013"), new[] { "organizerName", "unreadCount", "inboxUrl", "settingsUrl" }, "<!DOCTYPE html><html lang=\"cs\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1.0\"><title>Tabormat</title></head><body style=\"margin:0;padding:0;background-color:#f4f5f7;font-family:Arial,Helvetica,sans-serif;\"><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" width=\"100%\" style=\"background-color:#f4f5f7;\"><tr><td align=\"center\" style=\"padding:24px 16px;\"><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" width=\"600\" style=\"max-width:600px;width:100%;background-color:#ffffff;border-radius:8px;overflow:hidden;\"><tr><td style=\"background-color:#1e3a5f;padding:24px 32px;text-align:center;\"><h1 style=\"margin:0;color:#ffffff;font-size:20px;font-weight:700;line-height:1.4;\">{{organizerName}}</h1></td></tr><tr><td style=\"padding:32px;color:#1a1a1a;font-size:15px;line-height:1.6;\"><p style=\"margin:0 0 16px 0;\">Dobrý den,</p><p style=\"margin:0 0 16px 0;\">do schránky pořadatele <strong>{{organizerName}}</strong> v Tabormatu přišla nová pošta. Nepřečtených zpráv: <strong>{{unreadCount}}</strong>.</p><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" style=\"margin:0 auto 16px auto;\"><tr><td align=\"center\" style=\"background-color:#1e3a5f;border-radius:6px;\"><a href=\"{{inboxUrl}}\" style=\"display:inline-block;padding:12px 24px;color:#ffffff;text-decoration:none;font-weight:600;font-size:14px;\">Otevřít schránku</a></td></tr></table><p style=\"margin:0 0 8px 0;color:#6b7280;font-size:13px;\">Obsah zpráv e-mailem neposíláme. Upozornění chodí nejvýš jednou za 30 minut a vypnete ho v <a href=\"{{settingsUrl}}\" style=\"color:#1e3a5f;\">nastavení pošty</a>.</p><p style=\"margin:0;\">S pozdravem</p></td></tr><tr><td style=\"background-color:#f8f9fa;padding:24px 32px;border-top:1px solid #e5e7eb;\"><p style=\"margin:0;color:#6b7280;font-size:13px;line-height:1.5;text-align:center;\">Tento e-mail byl odeslán automaticky systémem Tabormat.</p></td></tr></table></td></tr></table></body></html>", "inbox_new_mail_organizer", new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc), true, "Nová pošta ve schránce pořadatele", "Tabormat – ve schránce je nová pošta", "Dobrý den,\n\ndo schránky pořadatele {{organizerName}} v Tabormatu přišla nová pošta. Nepřečtených zpráv: {{unreadCount}}.\n\nOtevřít schránku:\n{{inboxUrl}}\n\nObsah zpráv e-mailem neposíláme. Upozornění chodí nejvýš jednou za 30 minut a vypnete ho v nastavení pošty:\n{{settingsUrl}}\n\nS pozdravem\nTabormat", new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc) },
                    { new Guid("a0000000-0000-0000-0000-000000000014"), new[] { "organizerName", "failureTitle", "failureAdvice", "settingsUrl" }, "<!DOCTYPE html><html lang=\"cs\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1.0\"><title>Tabormat</title></head><body style=\"margin:0;padding:0;background-color:#f4f5f7;font-family:Arial,Helvetica,sans-serif;\"><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" width=\"100%\" style=\"background-color:#f4f5f7;\"><tr><td align=\"center\" style=\"padding:24px 16px;\"><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" width=\"600\" style=\"max-width:600px;width:100%;background-color:#ffffff;border-radius:8px;overflow:hidden;\"><tr><td style=\"background-color:#1e3a5f;padding:24px 32px;text-align:center;\"><h1 style=\"margin:0;color:#ffffff;font-size:20px;font-weight:700;line-height:1.4;\">{{organizerName}}</h1></td></tr><tr><td style=\"padding:32px;color:#1a1a1a;font-size:15px;line-height:1.6;\"><p style=\"margin:0 0 16px 0;\">Dobrý den,</p><p style=\"margin:0 0 16px 0;\">Tabormat vypnul stahování pošty z vaší vlastní schránky u pořadatele <strong>{{organizerName}}</strong>, protože stahování opakovaně po sobě selhalo. Poslední chyba: <strong>{{failureTitle}}</strong>.</p><p style=\"margin:0 0 16px 0;\">{{failureAdvice}}</p><p style=\"margin:0 0 16px 0;\">Dokud stahování nezapnete znovu, nová pošta z této schránky se v Tabormatu neobjeví.</p><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" style=\"margin:0 auto 16px auto;\"><tr><td align=\"center\" style=\"background-color:#1e3a5f;border-radius:6px;\"><a href=\"{{settingsUrl}}\" style=\"display:inline-block;padding:12px 24px;color:#ffffff;text-decoration:none;font-weight:600;font-size:14px;\">Otevřít nastavení pošty</a></td></tr></table><p style=\"margin:0 0 8px 0;color:#6b7280;font-size:13px;\">Po opravě zapněte stahování tlačítkem „Zapnout stahování znovu“. Přihlašovací údaje ani obsah schránky e-mailem neposíláme a tento e-mail chodí jen jednou, když stahování vypneme.</p><p style=\"margin:0;\">S pozdravem</p></td></tr><tr><td style=\"background-color:#f8f9fa;padding:24px 32px;border-top:1px solid #e5e7eb;\"><p style=\"margin:0;color:#6b7280;font-size:13px;line-height:1.5;text-align:center;\">Tento e-mail byl odeslán automaticky systémem Tabormat.</p></td></tr></table></td></tr></table></body></html>", "mailbox_download_disabled_organizer", new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc), true, "Vypnuté stahování pošty ze schránky pořadatele", "Tabormat – vypnuli jsme stahování pošty z vaší schránky", "Dobrý den,\n\nTabormat vypnul stahování pošty z vaší vlastní schránky u pořadatele {{organizerName}}, protože stahování opakovaně po sobě selhalo. Poslední chyba: {{failureTitle}}.\n\n{{failureAdvice}}\n\nDokud stahování nezapnete znovu, nová pošta z této schránky se v Tabormatu neobjeví.\n\nOtevřít nastavení pošty:\n{{settingsUrl}}\n\nPo opravě zapněte stahování tlačítkem „Zapnout stahování znovu“. Přihlašovací údaje ani obsah schránky e-mailem neposíláme a tento e-mail chodí jen jednou, když stahování vypneme.\n\nS pozdravem\nTabormat", new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc) },
                    { new Guid("a0000000-0000-0000-0000-000000000015"), new[] { "clientName", "access", "connectedAt", "verified", "source", "returnHost", "validUntil", "manageUrl", "organizerName" }, "<!DOCTYPE html><html lang=\"cs\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1.0\"><title>Tabormat</title></head><body style=\"margin:0;padding:0;background-color:#f4f5f7;font-family:Arial,Helvetica,sans-serif;\"><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" width=\"100%\" style=\"background-color:#f4f5f7;\"><tr><td align=\"center\" style=\"padding:24px 16px;\"><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" width=\"600\" style=\"max-width:600px;width:100%;background-color:#ffffff;border-radius:8px;overflow:hidden;\"><tr><td style=\"background-color:#1e3a5f;padding:24px 32px;text-align:center;\"><h1 style=\"margin:0;color:#ffffff;font-size:20px;font-weight:700;line-height:1.4;\">{{organizerName}}</h1></td></tr><tr><td style=\"padding:32px;color:#1a1a1a;font-size:15px;line-height:1.6;\"><p style=\"margin:0 0 16px 0;\">Dobrý den,</p><p style=\"margin:0 0 16px 0;\">k vašemu účtu v Tabormatu se připojila AI aplikace <strong>{{clientName}}</strong> s oprávněním <strong>{{access}}</strong> ({{connectedAt}}).</p><p style=\"margin:0 0 16px 0;\">O aplikaci víme: je <strong>{{verified}}</strong> a {{source}}. Po vašem souhlasu se vrátila na <strong>{{returnHost}}</strong>. Připojení platí do <strong>{{validUntil}}</strong>, pak je třeba aplikaci připojit znovu.</p><p style=\"margin:0 0 16px 0;\">Aplikace může s vaším účtem pracovat v rozsahu tohoto oprávnění, dokud ji neodpojíte.</p><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" style=\"margin:0 auto 16px auto;\"><tr><td align=\"center\" style=\"background-color:#1e3a5f;border-radius:6px;\"><a href=\"{{manageUrl}}\" style=\"display:inline-block;padding:12px 24px;color:#ffffff;text-decoration:none;font-weight:600;font-size:14px;\">Zobrazit připojené aplikace</a></td></tr></table><p style=\"margin:0 0 8px 0;color:#6b7280;font-size:13px;\">Pokud jste aplikaci nepřipojili vy, odpojte ji hned v přehledu připojených aplikací a změňte si heslo (změna hesla odpojí všechny aplikace). Tento e-mail chodí při každém novém připojení.</p><p style=\"margin:0;\">S pozdravem</p></td></tr><tr><td style=\"background-color:#f8f9fa;padding:24px 32px;border-top:1px solid #e5e7eb;\"><p style=\"margin:0;color:#6b7280;font-size:13px;line-height:1.5;text-align:center;\">Tento e-mail byl odeslán automaticky systémem Tabormat.</p></td></tr></table></td></tr></table></body></html>", "mcp_connection_created", new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc), true, "Nová připojená AI aplikace", "Tabormat – k vašemu účtu se připojila AI aplikace", "Dobrý den,\n\nk vašemu účtu v Tabormatu se připojila AI aplikace {{clientName}} s oprávněním {{access}} ({{connectedAt}}).\n\nO aplikaci víme: je {{verified}} a {{source}}. Po vašem souhlasu se vrátila na {{returnHost}}. Připojení platí do {{validUntil}}, pak je třeba aplikaci připojit znovu.\n\nAplikace může s vaším účtem pracovat v rozsahu tohoto oprávnění, dokud ji neodpojíte.\n\nZobrazit připojené aplikace:\n{{manageUrl}}\n\nPokud jste aplikaci nepřipojili vy, odpojte ji hned v přehledu připojených aplikací a změňte si heslo (změna hesla odpojí všechny aplikace). Tento e-mail chodí při každém novém připojení.\n\nS pozdravem\nTabormat", new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc) },
                    { new Guid("a0000000-0000-0000-0000-000000000016"), new[] { "clientName", "pendingCount", "proposalsUrl", "organizerName" }, "<!DOCTYPE html><html lang=\"cs\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1.0\"><title>Tabormat</title></head><body style=\"margin:0;padding:0;background-color:#f4f5f7;font-family:Arial,Helvetica,sans-serif;\"><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" width=\"100%\" style=\"background-color:#f4f5f7;\"><tr><td align=\"center\" style=\"padding:24px 16px;\"><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" width=\"600\" style=\"max-width:600px;width:100%;background-color:#ffffff;border-radius:8px;overflow:hidden;\"><tr><td style=\"background-color:#1e3a5f;padding:24px 32px;text-align:center;\"><h1 style=\"margin:0;color:#ffffff;font-size:20px;font-weight:700;line-height:1.4;\">{{organizerName}}</h1></td></tr><tr><td style=\"padding:32px;color:#1a1a1a;font-size:15px;line-height:1.6;\"><p style=\"margin:0 0 16px 0;\">Dobrý den,</p><p style=\"margin:0 0 16px 0;\">AI aplikace <strong>{{clientName}}</strong> navrhla změnu v Tabormatu. Návrhů, které čekají na vaše rozhodnutí: <strong>{{pendingCount}}</strong>.</p><p style=\"margin:0 0 16px 0;\">Nic se nezměnilo a nezmění, dokud návrh sami nepoužijete. Najdete ho v aplikaci s rozdílem oproti současnému stavu; můžete ho použít, nebo zahodit.</p><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" style=\"margin:0 auto 16px auto;\"><tr><td align=\"center\" style=\"background-color:#1e3a5f;border-radius:6px;\"><a href=\"{{proposalsUrl}}\" style=\"display:inline-block;padding:12px 24px;color:#ffffff;text-decoration:none;font-weight:600;font-size:14px;\">Zobrazit návrhy</a></td></tr></table><p style=\"margin:0 0 8px 0;color:#6b7280;font-size:13px;\">Text návrhu e-mailem neposíláme. Upozornění chodí nejvýš jednou za čtvrt hodiny.</p><p style=\"margin:0;\">S pozdravem</p></td></tr><tr><td style=\"background-color:#f8f9fa;padding:24px 32px;border-top:1px solid #e5e7eb;\"><p style=\"margin:0;color:#6b7280;font-size:13px;line-height:1.5;text-align:center;\">Tento e-mail byl odeslán automaticky systémem Tabormat.</p></td></tr></table></td></tr></table></body></html>", "mcp_proposal_created", new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc), true, "Návrh od AI asistenta čeká na rozhodnutí", "Tabormat – AI asistent navrhla změnu", "Dobrý den,\n\nAI aplikace {{clientName}} navrhla změnu v Tabormatu. Návrhů, které čekají na vaše rozhodnutí: {{pendingCount}}.\n\nNic se nezměnilo a nezmění, dokud návrh sami nepoužijete. Najdete ho v aplikaci s rozdílem oproti současnému stavu; můžete ho použít, nebo zahodit.\n\nZobrazit návrhy:\n{{proposalsUrl}}\n\nText návrhu e-mailem neposíláme. Upozornění chodí nejvýš jednou za čtvrt hodiny.\n\nS pozdravem\nTabormat", new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc) },
                    { new Guid("a0000000-0000-0000-0000-000000000040"), new[] { "childName", "childSurname", "campName", "campTerm", "campStartDate", "campEndDate", "waitlistPosition", "organizerName", "organizerEmail", "organizerPhone", "signature", "applicationUrl", "parentApplicationUrl" }, "<!DOCTYPE html><html lang=\"cs\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1.0\"><title>{{campName}}</title></head><body style=\"margin:0;padding:0;background-color:#f4f5f7;font-family:Arial,Helvetica,sans-serif;\"><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" width=\"100%\" style=\"background-color:#f4f5f7;\"><tr><td align=\"center\" style=\"padding:24px 16px;\"><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" width=\"600\" style=\"max-width:600px;width:100%;background-color:#ffffff;border-radius:8px;overflow:hidden;\"><tr><td style=\"background-color:#1e3a5f;padding:24px 32px;text-align:center;\"><h1 style=\"margin:0;color:#ffffff;font-size:20px;font-weight:700;line-height:1.4;\">{{organizerName}}</h1></td></tr><tr><td style=\"padding:32px;color:#1a1a1a;font-size:15px;line-height:1.6;\"><p style=\"margin:0 0 16px 0;\">Dobrý den,</p><p style=\"margin:0 0 16px 0;\">přihláška dítěte <strong>{{childName}} {{childSurname}}</strong> (<strong>{{campName}}</strong>, {{campTerm}}) byla přijata, ale všechna místa jsou zatím obsazená, nebo na volná čekají dřívější náhradníci. Zařadili jsme Vás mezi <strong>náhradníky</strong>.</p><p style=\"margin:0 0 16px 0;padding:12px 16px;background-color:#eff6ff;border-left:4px solid #3b82f6;border-radius:0 6px 6px 0;color:#1e3a8a;\"><strong>Vaše pořadí: {{waitlistPosition}}</strong></p><p style=\"margin:0 0 16px 0;\">Náhradník místo nedrží. Uvolní-li se místo, pořadatel Vám ho nabídne e-mailem a bude pro Vás po uvedenou dobu rezervované; stačí ho přijmout v přihlášce. Pořadí i stav přihlášky můžete kdykoli zkontrolovat kliknutím na tlačítko níže. Nechcete-li už čekat, přihlášku tam můžete zrušit.</p><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" style=\"margin:0 0 16px 0;\"><tr><td align=\"center\" style=\"background-color:#1e3a5f;border-radius:6px;\"><a href=\"{{parentApplicationUrl}}\" style=\"display:inline-block;padding:12px 24px;color:#ffffff;text-decoration:none;font-weight:600;font-size:14px;\">Zobrazit přihlášku</a></td></tr></table><p style=\"margin:0 0 4px 0;\">Děkujeme za trpělivost.</p><p style=\"margin:0;\">S pozdravem</p></td></tr><tr><td style=\"padding:0 32px 28px 32px;\">{{signature}}</td></tr></table></td></tr></table></body></html>", "application_waitlisted", new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc), true, "Přihláška náhradníka", "Jste náhradník – {{campName}}", "Dobrý den,\n\npřihláška dítěte {{childName}} {{childSurname}} ({{campName}}, {{campTerm}}) byla přijata, ale všechna místa jsou zatím obsazená, nebo na volná čekají dřívější náhradníci. Zařadili jsme Vás mezi náhradníky.\n\nVaše pořadí: {{waitlistPosition}}\n\nNáhradník místo nedrží. Uvolní-li se místo, pořadatel Vám ho nabídne e-mailem a bude pro Vás po uvedenou dobu rezervované; stačí ho přijmout v přihlášce. Pořadí i stav přihlášky můžete kdykoli zkontrolovat na:\n{{parentApplicationUrl}}\nNechcete-li už čekat, přihlášku tam můžete zrušit.\n\nDěkujeme za trpělivost.\n\nS pozdravem\n{{signature}}", new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc) },
                    { new Guid("a0000000-0000-0000-0000-000000000041"), new[] { "childName", "childSurname", "campName", "campTerm", "campStartDate", "campEndDate", "offerValidUntil", "organizerName", "organizerEmail", "organizerPhone", "signature", "applicationUrl", "parentApplicationUrl" }, "<!DOCTYPE html><html lang=\"cs\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1.0\"><title>{{campName}}</title></head><body style=\"margin:0;padding:0;background-color:#f4f5f7;font-family:Arial,Helvetica,sans-serif;\"><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" width=\"100%\" style=\"background-color:#f4f5f7;\"><tr><td align=\"center\" style=\"padding:24px 16px;\"><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" width=\"600\" style=\"max-width:600px;width:100%;background-color:#ffffff;border-radius:8px;overflow:hidden;\"><tr><td style=\"background-color:#1e3a5f;padding:24px 32px;text-align:center;\"><h1 style=\"margin:0;color:#ffffff;font-size:20px;font-weight:700;line-height:1.4;\">{{organizerName}}</h1></td></tr><tr><td style=\"padding:32px;color:#1a1a1a;font-size:15px;line-height:1.6;\"><p style=\"margin:0 0 16px 0;\">Dobrý den,</p><p style=\"margin:0 0 16px 0;\">uvolnilo se místo a pořadatel Vám ho nabízí pro dítě <strong>{{childName}} {{childSurname}}</strong> (<strong>{{campName}}</strong>, {{campTerm}}).</p><p style=\"margin:0 0 16px 0;padding:12px 16px;background-color:#f0fdf4;border-left:4px solid #16a34a;border-radius:0 6px 6px 0;color:#166534;\"><strong>Místo je pro Vás rezervované do {{offerValidUntil}}.</strong></p><p style=\"margin:0 0 16px 0;\">Místo přijměte, nebo odmítněte v přihlášce (tlačítko níže). Po přijetí pokračuje přihláška jako každá jiná a pořadatel ji schválí. Neodpovíte-li do uvedeného času, nabídka propadne a místo může dostat další náhradník.</p><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" style=\"margin:0 0 16px 0;\"><tr><td align=\"center\" style=\"background-color:#1e3a5f;border-radius:6px;\"><a href=\"{{parentApplicationUrl}}\" style=\"display:inline-block;padding:12px 24px;color:#ffffff;text-decoration:none;font-weight:600;font-size:14px;\">Odpovědět na nabídku</a></td></tr></table><p style=\"margin:0 0 4px 0;\">Těšíme se na Vaši odpověď.</p><p style=\"margin:0;\">S pozdravem</p></td></tr><tr><td style=\"padding:0 32px 28px 32px;\">{{signature}}</td></tr></table></td></tr></table></body></html>", "waitlist_offer", new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc), true, "Nabídka místa náhradníkovi", "Nabízíme Vám místo – {{campName}}", "Dobrý den,\n\nuvolnilo se místo a pořadatel Vám ho nabízí pro dítě {{childName}} {{childSurname}} ({{campName}}, {{campTerm}}).\n\nMísto je pro Vás rezervované do {{offerValidUntil}}.\n\nMísto přijměte, nebo odmítněte v přihlášce:\n{{parentApplicationUrl}}\nPo přijetí pokračuje přihláška jako každá jiná a pořadatel ji schválí. Neodpovíte-li do uvedeného času, nabídka propadne a místo může dostat další náhradník.\n\nTěšíme se na Vaši odpověď.\n\nS pozdravem\n{{signature}}", new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc) },
                    { new Guid("a0000000-0000-0000-0000-000000000050"), new[] { "childName", "childSurname", "campName", "documentName", "organizerName", "organizerEmail", "organizerPhone", "signature", "applicationUrl", "parentApplicationUrl" }, "<!DOCTYPE html><html lang=\"cs\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1.0\"><title>{{campName}}</title></head><body style=\"margin:0;padding:0;background-color:#f4f5f7;font-family:Arial,Helvetica,sans-serif;\"><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" width=\"100%\" style=\"background-color:#f4f5f7;\"><tr><td align=\"center\" style=\"padding:24px 16px;\"><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" width=\"600\" style=\"max-width:600px;width:100%;background-color:#ffffff;border-radius:8px;overflow:hidden;\"><tr><td style=\"background-color:#1e3a5f;padding:24px 32px;text-align:center;\"><h1 style=\"margin:0;color:#ffffff;font-size:20px;font-weight:700;line-height:1.4;\">{{organizerName}}</h1></td></tr><tr><td style=\"padding:32px;color:#1a1a1a;font-size:15px;line-height:1.6;\"><p style=\"margin:0 0 16px 0;\">Dobrý den,</p><p style=\"margin:0 0 16px 0;\">potvrzujeme, že jsme přijali dokument &bdquo;<strong>{{documentName}}</strong>&ldquo; k přihlášce dítěte <strong>{{childName}} {{childSurname}}</strong> (<strong>{{campName}}</strong>).</p><p style=\"margin:0 0 16px 0;\">Teď ho zkontrolujeme a dáme Vám vědět, jestli je v pořádku. Zatím není třeba nic dalšího dělat.</p><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" style=\"margin:0 0 16px 0;\"><tr><td align=\"center\" style=\"background-color:#1e3a5f;border-radius:6px;\"><a href=\"{{parentApplicationUrl}}\" style=\"display:inline-block;padding:12px 24px;color:#ffffff;text-decoration:none;font-weight:600;font-size:14px;\">Zobrazit přihlášku</a></td></tr></table><p style=\"margin:0;\">S pozdravem</p></td></tr><tr><td style=\"padding:0 32px 28px 32px;\">{{signature}}</td></tr></table></td></tr></table></body></html>", "document_received", new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc), true, "Přijetí dokumentu", "Dokument přijat – {{documentName}} ({{campName}})", "Dobrý den,\n\npotvrzujeme, že jsme přijali dokument \"{{documentName}}\" k přihlášce dítěte {{childName}} {{childSurname}} ({{campName}}).\n\nTeď ho zkontrolujeme a dáme Vám vědět, jestli je v pořádku. Zatím není třeba nic dalšího dělat.\n\nZobrazit přihlášku: {{parentApplicationUrl}}\n\nS pozdravem\n{{signature}}", new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc) },
                    { new Guid("a0000000-0000-0000-0000-000000000051"), new[] { "childName", "guardianName", "campName", "campTerm", "missingItems", "organizerName", "organizerEmail", "organizerPhone", "signature", "parentApplicationUrl" }, "<!DOCTYPE html><html lang=\"cs\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1.0\"><title>{{campName}}</title></head><body style=\"margin:0;padding:0;background-color:#f4f5f7;font-family:Arial,Helvetica,sans-serif;\"><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" width=\"100%\" style=\"background-color:#f4f5f7;\"><tr><td align=\"center\" style=\"padding:24px 16px;\"><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" width=\"600\" style=\"max-width:600px;width:100%;background-color:#ffffff;border-radius:8px;overflow:hidden;\"><tr><td style=\"background-color:#1e3a5f;padding:24px 32px;text-align:center;\"><h1 style=\"margin:0;color:#ffffff;font-size:20px;font-weight:700;line-height:1.4;\">{{organizerName}}</h1></td></tr><tr><td style=\"padding:32px;color:#1a1a1a;font-size:15px;line-height:1.6;\"><p style=\"margin:0 0 16px 0;\">Dobrý den,</p><p style=\"margin:0 0 16px 0;\">k přihlášce nám ještě chybí dokumenty. Akce: <strong>{{campName}}</strong> ({{campTerm}}), dítě: <strong>{{childName}}</strong>.</p><p style=\"margin:0 0 16px 0;padding:12px 16px;background-color:#fef3c7;border-left:4px solid #f59e0b;border-radius:0 6px 6px 0;color:#92400e;\">{{missingItems}}</p><p style=\"margin:0 0 16px 0;\">Prosíme, nahrajte je co nejdříve v přihlášce, abychom ji mohli zpracovat.</p><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" style=\"margin:0 0 16px 0;\"><tr><td align=\"center\" style=\"background-color:#1e3a5f;border-radius:6px;\"><a href=\"{{parentApplicationUrl}}\" style=\"display:inline-block;padding:12px 24px;color:#ffffff;text-decoration:none;font-weight:600;font-size:14px;\">Zobrazit přihlášku</a></td></tr></table><p style=\"margin:0;\">S pozdravem</p></td></tr><tr><td style=\"padding:0 32px 28px 32px;\">{{signature}}</td></tr></table></td></tr></table></body></html>", "document_missing_reminder", new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc), true, "Urgence chybějícího dokumentu", "Chybí dokumenty k přihlášce – {{campName}}", "Dobrý den,\n\nk přihlášce nám ještě chybí dokumenty. Akce: {{campName}} ({{campTerm}}), dítě: {{childName}}.\n\n{{missingItems}}\n\nProsíme, nahrajte je co nejdříve v přihlášce, abychom ji mohli zpracovat.\n\nZobrazit přihlášku: {{parentApplicationUrl}}\n\nS pozdravem\n{{signature}}", new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc) }
                });

            migrationBuilder.InsertData(
                table: "HealthInsuranceCompanies",
                columns: new[] { "Id", "Code", "IsActive", "Name" },
                values: new object[,]
                {
                    { new Guid("b0000000-0000-0000-0000-000000000001"), "111", true, "VZP" },
                    { new Guid("b0000000-0000-0000-0000-000000000002"), "201", true, "VOZP" },
                    { new Guid("b0000000-0000-0000-0000-000000000003"), "205", true, "ČPZP" },
                    { new Guid("b0000000-0000-0000-0000-000000000004"), "207", true, "OZP" },
                    { new Guid("b0000000-0000-0000-0000-000000000005"), "209", true, "ZPŠ" },
                    { new Guid("b0000000-0000-0000-0000-000000000006"), "211", true, "ZPMV" },
                    { new Guid("b0000000-0000-0000-0000-000000000007"), "213", true, "RBP" }
                });

            migrationBuilder.InsertData(
                table: "LegalTextDetails",
                columns: new[] { "Id", "EmailServiceProviderName", "HostingProviderName", "UpdatedAt" },
                values: new object[] { new Guid("a0000000-0000-0000-0000-000000000001"), null, null, new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc) });

            migrationBuilder.CreateIndex(
                name: "IX_ApplicationChangeLogs_ApplicationId_ChangedAt",
                table: "ApplicationChangeLogs",
                columns: new[] { "ApplicationId", "ChangedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_ApplicationChangeLogs_NotifiedAt",
                table: "ApplicationChangeLogs",
                column: "NotifiedAt");

            migrationBuilder.CreateIndex(
                name: "IX_ApplicationChangeRequests_ApplicationId_Status",
                table: "ApplicationChangeRequests",
                columns: new[] { "ApplicationId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_ApplicationChangeRequests_Status",
                table: "ApplicationChangeRequests",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "IX_ApplicationConsents_ApplicationId",
                table: "ApplicationConsents",
                column: "ApplicationId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ApplicationDocuments_ApplicationId",
                table: "ApplicationDocuments",
                column: "ApplicationId");

            migrationBuilder.CreateIndex(
                name: "IX_ApplicationDocuments_RequiredDocumentId",
                table: "ApplicationDocuments",
                column: "RequiredDocumentId");

            migrationBuilder.CreateIndex(
                name: "IX_ApplicationDocuments_ReusedFromDocumentId",
                table: "ApplicationDocuments",
                column: "ReusedFromDocumentId");

            migrationBuilder.CreateIndex(
                name: "IX_ApplicationDocuments_ReviewedByUserId",
                table: "ApplicationDocuments",
                column: "ReviewedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ApplicationDocuments_Status",
                table: "ApplicationDocuments",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "IX_ApplicationDocuments_UploadedByUserId",
                table: "ApplicationDocuments",
                column: "UploadedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ApplicationDocuments_ValidityAcceptedByUserId",
                table: "ApplicationDocuments",
                column: "ValidityAcceptedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ApplicationEmailLogs_ApplicationId",
                table: "ApplicationEmailLogs",
                column: "ApplicationId");

            migrationBuilder.CreateIndex(
                name: "IX_ApplicationEmailLogs_EmailMessageId",
                table: "ApplicationEmailLogs",
                column: "EmailMessageId");

            migrationBuilder.CreateIndex(
                name: "IX_ApplicationEmailLogs_ProviderMessageId",
                table: "ApplicationEmailLogs",
                column: "ProviderMessageId");

            migrationBuilder.CreateIndex(
                name: "IX_ApplicationEmailLogs_SentAt",
                table: "ApplicationEmailLogs",
                column: "SentAt");

            migrationBuilder.CreateIndex(
                name: "IX_ApplicationEmailLogs_SentByUserId",
                table: "ApplicationEmailLogs",
                column: "SentByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ApplicationFiles_ApplicationId_CreatedAt",
                table: "ApplicationFiles",
                columns: new[] { "ApplicationId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_ApplicationFiles_SourceInboundEmailId",
                table: "ApplicationFiles",
                column: "SourceInboundEmailId");

            migrationBuilder.CreateIndex(
                name: "IX_ApplicationFiles_UploadedByUserId",
                table: "ApplicationFiles",
                column: "UploadedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ApplicationLogistics_ApplicationId",
                table: "ApplicationLogistics",
                column: "ApplicationId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ApplicationLogistics_OutboundOptionId",
                table: "ApplicationLogistics",
                column: "OutboundOptionId");

            migrationBuilder.CreateIndex(
                name: "IX_ApplicationLogistics_ReturnOptionId",
                table: "ApplicationLogistics",
                column: "ReturnOptionId");

            migrationBuilder.CreateIndex(
                name: "IX_Applications_CampId",
                table: "Applications",
                column: "CampId");

            migrationBuilder.CreateIndex(
                name: "IX_Applications_ParentId",
                table: "Applications",
                column: "ParentId");

            migrationBuilder.CreateIndex(
                name: "IX_AuthorizedPickupPersons_ApplicationLogisticsId",
                table: "AuthorizedPickupPersons",
                column: "ApplicationLogisticsId");

            migrationBuilder.CreateIndex(
                name: "IX_CampEmailTemplates_CampId_EmailTemplateId",
                table: "CampEmailTemplates",
                columns: new[] { "CampId", "EmailTemplateId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CampEmailTemplates_EmailTemplateId",
                table: "CampEmailTemplates",
                column: "EmailTemplateId");

            migrationBuilder.CreateIndex(
                name: "IX_CampRequiredDocuments_CampId",
                table: "CampRequiredDocuments",
                column: "CampId");

            migrationBuilder.CreateIndex(
                name: "IX_Camps_OrganizerId",
                table: "Camps",
                column: "OrganizerId");

            migrationBuilder.CreateIndex(
                name: "IX_CampTransportOptions_CampId_Direction_Time",
                table: "CampTransportOptions",
                columns: new[] { "CampId", "Direction", "Time" });

            migrationBuilder.CreateIndex(
                name: "IX_ChildInfos_ApplicationId",
                table: "ChildInfos",
                column: "ApplicationId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CustomFieldOptions_CustomFieldId_SortOrder",
                table: "CustomFieldOptions",
                columns: new[] { "CustomFieldId", "SortOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_CustomFields_CampId_SortOrder",
                table: "CustomFields",
                columns: new[] { "CampId", "SortOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_CustomFieldValues_ApplicationId_CustomFieldId",
                table: "CustomFieldValues",
                columns: new[] { "ApplicationId", "CustomFieldId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CustomFieldValues_CustomFieldId",
                table: "CustomFieldValues",
                column: "CustomFieldId");

            migrationBuilder.CreateIndex(
                name: "IX_EmailOutboxAttachmentSets_CreatedAt",
                table: "EmailOutboxAttachmentSets",
                column: "CreatedAt");

            migrationBuilder.CreateIndex(
                name: "IX_EmailOutboxMessages_AttachmentSetId",
                table: "EmailOutboxMessages",
                column: "AttachmentSetId");

            migrationBuilder.CreateIndex(
                name: "IX_EmailOutboxMessages_NextAttemptAt",
                table: "EmailOutboxMessages",
                column: "NextAttemptAt");

            migrationBuilder.CreateIndex(
                name: "IX_EmailOutboxMessages_OrganizerId",
                table: "EmailOutboxMessages",
                column: "OrganizerId",
                filter: "\"AwaitsMailSetup\"");

            migrationBuilder.CreateIndex(
                name: "IX_EmailSendLogs_CampId",
                table: "EmailSendLogs",
                column: "CampId");

            migrationBuilder.CreateIndex(
                name: "IX_EmailSendLogs_EmailTemplateId",
                table: "EmailSendLogs",
                column: "EmailTemplateId");

            migrationBuilder.CreateIndex(
                name: "IX_EmailSendLogs_SentByUserId",
                table: "EmailSendLogs",
                column: "SentByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_EmailTemplates_Code",
                table: "EmailTemplates",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_EmailVerificationCodes_UserId_CreatedAt",
                table: "EmailVerificationCodes",
                columns: new[] { "UserId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_HealthInsuranceCompanies_Code",
                table: "HealthInsuranceCompanies",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_InboundEmailAttachments_InboundEmailId_PartIndex",
                table: "InboundEmailAttachments",
                columns: new[] { "InboundEmailId", "PartIndex" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_InboundEmailReplies_EmailMessageId",
                table: "InboundEmailReplies",
                column: "EmailMessageId");

            migrationBuilder.CreateIndex(
                name: "IX_InboundEmailReplies_InboundEmailId_SentAt",
                table: "InboundEmailReplies",
                columns: new[] { "InboundEmailId", "SentAt" });

            migrationBuilder.CreateIndex(
                name: "IX_InboundEmailReplies_SentByUserId",
                table: "InboundEmailReplies",
                column: "SentByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_InboundEmailReplyAttachments_InboundEmailReplyId",
                table: "InboundEmailReplyAttachments",
                column: "InboundEmailReplyId");

            migrationBuilder.CreateIndex(
                name: "IX_InboundEmails_ApplicationId",
                table: "InboundEmails",
                column: "ApplicationId");

            migrationBuilder.CreateIndex(
                name: "IX_InboundEmails_CampId",
                table: "InboundEmails",
                column: "CampId");

            migrationBuilder.CreateIndex(
                name: "IX_InboundEmails_InboundMessageId",
                table: "InboundEmails",
                column: "InboundMessageId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_InboundEmails_OrganizerId_ApplicationId",
                table: "InboundEmails",
                columns: new[] { "OrganizerId", "ApplicationId" });

            migrationBuilder.CreateIndex(
                name: "IX_InboundEmails_OrganizerId_CampId",
                table: "InboundEmails",
                columns: new[] { "OrganizerId", "CampId" });

            migrationBuilder.CreateIndex(
                name: "IX_InboundEmails_OrganizerId_MessageIdHeader",
                table: "InboundEmails",
                columns: new[] { "OrganizerId", "MessageIdHeader" },
                unique: true,
                filter: "\"MessageIdHeader\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_InboundEmails_OrganizerId_RawSha256",
                table: "InboundEmails",
                columns: new[] { "OrganizerId", "RawSha256" },
                unique: true,
                filter: "\"MessageIdHeader\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_InboundEmails_OrganizerId_ReceivedAt",
                table: "InboundEmails",
                columns: new[] { "OrganizerId", "ReceivedAt" },
                descending: new[] { false, true });

            migrationBuilder.CreateIndex(
                name: "IX_InboundEmails_OrganizerId_Unread",
                table: "InboundEmails",
                column: "OrganizerId",
                filter: "\"ReadAt\" IS NULL AND \"ArchivedAt\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_InboundMessages_OrganizerId",
                table: "InboundMessages",
                column: "OrganizerId");

            migrationBuilder.CreateIndex(
                name: "IX_InboundMessages_Status_ReceivedAt",
                table: "InboundMessages",
                columns: new[] { "Status", "ReceivedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_InboxReplyDrafts_CreatedByUserId",
                table: "InboxReplyDrafts",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_InboxReplyDrafts_InboundEmailId",
                table: "InboxReplyDrafts",
                column: "InboundEmailId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Invoices_ApplicationId",
                table: "Invoices",
                column: "ApplicationId");

            migrationBuilder.CreateIndex(
                name: "IX_Invoices_OrganizerId_InvoiceNumber",
                table: "Invoices",
                columns: new[] { "OrganizerId", "InvoiceNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_McpAuditEntries_CreatedAt",
                table: "McpAuditEntries",
                column: "CreatedAt");

            migrationBuilder.CreateIndex(
                name: "IX_McpAuditEntries_UserId_CreatedAt",
                table: "McpAuditEntries",
                columns: new[] { "UserId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_McpDocumentLinks_ExpiresAt",
                table: "McpDocumentLinks",
                column: "ExpiresAt");

            migrationBuilder.CreateIndex(
                name: "IX_McpDocumentLinks_GrantId",
                table: "McpDocumentLinks",
                column: "GrantId");

            migrationBuilder.CreateIndex(
                name: "IX_McpDocumentLinks_TokenHash",
                table: "McpDocumentLinks",
                column: "TokenHash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_McpGrants_ClientId",
                table: "McpGrants",
                column: "ClientId");

            migrationBuilder.CreateIndex(
                name: "IX_McpGrants_UserId_ClientId",
                table: "McpGrants",
                columns: new[] { "UserId", "ClientId" });

            migrationBuilder.CreateIndex(
                name: "IX_McpProposals_CreatedAt",
                table: "McpProposals",
                column: "CreatedAt");

            migrationBuilder.CreateIndex(
                name: "IX_McpProposals_UserId_Status_CreatedAt",
                table: "McpProposals",
                columns: new[] { "UserId", "Status", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_McpTokens_ExpiresAt",
                table: "McpTokens",
                column: "ExpiresAt");

            migrationBuilder.CreateIndex(
                name: "IX_McpTokens_GrantId",
                table: "McpTokens",
                column: "GrantId");

            migrationBuilder.CreateIndex(
                name: "IX_McpTokens_TokenHash",
                table: "McpTokens",
                column: "TokenHash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OAuthAuthorizationRequests_ClientId",
                table: "OAuthAuthorizationRequests",
                column: "ClientId");

            migrationBuilder.CreateIndex(
                name: "IX_OAuthAuthorizationRequests_ExpiresAt",
                table: "OAuthAuthorizationRequests",
                column: "ExpiresAt");

            migrationBuilder.CreateIndex(
                name: "IX_OAuthAuthorizationRequests_IdHash",
                table: "OAuthAuthorizationRequests",
                column: "IdHash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OAuthAuthorizationRequests_UserId",
                table: "OAuthAuthorizationRequests",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_OAuthClients_CreatedAt",
                table: "OAuthClients",
                column: "CreatedAt");

            migrationBuilder.CreateIndex(
                name: "IX_OrganizerBillingInfos_OrganizerId",
                table: "OrganizerBillingInfos",
                column: "OrganizerId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OrganizerMailboxes_NextPollAt",
                table: "OrganizerMailboxes",
                column: "NextPollAt");

            migrationBuilder.CreateIndex(
                name: "IX_OrganizerMailboxes_OrganizerId",
                table: "OrganizerMailboxes",
                column: "OrganizerId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OrganizerMailSettings_OrganizerId",
                table: "OrganizerMailSettings",
                column: "OrganizerId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OrganizerPrivacyPolicies_OrganizerId",
                table: "OrganizerPrivacyPolicies",
                column: "OrganizerId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OrganizerPrivacyPolicyRevisions_OrganizerId_Version",
                table: "OrganizerPrivacyPolicyRevisions",
                columns: new[] { "OrganizerId", "Version" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OrganizerReplySnippets_OrganizerId_SortOrder",
                table: "OrganizerReplySnippets",
                columns: new[] { "OrganizerId", "SortOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_Organizers_UserId",
                table: "Organizers",
                column: "UserId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PasswordResetRequests_NextAttemptAt",
                table: "PasswordResetRequests",
                column: "NextAttemptAt",
                filter: "\"ProcessedAt\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_PasswordResetTokens_Token",
                table: "PasswordResetTokens",
                column: "Token",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PasswordResetTokens_UserId",
                table: "PasswordResetTokens",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_Payments_InvoiceId",
                table: "Payments",
                column: "InvoiceId");

            migrationBuilder.CreateIndex(
                name: "IX_Payments_RecordedByUserId",
                table: "Payments",
                column: "RecordedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_PrimaryGuardians_ApplicationId",
                table: "PrimaryGuardians",
                column: "ApplicationId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_RefreshTokens_FamilyId",
                table: "RefreshTokens",
                column: "FamilyId");

            migrationBuilder.CreateIndex(
                name: "IX_RefreshTokens_TokenHash",
                table: "RefreshTokens",
                column: "TokenHash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_RefreshTokens_UserId",
                table: "RefreshTokens",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_SecondaryGuardians_ApplicationId",
                table: "SecondaryGuardians",
                column: "ApplicationId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Users_Email",
                table: "Users",
                column: "Email",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_WaitlistOffers_ApplicationId",
                table: "WaitlistOffers",
                column: "ApplicationId");

            migrationBuilder.CreateIndex(
                name: "IX_WaitlistOffers_ApplicationId_Pending",
                table: "WaitlistOffers",
                column: "ApplicationId",
                unique: true,
                filter: "\"Status\" = 'Pending'");

            migrationBuilder.CreateIndex(
                name: "IX_WaitlistOffers_OfferedByUserId",
                table: "WaitlistOffers",
                column: "OfferedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_WaitlistOffers_Status_ExpiresAt",
                table: "WaitlistOffers",
                columns: new[] { "Status", "ExpiresAt" });

            CreateSchemaTheModelCannotExpress(migrationBuilder);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ApplicationChangeLogs");

            migrationBuilder.DropTable(
                name: "ApplicationChangeRequests");

            migrationBuilder.DropTable(
                name: "ApplicationConsents");

            migrationBuilder.DropTable(
                name: "ApplicationDocuments");

            migrationBuilder.DropTable(
                name: "ApplicationEmailLogs");

            migrationBuilder.DropTable(
                name: "ApplicationFiles");

            migrationBuilder.DropTable(
                name: "AuthorizedPickupPersons");

            migrationBuilder.DropTable(
                name: "CampEmailTemplates");

            migrationBuilder.DropTable(
                name: "ChildInfos");

            migrationBuilder.DropTable(
                name: "CustomFieldOptions");

            migrationBuilder.DropTable(
                name: "CustomFieldValues");

            migrationBuilder.DropTable(
                name: "EmailOutboxMessages");

            migrationBuilder.DropTable(
                name: "EmailSendLogs");

            migrationBuilder.DropTable(
                name: "EmailVerificationCodes");

            migrationBuilder.DropTable(
                name: "HealthInsuranceCompanies");

            migrationBuilder.DropTable(
                name: "InboundEmailAttachments");

            migrationBuilder.DropTable(
                name: "InboundEmailReplyAttachments");

            migrationBuilder.DropTable(
                name: "InboxReplyDrafts");

            migrationBuilder.DropTable(
                name: "InvoiceNumberCounters");

            migrationBuilder.DropTable(
                name: "LegalTextDetails");

            migrationBuilder.DropTable(
                name: "LoginAccountThrottles");

            migrationBuilder.DropTable(
                name: "LoginResetGrants");

            migrationBuilder.DropTable(
                name: "LoginThrottles");

            migrationBuilder.DropTable(
                name: "McpAuditEntries");

            migrationBuilder.DropTable(
                name: "McpDocumentLinks");

            migrationBuilder.DropTable(
                name: "McpProposals");

            migrationBuilder.DropTable(
                name: "McpTokens");

            migrationBuilder.DropTable(
                name: "OAuthAuthorizationRequests");

            migrationBuilder.DropTable(
                name: "OrganizerBillingInfos");

            migrationBuilder.DropTable(
                name: "OrganizerMailboxSeenUids");

            migrationBuilder.DropTable(
                name: "OrganizerMailSettings");

            migrationBuilder.DropTable(
                name: "OrganizerPrivacyPolicies");

            migrationBuilder.DropTable(
                name: "OrganizerPrivacyPolicyRevisions");

            migrationBuilder.DropTable(
                name: "OrganizerReplySnippets");

            migrationBuilder.DropTable(
                name: "PasswordResetRequests");

            migrationBuilder.DropTable(
                name: "PasswordResetTokens");

            migrationBuilder.DropTable(
                name: "Payments");

            migrationBuilder.DropTable(
                name: "PrimaryGuardians");

            migrationBuilder.DropTable(
                name: "RefreshTokens");

            migrationBuilder.DropTable(
                name: "SecondaryGuardians");

            migrationBuilder.DropTable(
                name: "WaitlistOffers");

            migrationBuilder.DropTable(
                name: "CampRequiredDocuments");

            migrationBuilder.DropTable(
                name: "ApplicationLogistics");

            migrationBuilder.DropTable(
                name: "CustomFields");

            migrationBuilder.DropTable(
                name: "EmailOutboxAttachmentSets");

            migrationBuilder.DropTable(
                name: "EmailTemplates");

            migrationBuilder.DropTable(
                name: "InboundEmailReplies");

            migrationBuilder.DropTable(
                name: "McpGrants");

            migrationBuilder.DropTable(
                name: "OrganizerMailboxes");

            migrationBuilder.DropTable(
                name: "Invoices");

            migrationBuilder.DropTable(
                name: "CampTransportOptions");

            migrationBuilder.DropTable(
                name: "InboundEmails");

            migrationBuilder.DropTable(
                name: "OAuthClients");

            migrationBuilder.DropTable(
                name: "Applications");

            migrationBuilder.DropTable(
                name: "InboundMessages");

            migrationBuilder.DropTable(
                name: "Camps");

            migrationBuilder.DropTable(
                name: "Organizers");

            migrationBuilder.DropTable(
                name: "Users");
        }
    }
}
