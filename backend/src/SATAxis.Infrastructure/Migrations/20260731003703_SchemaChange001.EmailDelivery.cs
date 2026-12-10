using System;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;

namespace SATAxis.Infrastructure.Migrations;

public partial class SchemaChange001
{
    private static void AddInitialEmailDelivery(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(name: "DeliveryKey", schema: "sataxis", table: "Notification", type: "nvarchar(64)", maxLength: 64, nullable: true);
        migrationBuilder.AddColumn<string>(name: "EmailType", schema: "sataxis", table: "Notification", type: "nvarchar(64)", maxLength: 64, nullable: false, defaultValue: "");
        migrationBuilder.AddColumn<string>(name: "EmailScopeKey", schema: "sataxis", table: "Notification", type: "nvarchar(256)", maxLength: 256, nullable: false, defaultValue: "");
        migrationBuilder.AddColumn<string>(name: "RecipientKey", schema: "sataxis", table: "Notification", type: "nvarchar(64)", maxLength: 64, nullable: false, defaultValue: "");
        migrationBuilder.AddColumn<long>(name: "RecipientPersonId", schema: "sataxis", table: "Notification", type: "bigint", nullable: true);
        migrationBuilder.AddColumn<string>(name: "RecipientEmail", schema: "sataxis", table: "Notification", type: "nvarchar(320)", maxLength: 320, nullable: false, defaultValue: "");
        migrationBuilder.AddColumn<string>(name: "DeliveryContextJson", schema: "sataxis", table: "Notification", type: "nvarchar(max)", nullable: false, defaultValue: "");
        migrationBuilder.AddColumn<long>(name: "ExecutionQueueItemId", schema: "sataxis", table: "Notification", type: "bigint", nullable: true);
        migrationBuilder.AddColumn<DateTimeOffset>(name: "LastAttemptAt", schema: "sataxis", table: "Notification", type: "datetimeoffset", nullable: true);
        migrationBuilder.AddColumn<string>(name: "LastAttemptOutcome", schema: "sataxis", table: "Notification", type: "nvarchar(32)", maxLength: 32, nullable: false, defaultValue: "");
        migrationBuilder.AddColumn<string>(name: "LastDeliveryErrorCode", schema: "sataxis", table: "Notification", type: "nvarchar(64)", maxLength: 64, nullable: false, defaultValue: "");
        migrationBuilder.AddColumn<bool>(name: "MayHaveBeenDelivered", schema: "sataxis", table: "Notification", type: "bit", nullable: false, defaultValue: false);
        migrationBuilder.AddColumn<string>(name: "ExportPurpose", schema: "sataxis", table: "ReportRun", type: "nvarchar(32)", maxLength: 32, nullable: false, defaultValue: "");
        migrationBuilder.AddColumn<long>(name: "RequestedBySysUserIdSnapshot", schema: "sataxis", table: "CertificationCampaignRun", type: "bigint", nullable: true);
        migrationBuilder.CreateIndex(name: "IX_Notification_DeliveryKey", schema: "sataxis", table: "Notification", column: "DeliveryKey", unique: true, filter: "[DeliveryKey] IS NOT NULL");
        migrationBuilder.CreateIndex(name: "IX_Notification_EmailScopeKey_EmailType", schema: "sataxis", table: "Notification", columns: new[] { "EmailScopeKey", "EmailType" }, unique: false);
        migrationBuilder.CreateIndex(name: "IX_Notification_ExecutionQueueItemId", schema: "sataxis", table: "Notification", column: "ExecutionQueueItemId", unique: true, filter: "[ExecutionQueueItemId] IS NOT NULL");
        migrationBuilder.CreateIndex(name: "IX_Notification_RecipientPersonId", schema: "sataxis", table: "Notification", column: "RecipientPersonId", unique: false);
        migrationBuilder.CreateIndex(name: "IX_CertificationCampaignRun_RequestedBySysUserIdSnapshot", schema: "sataxis", table: "CertificationCampaignRun", column: "RequestedBySysUserIdSnapshot", unique: false);
        migrationBuilder.AddForeignKey(name: "FK_Notification_ExecutionQueueItem_ExecutionQueueItemId", schema: "sataxis", table: "Notification", column: "ExecutionQueueItemId", principalSchema: "sataxis", principalTable: "ExecutionQueueItem", principalColumn: "Id", onDelete: ReferentialAction.NoAction);
        migrationBuilder.AddForeignKey(name: "FK_Notification_Person_RecipientPersonId", schema: "sataxis", table: "Notification", column: "RecipientPersonId", principalSchema: "sataxis", principalTable: "Person", principalColumn: "Id", onDelete: ReferentialAction.NoAction);
        migrationBuilder.AddForeignKey(name: "FK_CertificationCampaignRun_SysUser_RequestedBySysUserIdSnapshot", schema: "sataxis", table: "CertificationCampaignRun", column: "RequestedBySysUserIdSnapshot", principalSchema: "sataxis", principalTable: "SysUser", principalColumn: "Id", onDelete: ReferentialAction.NoAction);
    }

