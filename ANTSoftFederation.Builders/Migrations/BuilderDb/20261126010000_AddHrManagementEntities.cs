using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SorteFederation.Builders.Migrations.BuilderDb
{
    /// <inheritdoc />
    public partial class AddHrManagementEntities : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "TriggerDataJson",
                schema: "builders",
                table: "WorkflowInstances",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "TriggerEventId",
                schema: "builders",
                table: "WorkflowInstances",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "WorkflowDefinitionJson",
                schema: "builders",
                table: "WorkflowInstances",
                type: "text",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Departments",
                schema: "builders",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Code = table.Column<string>(type: "text", nullable: false),
                    Name = table.Column<string>(type: "text", nullable: false),
                    ManagerId = table.Column<Guid>(type: "uuid", nullable: true),
                    EmailAddress = table.Column<string[]>(type: "text[]", nullable: true),
                    ExcludeFromTracking = table.Column<bool>(type: "boolean", nullable: true),
                    SendDailyDurationEmail = table.Column<bool>(type: "boolean", nullable: true),
                    ParentId = table.Column<Guid>(type: "uuid", nullable: true),
                    ManagerName = table.Column<string>(type: "text", nullable: false),
                    ShiftMethodology = table.Column<int>(type: "integer", nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    CreatedByUserId = table.Column<string>(type: "text", nullable: true),
                    UpdatedByUserId = table.Column<string>(type: "text", nullable: true),
                    RecordState = table.Column<byte>(type: "smallint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Departments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Departments_Departments_ParentId",
                        column: x => x.ParentId,
                        principalSchema: "builders",
                        principalTable: "Departments",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "Schedules",
                schema: "builders",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Title = table.Column<string>(type: "text", nullable: false),
                    Start = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    StartTime = table.Column<TimeSpan>(type: "interval", nullable: false),
                    EndTime = table.Column<TimeSpan>(type: "interval", nullable: false),
                    End = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    LunchStart = table.Column<TimeSpan>(type: "interval", nullable: true),
                    LunchEnd = table.Column<TimeSpan>(type: "interval", nullable: true),
                    LatenessPenalty = table.Column<int>(type: "integer", nullable: true),
                    LatenessTolerance = table.Column<int>(type: "integer", nullable: true),
                    Description = table.Column<string>(type: "text", nullable: false),
                    Color = table.Column<string>(type: "text", nullable: false),
                    Icon = table.Column<string>(type: "text", nullable: false),
                    AllDay = table.Column<bool>(type: "boolean", nullable: true),
                    Repeat = table.Column<bool>(type: "boolean", nullable: true),
                    ForParticipantsGenerateQrCode = table.Column<bool>(type: "boolean", nullable: true),
                    RepeatType = table.Column<byte>(type: "smallint", nullable: true),
                    RepeatEvery = table.Column<int>(type: "integer", nullable: true),
                    RepeatOn = table.Column<string[]>(type: "text[]", nullable: true),
                    RepeatEnd = table.Column<int>(type: "integer", nullable: true),
                    RepeatEndType = table.Column<byte>(type: "smallint", nullable: true),
                    RepeatEndOnDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    RepeatEndAfter = table.Column<int>(type: "integer", nullable: true),
                    IsOnline = table.Column<bool>(type: "boolean", nullable: false),
                    OnlineAddress = table.Column<string>(type: "text", nullable: false),
                    OnlineLink = table.Column<string>(type: "text", nullable: false),
                    OnlineAccessKey = table.Column<string>(type: "text", nullable: false),
                    SendMailToAllParticipants = table.Column<bool>(type: "boolean", nullable: true),
                    SendRegistrationLinkToParticipants = table.Column<bool>(type: "boolean", nullable: true),
                    IsSecret = table.Column<bool>(type: "boolean", nullable: false),
                    AllowParticipantsNote = table.Column<bool>(type: "boolean", nullable: false),
                    MeetingStatus = table.Column<byte>(type: "smallint", nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    CreatedByUserId = table.Column<string>(type: "text", nullable: true),
                    UpdatedByUserId = table.Column<string>(type: "text", nullable: true),
                    RecordState = table.Column<byte>(type: "smallint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Schedules", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Schedules_Tenant_TenantId",
                        column: x => x.TenantId,
                        principalSchema: "builders",
                        principalTable: "Tenant",
                        principalColumn: "TenantId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "VacationSettings",
                schema: "builders",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "text", nullable: false),
                    StartYear = table.Column<int>(type: "integer", nullable: false),
                    EndYear = table.Column<int>(type: "integer", nullable: false),
                    Unit = table.Column<int>(type: "integer", nullable: false),
                    UnitInMinutes = table.Column<int>(type: "integer", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    CreatedByUserId = table.Column<string>(type: "text", nullable: true),
                    UpdatedByUserId = table.Column<string>(type: "text", nullable: true),
                    RecordState = table.Column<byte>(type: "smallint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VacationSettings", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "VacationsTypes",
                schema: "builders",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "text", nullable: false),
                    ResourceId = table.Column<string>(type: "text", nullable: false),
                    Payable = table.Column<bool>(type: "boolean", nullable: true),
                    LeaveUnit = table.Column<int>(type: "integer", nullable: true),
                    Descriptions = table.Column<string>(type: "text", nullable: false),
                    BackGroundColor = table.Column<string>(type: "text", nullable: false),
                    ForeGroundColor = table.Column<string>(type: "text", nullable: false),
                    Icon = table.Column<string>(type: "text", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    CreatedByUserId = table.Column<string>(type: "text", nullable: true),
                    UpdatedByUserId = table.Column<string>(type: "text", nullable: true),
                    RecordState = table.Column<byte>(type: "smallint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VacationsTypes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_VacationsTypes_Tenant_TenantId",
                        column: x => x.TenantId,
                        principalSchema: "builders",
                        principalTable: "Tenant",
                        principalColumn: "TenantId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "JobTitles",
                schema: "builders",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "text", nullable: false),
                    Code = table.Column<string>(type: "text", nullable: false),
                    ShortName = table.Column<string>(type: "text", nullable: false),
                    DepartmentId = table.Column<Guid>(type: "uuid", nullable: true),
                    JobSpecifications = table.Column<string>(type: "text", nullable: false),
                    ExcludeFromTracking = table.Column<bool>(type: "boolean", nullable: true),
                    ExcludeFromDailyMail = table.Column<bool>(type: "boolean", nullable: true),
                    ApplyPenalty = table.Column<bool>(type: "boolean", nullable: true),
                    ApplyScore = table.Column<bool>(type: "boolean", nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    CreatedByUserId = table.Column<string>(type: "text", nullable: true),
                    UpdatedByUserId = table.Column<string>(type: "text", nullable: true),
                    RecordState = table.Column<byte>(type: "smallint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_JobTitles", x => x.Id);
                    table.ForeignKey(
                        name: "FK_JobTitles_Departments_DepartmentId",
                        column: x => x.DepartmentId,
                        principalSchema: "builders",
                        principalTable: "Departments",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_JobTitles_Tenant_TenantId",
                        column: x => x.TenantId,
                        principalSchema: "builders",
                        principalTable: "Tenant",
                        principalColumn: "TenantId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "DepartmentShifts",
                schema: "builders",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    DepartmentId = table.Column<Guid>(type: "uuid", nullable: true),
                    StaffCollarType = table.Column<int>(type: "integer", nullable: true),
                    ScheduleId = table.Column<Guid>(type: "uuid", nullable: true),
                    Monday = table.Column<bool>(type: "boolean", nullable: false),
                    Tuesday = table.Column<bool>(type: "boolean", nullable: false),
                    Wednesday = table.Column<bool>(type: "boolean", nullable: false),
                    Thursday = table.Column<bool>(type: "boolean", nullable: false),
                    Friday = table.Column<bool>(type: "boolean", nullable: false),
                    Saturday = table.Column<bool>(type: "boolean", nullable: false),
                    Sunday = table.Column<bool>(type: "boolean", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    CreatedByUserId = table.Column<string>(type: "text", nullable: true),
                    UpdatedByUserId = table.Column<string>(type: "text", nullable: true),
                    RecordState = table.Column<byte>(type: "smallint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DepartmentShifts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DepartmentShifts_Departments_DepartmentId",
                        column: x => x.DepartmentId,
                        principalSchema: "builders",
                        principalTable: "Departments",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_DepartmentShifts_Schedules_ScheduleId",
                        column: x => x.ScheduleId,
                        principalSchema: "builders",
                        principalTable: "Schedules",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_DepartmentShifts_Tenant_TenantId",
                        column: x => x.TenantId,
                        principalSchema: "builders",
                        principalTable: "Tenant",
                        principalColumn: "TenantId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Personnels",
                schema: "builders",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "text", nullable: false),
                    Code = table.Column<string>(type: "text", nullable: false),
                    PersonnelCode = table.Column<string>(type: "text", nullable: false),
                    HiredDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    AlwaysAllowAccess = table.Column<bool>(type: "boolean", nullable: true),
                    DateOfBirth = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    DepartmentId = table.Column<Guid>(type: "uuid", nullable: true),
                    JobTitleId = table.Column<Guid>(type: "uuid", nullable: true),
                    BlackListedDate = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ManagerId = table.Column<Guid>(type: "uuid", nullable: true),
                    EmailAddress = table.Column<string>(type: "text", nullable: false),
                    AllowMobileAccess = table.Column<bool>(type: "boolean", nullable: true),
                    MobilePassword = table.Column<string>(type: "text", nullable: false),
                    PhotoUrl = table.Column<string>(type: "text", nullable: false),
                    JobTerminationNote = table.Column<string>(type: "text", nullable: true),
                    VacationApprovalList = table.Column<string[]>(type: "text[]", nullable: true),
                    AdvanceApprovalList = table.Column<string[]>(type: "text[]", nullable: true),
                    TelephoneNo = table.Column<string>(type: "text", nullable: true),
                    StaffCollarType = table.Column<int>(type: "integer", nullable: true),
                    PlaceOfBirth = table.Column<string>(type: "text", nullable: false),
                    HomeAddress = table.Column<string>(type: "text", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    CreatedByUserId = table.Column<string>(type: "text", nullable: true),
                    UpdatedByUserId = table.Column<string>(type: "text", nullable: true),
                    RecordState = table.Column<byte>(type: "smallint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Personnels", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Personnels_Departments_DepartmentId",
                        column: x => x.DepartmentId,
                        principalSchema: "builders",
                        principalTable: "Departments",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Personnels_JobTitles_JobTitleId",
                        column: x => x.JobTitleId,
                        principalSchema: "builders",
                        principalTable: "JobTitles",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Personnels_Personnels_ManagerId",
                        column: x => x.ManagerId,
                        principalSchema: "builders",
                        principalTable: "Personnels",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Personnels_Tenant_TenantId",
                        column: x => x.TenantId,
                        principalSchema: "builders",
                        principalTable: "Tenant",
                        principalColumn: "TenantId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Vacations",
                schema: "builders",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    StartDate = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    StartTime = table.Column<TimeSpan>(type: "interval", nullable: true),
                    EndTime = table.Column<TimeSpan>(type: "interval", nullable: true),
                    EndDate = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Descriptions = table.Column<string>(type: "text", nullable: false),
                    Duration = table.Column<int>(type: "integer", nullable: true),
                    DurationInDays = table.Column<int>(type: "integer", nullable: true),
                    DurationInMinutes = table.Column<double>(type: "double precision", nullable: true),
                    VacationTypeId = table.Column<Guid>(type: "uuid", nullable: true),
                    DepartmentId = table.Column<Guid>(type: "uuid", nullable: true),
                    PersonnelId = table.Column<Guid>(type: "uuid", nullable: false),
                    JobAssignToPersonnelId = table.Column<Guid>(type: "uuid", nullable: true),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    CreatedByUserId = table.Column<string>(type: "text", nullable: true),
                    UpdatedByUserId = table.Column<string>(type: "text", nullable: true),
                    RecordState = table.Column<byte>(type: "smallint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Vacations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Vacations_Departments_DepartmentId",
                        column: x => x.DepartmentId,
                        principalSchema: "builders",
                        principalTable: "Departments",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Vacations_Personnels_PersonnelId",
                        column: x => x.PersonnelId,
                        principalSchema: "builders",
                        principalTable: "Personnels",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_Vacations_Tenant_TenantId",
                        column: x => x.TenantId,
                        principalSchema: "builders",
                        principalTable: "Tenant",
                        principalColumn: "TenantId",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_Vacations_VacationsTypes_VacationTypeId",
                        column: x => x.VacationTypeId,
                        principalSchema: "builders",
                        principalTable: "VacationsTypes",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "VacationApprovalSteps",
                schema: "builders",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    VacationId = table.Column<Guid>(type: "uuid", nullable: false),
                    ApproverId = table.Column<Guid>(type: "uuid", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    ActionDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Comments = table.Column<string>(type: "text", nullable: true),
                    StepOrder = table.Column<int>(type: "integer", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    CreatedByUserId = table.Column<string>(type: "text", nullable: true),
                    UpdatedByUserId = table.Column<string>(type: "text", nullable: true),
                    RecordState = table.Column<byte>(type: "smallint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VacationApprovalSteps", x => x.Id);
                    table.ForeignKey(
                        name: "FK_VacationApprovalSteps_Personnels_ApproverId",
                        column: x => x.ApproverId,
                        principalSchema: "builders",
                        principalTable: "Personnels",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_VacationApprovalSteps_Vacations_VacationId",
                        column: x => x.VacationId,
                        principalSchema: "builders",
                        principalTable: "Vacations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Departments_ParentId",
                schema: "builders",
                table: "Departments",
                column: "ParentId");

            migrationBuilder.CreateIndex(
                name: "IX_DepartmentShifts_DepartmentId",
                schema: "builders",
                table: "DepartmentShifts",
                column: "DepartmentId");

            migrationBuilder.CreateIndex(
                name: "IX_DepartmentShifts_ScheduleId",
                schema: "builders",
                table: "DepartmentShifts",
                column: "ScheduleId");

            migrationBuilder.CreateIndex(
                name: "IX_DepartmentShifts_TenantId",
                schema: "builders",
                table: "DepartmentShifts",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_JobTitles_DepartmentId",
                schema: "builders",
                table: "JobTitles",
                column: "DepartmentId");

            migrationBuilder.CreateIndex(
                name: "IX_JobTitles_TenantId",
                schema: "builders",
                table: "JobTitles",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_Personnels_DepartmentId",
                schema: "builders",
                table: "Personnels",
                column: "DepartmentId");

            migrationBuilder.CreateIndex(
                name: "IX_Personnels_JobTitleId",
                schema: "builders",
                table: "Personnels",
                column: "JobTitleId");

            migrationBuilder.CreateIndex(
                name: "IX_Personnels_ManagerId",
                schema: "builders",
                table: "Personnels",
                column: "ManagerId");

            migrationBuilder.CreateIndex(
                name: "IX_Personnels_TenantId",
                schema: "builders",
                table: "Personnels",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_Schedules_TenantId",
                schema: "builders",
                table: "Schedules",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_VacationApprovalSteps_ApproverId",
                schema: "builders",
                table: "VacationApprovalSteps",
                column: "ApproverId");

            migrationBuilder.CreateIndex(
                name: "IX_VacationApprovalSteps_VacationId",
                schema: "builders",
                table: "VacationApprovalSteps",
                column: "VacationId");

            migrationBuilder.CreateIndex(
                name: "IX_Vacations_DepartmentId",
                schema: "builders",
                table: "Vacations",
                column: "DepartmentId");

            migrationBuilder.CreateIndex(
                name: "IX_Vacations_PersonnelId",
                schema: "builders",
                table: "Vacations",
                column: "PersonnelId");

            migrationBuilder.CreateIndex(
                name: "IX_Vacations_TenantId",
                schema: "builders",
                table: "Vacations",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_Vacations_VacationTypeId",
                schema: "builders",
                table: "Vacations",
                column: "VacationTypeId");

            migrationBuilder.CreateIndex(
                name: "IX_VacationsTypes_TenantId",
                schema: "builders",
                table: "VacationsTypes",
                column: "TenantId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DepartmentShifts",
                schema: "builders");

            migrationBuilder.DropTable(
                name: "VacationApprovalSteps",
                schema: "builders");

            migrationBuilder.DropTable(
                name: "VacationSettings",
                schema: "builders");

            migrationBuilder.DropTable(
                name: "Schedules",
                schema: "builders");

            migrationBuilder.DropTable(
                name: "Vacations",
                schema: "builders");

            migrationBuilder.DropTable(
                name: "Personnels",
                schema: "builders");

            migrationBuilder.DropTable(
                name: "VacationsTypes",
                schema: "builders");

            migrationBuilder.DropTable(
                name: "JobTitles",
                schema: "builders");

            migrationBuilder.DropTable(
                name: "Departments",
                schema: "builders");

            migrationBuilder.DropColumn(
                name: "TriggerDataJson",
                schema: "builders",
                table: "WorkflowInstances");

            migrationBuilder.DropColumn(
                name: "TriggerEventId",
                schema: "builders",
                table: "WorkflowInstances");

            migrationBuilder.DropColumn(
                name: "WorkflowDefinitionJson",
                schema: "builders",
                table: "WorkflowInstances");
        }
    }
}