    private static void RemoveInitialEmailDelivery(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(name: "FK_Notification_ExecutionQueueItem_ExecutionQueueItemId", schema: "sataxis", table: "Notification");
        migrationBuilder.DropForeignKey(name: "FK_Notification_Person_RecipientPersonId", schema: "sataxis", table: "Notification");
        migrationBuilder.DropForeignKey(name: "FK_CertificationCampaignRun_SysUser_RequestedBySysUserIdSnapshot", schema: "sataxis", table: "CertificationCampaignRun");
        migrationBuilder.DropIndex(name: "IX_Notification_DeliveryKey", schema: "sataxis", table: "Notification");
        migrationBuilder.DropIndex(name: "IX_Notification_EmailScopeKey_EmailType", schema: "sataxis", table: "Notification");
        migrationBuilder.DropIndex(name: "IX_Notification_ExecutionQueueItemId", schema: "sataxis", table: "Notification");
        migrationBuilder.DropIndex(name: "IX_Notification_RecipientPersonId", schema: "sataxis", table: "Notification");
        migrationBuilder.DropIndex(name: "IX_CertificationCampaignRun_RequestedBySysUserIdSnapshot", schema: "sataxis", table: "CertificationCampaignRun");
        migrationBuilder.DropColumn(name: "DeliveryKey", schema: "sataxis", table: "Notification");
        migrationBuilder.DropColumn(name: "EmailType", schema: "sataxis", table: "Notification");
        migrationBuilder.DropColumn(name: "EmailScopeKey", schema: "sataxis", table: "Notification");
        migrationBuilder.DropColumn(name: "RecipientKey", schema: "sataxis", table: "Notification");
        migrationBuilder.DropColumn(name: "RecipientPersonId", schema: "sataxis", table: "Notification");
        migrationBuilder.DropColumn(name: "RecipientEmail", schema: "sataxis", table: "Notification");
        migrationBuilder.DropColumn(name: "DeliveryContextJson", schema: "sataxis", table: "Notification");
        migrationBuilder.DropColumn(name: "ExecutionQueueItemId", schema: "sataxis", table: "Notification");
        migrationBuilder.DropColumn(name: "LastAttemptAt", schema: "sataxis", table: "Notification");
        migrationBuilder.DropColumn(name: "LastAttemptOutcome", schema: "sataxis", table: "Notification");
        migrationBuilder.DropColumn(name: "LastDeliveryErrorCode", schema: "sataxis", table: "Notification");
        migrationBuilder.DropColumn(name: "MayHaveBeenDelivered", schema: "sataxis", table: "Notification");
        migrationBuilder.DropColumn(name: "ExportPurpose", schema: "sataxis", table: "ReportRun");
        migrationBuilder.DropColumn(name: "RequestedBySysUserIdSnapshot", schema: "sataxis", table: "CertificationCampaignRun");
    }
}

// Modelo congelado de la única migración inicial permitida. No depende de configuraciones runtime.
internal static class InitialEmailDeliveryModel
{
    internal static void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity("SATAxis.Domain.Entities.Notification", b =>
        {
            b.Property<string>("DeliveryKey").HasMaxLength(64).HasColumnType("nvarchar(64)");
            b.Property<string>("EmailType").IsRequired().HasMaxLength(64).HasColumnType("nvarchar(64)");
            b.Property<string>("EmailScopeKey").IsRequired().HasMaxLength(256).HasColumnType("nvarchar(256)");
            b.Property<string>("RecipientKey").IsRequired().HasMaxLength(64).HasColumnType("nvarchar(64)");
            b.Property<long?>("RecipientPersonId").HasColumnType("bigint");
            b.Property<string>("RecipientEmail").IsRequired().HasMaxLength(320).HasColumnType("nvarchar(320)");
            b.Property<string>("DeliveryContextJson").IsRequired().HasColumnType("nvarchar(max)");
            b.Property<long?>("ExecutionQueueItemId").HasColumnType("bigint");
            b.Property<DateTimeOffset?>("LastAttemptAt").HasColumnType("datetimeoffset");
            b.Property<string>("LastAttemptOutcome").IsRequired().HasMaxLength(32).HasColumnType("nvarchar(32)");
            b.Property<string>("LastDeliveryErrorCode").IsRequired().HasMaxLength(64).HasColumnType("nvarchar(64)");
            b.Property<bool>("MayHaveBeenDelivered").HasColumnType("bit");
            b.HasIndex("DeliveryKey").IsUnique().HasFilter("[DeliveryKey] IS NOT NULL");
            b.HasIndex("EmailScopeKey", "EmailType");
            b.HasIndex("ExecutionQueueItemId").IsUnique().HasFilter("[ExecutionQueueItemId] IS NOT NULL");
            b.HasIndex("RecipientPersonId");
            b.HasOne("SATAxis.Domain.Entities.ExecutionQueueItem", "ExecutionQueueItem").WithMany().HasForeignKey("ExecutionQueueItemId").OnDelete(DeleteBehavior.NoAction);
            b.HasOne("SATAxis.Domain.Entities.Person", null).WithMany().HasForeignKey("RecipientPersonId").OnDelete(DeleteBehavior.NoAction);
            b.Navigation("ExecutionQueueItem");
        });
        modelBuilder.Entity("SATAxis.Domain.Entities.ReportRun", b =>
        {
            b.Property<string>("ExportPurpose").IsRequired().HasMaxLength(32).HasColumnType("nvarchar(32)");
        });
        modelBuilder.Entity("SATAxis.Domain.Entities.CertificationCampaignRun", b =>
        {
            b.Property<long?>("RequestedBySysUserIdSnapshot").HasColumnType("bigint");
            b.HasIndex("RequestedBySysUserIdSnapshot");
            b.HasOne("SATAxis.Domain.Entities.SysUser", null).WithMany().HasForeignKey("RequestedBySysUserIdSnapshot").OnDelete(DeleteBehavior.NoAction);
        });
    }
}
