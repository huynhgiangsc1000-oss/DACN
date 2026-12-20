using System;
using System.Collections.Generic;
using AidFlow.Web.Models.Entities;
using Microsoft.EntityFrameworkCore;

namespace AidFlow.Web.Data;

public partial class AidFlowDbContext : DbContext
{
    public AidFlowDbContext(DbContextOptions<AidFlowDbContext> options)
        : base(options)
    {
    }

    public virtual DbSet<AiAdvisoryLog> AiAdvisoryLogs { get; set; }

    public virtual DbSet<AllocationItem> AllocationItems { get; set; }

    public virtual DbSet<AllocationPlan> AllocationPlans { get; set; }

    public virtual DbSet<Area> Areas { get; set; }

    public virtual DbSet<AuditLog> AuditLogs { get; set; }

    public virtual DbSet<DeliveryItem> DeliveryItems { get; set; }

    public virtual DbSet<DeliveryOrder> DeliveryOrders { get; set; }

    public virtual DbSet<DiscrepancyReport> DiscrepancyReports { get; set; }

    public virtual DbSet<InventoryBatch> InventoryBatches { get; set; }

    public virtual DbSet<InventoryTransaction> InventoryTransactions { get; set; }

    public virtual DbSet<Notification> Notifications { get; set; }

    public virtual DbSet<ReliefRequest> ReliefRequests { get; set; }

    public virtual DbSet<ReliefRequestItem> ReliefRequestItems { get; set; }

    public virtual DbSet<RequestApproval> RequestApprovals { get; set; }

    public virtual DbSet<RequestVerification> RequestVerifications { get; set; }

    public virtual DbSet<Role> Roles { get; set; }

    public virtual DbSet<StockIssueItem> StockIssueItems { get; set; }

    public virtual DbSet<StockIssueVoucher> StockIssueVouchers { get; set; }

    public virtual DbSet<SupplyCategory> SupplyCategories { get; set; }

    public virtual DbSet<SupplyItem> SupplyItems { get; set; }

    public virtual DbSet<User> Users { get; set; }

    public virtual DbSet<UserRole> UserRoles { get; set; }

    public virtual DbSet<VwAvailableInventoryByWarehouse> VwAvailableInventoryByWarehouses { get; set; }

    public virtual DbSet<VwInventoryTransactionReport> VwInventoryTransactionReports { get; set; }

    public virtual DbSet<VwRequestStatisticsByArea> VwRequestStatisticsByAreas { get; set; }

    public virtual DbSet<Warehouse> Warehouses { get; set; }

    public virtual DbSet<WarehouseTransferProposal> WarehouseTransferProposals { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AiAdvisoryLog>(entity =>
        {
            entity.HasKey(e => e.AiLogId).HasName("PK__AiAdviso__1E592B3580ED82C2");

            entity.Property(e => e.AdvisoryType)
                .HasMaxLength(30)
                .IsUnicode(false);
            entity.Property(e => e.ConfidenceScore).HasColumnType("decimal(5, 4)");
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("(sysutcdatetime())");
            entity.Property(e => e.InputPromptSummary).HasMaxLength(1000);

            entity.HasOne(d => d.Request).WithMany(p => p.AiAdvisoryLogs)
                .HasForeignKey(d => d.RequestId)
                .HasConstraintName("FK_AiLogs_Requests");

            entity.HasOne(d => d.ReviewedByNavigation).WithMany(p => p.AiAdvisoryLogs)
                .HasForeignKey(d => d.ReviewedBy)
                .HasConstraintName("FK_AiLogs_Users");
        });

        modelBuilder.Entity<AllocationItem>(entity =>
        {
            entity.HasKey(e => e.AllocationItemId).HasName("PK__Allocati__8E973B4657521F5C");

            entity.HasOne(d => d.Allocation).WithMany(p => p.AllocationItems)
                .HasForeignKey(d => d.AllocationId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_AllocItems_Allocations");

            entity.HasOne(d => d.Batch).WithMany(p => p.AllocationItems)
                .HasForeignKey(d => d.BatchId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_AllocItems_Batches");

            entity.HasOne(d => d.SupplyItem).WithMany(p => p.AllocationItems)
                .HasForeignKey(d => d.SupplyItemId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_AllocItems_SupplyItems");
        });

        modelBuilder.Entity<AllocationPlan>(entity =>
        {
            entity.HasKey(e => e.AllocationId).HasName("PK__Allocati__B3C6D64B58AFD4A2");

            entity.HasIndex(e => e.AllocationCode, "UQ__Allocati__7DBA7F96A7630447").IsUnique();

            entity.Property(e => e.AllocationCode)
                .HasMaxLength(40)
                .IsUnicode(false);
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("(sysutcdatetime())");
            entity.Property(e => e.Note).HasMaxLength(500);
            entity.Property(e => e.Status)
                .HasMaxLength(20)
                .IsUnicode(false)
                .HasDefaultValue("CONFIRMED");

            entity.HasOne(d => d.Coordinator).WithMany(p => p.AllocationPlans)
                .HasForeignKey(d => d.CoordinatorId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_Allocations_Users");

            entity.HasOne(d => d.Request).WithMany(p => p.AllocationPlans)
                .HasForeignKey(d => d.RequestId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_Allocations_Requests");
        });

        modelBuilder.Entity<Area>(entity =>
        {
            entity.HasKey(e => e.AreaId).HasName("PK__Areas__70B82048D5EEB7F0");

            entity.HasIndex(e => e.AreaCode, "UQ__Areas__72299A27A0530A39").IsUnique();

            entity.Property(e => e.AreaCode)
                .HasMaxLength(30)
                .IsUnicode(false);
            entity.Property(e => e.AreaName).HasMaxLength(150);
            entity.Property(e => e.District).HasMaxLength(100);
            entity.Property(e => e.IsActive).HasDefaultValue(true);
            entity.Property(e => e.Latitude).HasColumnType("decimal(9, 6)");
            entity.Property(e => e.Longitude).HasColumnType("decimal(9, 6)");
            entity.Property(e => e.Province).HasMaxLength(100);
            entity.Property(e => e.Ward).HasMaxLength(100);
        });

        modelBuilder.Entity<AuditLog>(entity =>
        {
            entity.HasKey(e => e.AuditLogId).HasName("PK__AuditLog__EB5F6CBD4555C9B5");

            entity.HasIndex(e => new { e.EntityName, e.EntityId, e.CreatedAt }, "IX_AuditLogs_Entity").IsDescending(false, false, true);

            entity.Property(e => e.Action)
                .HasMaxLength(80)
                .IsUnicode(false);
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("(sysutcdatetime())");
            entity.Property(e => e.EntityId)
                .HasMaxLength(50)
                .IsUnicode(false);
            entity.Property(e => e.EntityName)
                .HasMaxLength(80)
                .IsUnicode(false);
            entity.Property(e => e.IpAddress)
                .HasMaxLength(45)
                .IsUnicode(false);
            entity.Property(e => e.Reason).HasMaxLength(500);

            entity.HasOne(d => d.User).WithMany(p => p.AuditLogs)
                .HasForeignKey(d => d.UserId)
                .HasConstraintName("FK_AuditLogs_Users");
        });

        modelBuilder.Entity<DeliveryItem>(entity =>
        {
            entity.HasKey(e => e.DeliveryItemId).HasName("PK__Delivery__6A62913DB5A22CC3");

            entity.HasOne(d => d.Batch).WithMany(p => p.DeliveryItems)
                .HasForeignKey(d => d.BatchId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_DelItems_Batches");

            entity.HasOne(d => d.DeliveryOrder).WithMany(p => p.DeliveryItems)
                .HasForeignKey(d => d.DeliveryOrderId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_DelItems_Orders");

            entity.HasOne(d => d.SupplyItem).WithMany(p => p.DeliveryItems)
                .HasForeignKey(d => d.SupplyItemId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_DelItems_SupplyItems");
        });

        modelBuilder.Entity<DeliveryOrder>(entity =>
        {
            entity.HasKey(e => e.DeliveryOrderId).HasName("PK__Delivery__4CFAF4304F4677AF");

            entity.HasIndex(e => new { e.DeliveryStaffId, e.Status }, "IX_DeliveryOrders_Staff_Status");

            entity.HasIndex(e => e.DeliveryCode, "UQ__Delivery__9EB035EC41A2F45D").IsUnique();

            entity.Property(e => e.AssignedAt).HasDefaultValueSql("(sysutcdatetime())");
            entity.Property(e => e.DeliveryCode)
                .HasMaxLength(40)
                .IsUnicode(false);
            entity.Property(e => e.FailureOrPartialReason).HasMaxLength(500);
            entity.Property(e => e.QrcodeValue)
                .HasMaxLength(255)
                .HasColumnName("QRCodeValue");
            entity.Property(e => e.Status)
                .HasMaxLength(25)
                .IsUnicode(false)
                .HasDefaultValue("ASSIGNED");

            entity.HasOne(d => d.DeliveryStaff).WithMany(p => p.DeliveryOrders)
                .HasForeignKey(d => d.DeliveryStaffId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_Deliveries_Users");

            entity.HasOne(d => d.Request).WithMany(p => p.DeliveryOrders)
                .HasForeignKey(d => d.RequestId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_Deliveries_Requests");

            entity.HasOne(d => d.Voucher).WithMany(p => p.DeliveryOrders)
                .HasForeignKey(d => d.VoucherId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_Deliveries_Vouchers");
        });

        modelBuilder.Entity<DiscrepancyReport>(entity =>
        {
            entity.HasKey(e => e.DiscrepancyId).HasName("PK__Discrepa__7462A89239E52E68");

            entity.HasIndex(e => e.ReportCode, "UQ__Discrepa__0EDCD6147BE42BB8").IsUnique();

            entity.Property(e => e.CreatedAt).HasDefaultValueSql("(sysutcdatetime())");
            entity.Property(e => e.DiscrepancyQty).HasComputedColumnSql("([IssuedQty]-[ActualReceivedQty])", true);
            entity.Property(e => e.DiscrepancyType)
                .HasMaxLength(25)
                .IsUnicode(false);
            entity.Property(e => e.Reason).HasMaxLength(500);
            entity.Property(e => e.ReportCode)
                .HasMaxLength(40)
                .IsUnicode(false);
            entity.Property(e => e.ResolutionStatus)
                .HasMaxLength(20)
                .IsUnicode(false)
                .HasDefaultValue("OPEN");

            entity.HasOne(d => d.DeliveryOrder).WithMany(p => p.DiscrepancyReports)
                .HasForeignKey(d => d.DeliveryOrderId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_Discrepancy_Orders");

            entity.HasOne(d => d.ReportedByNavigation).WithMany(p => p.DiscrepancyReportReportedByNavigations)
                .HasForeignKey(d => d.ReportedBy)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_Discrepancy_Reporter");

            entity.HasOne(d => d.ResolvedByNavigation).WithMany(p => p.DiscrepancyReportResolvedByNavigations)
                .HasForeignKey(d => d.ResolvedBy)
                .HasConstraintName("FK_Discrepancy_Resolver");

            entity.HasOne(d => d.SupplyItem).WithMany(p => p.DiscrepancyReports)
                .HasForeignKey(d => d.SupplyItemId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_Discrepancy_Items");
        });

        modelBuilder.Entity<InventoryBatch>(entity =>
        {
            entity.HasKey(e => e.BatchId).HasName("PK__Inventor__5D55CE58CC6C421E");

            entity.HasIndex(e => new { e.WarehouseId, e.SupplyItemId, e.ExpiryDate }, "IX_InventoryBatches_Wh_Item");

            entity.HasIndex(e => e.BatchCode, "UQ__Inventor__B22ADA8EBFD4BBDA").IsUnique();

            entity.Property(e => e.AvailableQty).HasComputedColumnSql("((((([OnHandQty]-[ReservedQty])-[DamagedQty])-[ExpiredQty])-[SafetyReserveQty]))", true);
            entity.Property(e => e.BatchCode)
                .HasMaxLength(50)
                .IsUnicode(false);
            entity.Property(e => e.ReceivedDate).HasDefaultValueSql("(CONVERT([date],getdate()))");
            entity.Property(e => e.RowVer)
                .IsRowVersion()
                .IsConcurrencyToken();
            entity.Property(e => e.UpdatedAt).HasDefaultValueSql("(sysutcdatetime())");

            entity.HasOne(d => d.SupplyItem).WithMany(p => p.InventoryBatches)
                .HasForeignKey(d => d.SupplyItemId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_InventoryBatches_SupplyItems");

            entity.HasOne(d => d.Warehouse).WithMany(p => p.InventoryBatches)
                .HasForeignKey(d => d.WarehouseId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_InventoryBatches_Warehouses");
        });

        modelBuilder.Entity<InventoryTransaction>(entity =>
        {
            entity.HasKey(e => e.TransactionId).HasName("PK__Inventor__55433A6B21AFA20D");

            entity.HasIndex(e => new { e.BatchId, e.PerformedAt }, "IX_InvTransactions_Batch_Date").IsDescending(false, true);

            entity.HasIndex(e => e.TransactionCode, "UQ__Inventor__D85E7026E9755CAE").IsUnique();

            entity.Property(e => e.Note).HasMaxLength(500);
            entity.Property(e => e.PerformedAt).HasDefaultValueSql("(sysutcdatetime())");
            entity.Property(e => e.ReferenceType)
                .HasMaxLength(50)
                .IsUnicode(false);
            entity.Property(e => e.TransactionCode)
                .HasMaxLength(50)
                .IsUnicode(false);
            entity.Property(e => e.TransactionType)
                .HasMaxLength(30)
                .IsUnicode(false);

            entity.HasOne(d => d.Batch).WithMany(p => p.InventoryTransactions)
                .HasForeignKey(d => d.BatchId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_InvTrans_Batches");

            entity.HasOne(d => d.PerformedByNavigation).WithMany(p => p.InventoryTransactions)
                .HasForeignKey(d => d.PerformedBy)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_InvTrans_Users");
        });

        modelBuilder.Entity<Notification>(entity =>
        {
            entity.HasKey(e => e.NotificationId).HasName("PK__Notifica__20CF2E120115CE6E");

            entity.Property(e => e.CreatedAt).HasDefaultValueSql("(sysutcdatetime())");
            entity.Property(e => e.Message).HasMaxLength(500);
            entity.Property(e => e.NotificationType)
                .HasMaxLength(30)
                .IsUnicode(false);
            entity.Property(e => e.ReferenceType)
                .HasMaxLength(50)
                .IsUnicode(false);
            entity.Property(e => e.Title).HasMaxLength(200);

            entity.HasOne(d => d.User).WithMany(p => p.Notifications)
                .HasForeignKey(d => d.UserId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_Notifications_Users");
        });

        modelBuilder.Entity<ReliefRequest>(entity =>
        {
            entity.HasKey(e => e.RequestId).HasName("PK__ReliefRe__33A8517AA06A33E0");

            entity.HasIndex(e => e.AreaId, "IX_ReliefRequests_AreaId");

            entity.HasIndex(e => new { e.Status, e.UrgencyLevel, e.CreatedAt }, "IX_ReliefRequests_Status_Urgency").IsDescending(false, true, false);

            entity.HasIndex(e => e.RequestCode, "UQ__ReliefRe__CBAB82F6D5E47A93").IsUnique();

            entity.Property(e => e.AddressDetail).HasMaxLength(300);
            entity.Property(e => e.ContactName).HasMaxLength(150);
            entity.Property(e => e.ContactPhone)
                .HasMaxLength(20)
                .IsUnicode(false);
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("(sysutcdatetime())");
            entity.Property(e => e.DisasterType).HasMaxLength(80);
            entity.Property(e => e.Latitude).HasColumnType("decimal(9, 6)");
            entity.Property(e => e.Longitude).HasColumnType("decimal(9, 6)");
            entity.Property(e => e.RequestCode)
                .HasMaxLength(40)
                .IsUnicode(false);
            entity.Property(e => e.Status)
                .HasMaxLength(30)
                .IsUnicode(false)
                .HasDefaultValue("PENDING_VERIFICATION");
            entity.Property(e => e.UrgencyLevel).HasDefaultValue((byte)2);

            entity.HasOne(d => d.Area).WithMany(p => p.ReliefRequests)
                .HasForeignKey(d => d.AreaId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_ReliefRequests_Areas");

            entity.HasOne(d => d.DuplicateOfRequest).WithMany(p => p.InverseDuplicateOfRequest)
                .HasForeignKey(d => d.DuplicateOfRequestId)
                .HasConstraintName("FK_ReliefRequests_Dup");

            entity.HasOne(d => d.Requester).WithMany(p => p.ReliefRequests)
                .HasForeignKey(d => d.RequesterId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_ReliefRequests_Users");
        });

        modelBuilder.Entity<ReliefRequestItem>(entity =>
        {
            entity.HasKey(e => e.RequestItemId).HasName("PK__ReliefRe__3F51AD57642ADAE6");

            entity.HasIndex(e => new { e.RequestId, e.SupplyItemId }, "UQ_ReqItems_Req_Item").IsUnique();

            entity.Property(e => e.Note).HasMaxLength(255);

            entity.HasOne(d => d.Request).WithMany(p => p.ReliefRequestItems)
                .HasForeignKey(d => d.RequestId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_ReqItems_Requests");

            entity.HasOne(d => d.SupplyItem).WithMany(p => p.ReliefRequestItems)
                .HasForeignKey(d => d.SupplyItemId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_ReqItems_SupplyItems");
        });

        modelBuilder.Entity<RequestApproval>(entity =>
        {
            entity.HasKey(e => e.ApprovalId).HasName("PK__RequestA__328477F441771DE0");

            entity.Property(e => e.ApprovedAt).HasDefaultValueSql("(sysutcdatetime())");
            entity.Property(e => e.Decision)
                .HasMaxLength(20)
                .IsUnicode(false);
            entity.Property(e => e.Reason).HasMaxLength(500);

            entity.HasOne(d => d.Approver).WithMany(p => p.RequestApprovals)
                .HasForeignKey(d => d.ApproverId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_Approvals_Users");

            entity.HasOne(d => d.Request).WithMany(p => p.RequestApprovals)
                .HasForeignKey(d => d.RequestId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_Approvals_Requests");
        });

        modelBuilder.Entity<RequestVerification>(entity =>
        {
            entity.HasKey(e => e.VerificationId).HasName("PK__RequestV__306D4907A37DC8ED");

            entity.Property(e => e.Notes).HasMaxLength(500);
            entity.Property(e => e.VerificationResult)
                .HasMaxLength(30)
                .IsUnicode(false);
            entity.Property(e => e.VerifiedAt).HasDefaultValueSql("(sysutcdatetime())");

            entity.HasOne(d => d.Request).WithMany(p => p.RequestVerifications)
                .HasForeignKey(d => d.RequestId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_Verifications_Requests");

            entity.HasOne(d => d.Verifier).WithMany(p => p.RequestVerifications)
                .HasForeignKey(d => d.VerifierId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_Verifications_Users");
        });

        modelBuilder.Entity<Role>(entity =>
        {
            entity.HasKey(e => e.RoleId).HasName("PK__Roles__8AFACE1A7D5FC453");

            entity.HasIndex(e => e.RoleCode, "UQ__Roles__D62CB59C5A372B27").IsUnique();

            entity.Property(e => e.Description).HasMaxLength(255);
            entity.Property(e => e.RoleCode)
                .HasMaxLength(50)
                .IsUnicode(false);
            entity.Property(e => e.RoleName).HasMaxLength(100);
        });

        modelBuilder.Entity<StockIssueItem>(entity =>
        {
            entity.HasKey(e => e.IssueItemId).HasName("PK__StockIss__9C2691378615312A");

            entity.HasOne(d => d.Batch).WithMany(p => p.StockIssueItems)
                .HasForeignKey(d => d.BatchId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_IssueItems_Batches");

            entity.HasOne(d => d.SupplyItem).WithMany(p => p.StockIssueItems)
                .HasForeignKey(d => d.SupplyItemId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_IssueItems_SupplyItems");

            entity.HasOne(d => d.Voucher).WithMany(p => p.StockIssueItems)
                .HasForeignKey(d => d.VoucherId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_IssueItems_Vouchers");
        });

        modelBuilder.Entity<StockIssueVoucher>(entity =>
        {
            entity.HasKey(e => e.VoucherId).HasName("PK__StockIss__3AEE792197C160E5");

            entity.HasIndex(e => e.VoucherCode, "UQ__StockIss__7F0ABCA9E7A69544").IsUnique();

            entity.Property(e => e.Note).HasMaxLength(500);
            entity.Property(e => e.QrcodeValue)
                .HasMaxLength(255)
                .HasColumnName("QRCodeValue");
            entity.Property(e => e.Status)
                .HasMaxLength(20)
                .IsUnicode(false)
                .HasDefaultValue("CREATED");
            entity.Property(e => e.VoucherCode)
                .HasMaxLength(40)
                .IsUnicode(false);

            entity.HasOne(d => d.Allocation).WithMany(p => p.StockIssueVouchers)
                .HasForeignKey(d => d.AllocationId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_Vouchers_Allocations");

            entity.HasOne(d => d.Warehouse).WithMany(p => p.StockIssueVouchers)
                .HasForeignKey(d => d.WarehouseId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_Vouchers_Warehouses");

            entity.HasOne(d => d.WarehouseStaff).WithMany(p => p.StockIssueVouchers)
                .HasForeignKey(d => d.WarehouseStaffId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_Vouchers_Users");
        });

        modelBuilder.Entity<SupplyCategory>(entity =>
        {
            entity.HasKey(e => e.CategoryId).HasName("PK__SupplyCa__19093A0BF4B44486");

            entity.HasIndex(e => e.CategoryCode, "UQ__SupplyCa__371BA9559DBFBA21").IsUnique();

            entity.Property(e => e.CategoryCode)
                .HasMaxLength(30)
                .IsUnicode(false);
            entity.Property(e => e.CategoryName).HasMaxLength(100);
            entity.Property(e => e.Description).HasMaxLength(255);
        });

        modelBuilder.Entity<SupplyItem>(entity =>
        {
            entity.HasKey(e => e.SupplyItemId).HasName("PK__SupplyIt__E18B33F88B237BC6");

            entity.HasIndex(e => e.ItemCode, "UQ__SupplyIt__3ECC0FEA6A437D2C").IsUnique();

            entity.Property(e => e.HasExpiryDate).HasDefaultValue(true);
            entity.Property(e => e.IsActive).HasDefaultValue(true);
            entity.Property(e => e.ItemCode)
                .HasMaxLength(40)
                .IsUnicode(false);
            entity.Property(e => e.ItemName).HasMaxLength(150);
            entity.Property(e => e.MinStockAlert).HasDefaultValue(10);
            entity.Property(e => e.Unit).HasMaxLength(30);

            entity.HasOne(d => d.Category).WithMany(p => p.SupplyItems)
                .HasForeignKey(d => d.CategoryId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_SupplyItems_Categories");
        });

        modelBuilder.Entity<User>(entity =>
        {
            entity.HasKey(e => e.UserId).HasName("PK__Users__1788CC4C7F8D1DC4");

            entity.HasIndex(e => e.Username, "UQ__Users__536C85E4E556E5F1").IsUnique();

            entity.HasIndex(e => e.Email, "UQ__Users__A9D10534713A6EFC").IsUnique();

            entity.Property(e => e.CreatedAt).HasDefaultValueSql("(sysutcdatetime())");
            entity.Property(e => e.Email)
                .HasMaxLength(150)
                .IsUnicode(false);
            entity.Property(e => e.FullName).HasMaxLength(150);
            entity.Property(e => e.IsActive).HasDefaultValue(true);
            entity.Property(e => e.LockedReason).HasMaxLength(255);
            entity.Property(e => e.Organization).HasMaxLength(150);
            entity.Property(e => e.PasswordHash).HasMaxLength(255);
            entity.Property(e => e.PhoneNumber)
                .HasMaxLength(20)
                .IsUnicode(false);
            entity.Property(e => e.Username)
                .HasMaxLength(50)
                .IsUnicode(false);
        });

        modelBuilder.Entity<UserRole>(entity =>
        {
            entity.HasKey(e => new { e.UserId, e.RoleId }).HasName("PK__UserRole__AF2760AD24A571F5");

            entity.Property(e => e.AssignedAt).HasDefaultValueSql("(sysutcdatetime())");

            entity.HasOne(d => d.Role).WithMany(p => p.UserRoles)
                .HasForeignKey(d => d.RoleId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_UserRoles_Roles");

            entity.HasOne(d => d.User).WithMany(p => p.UserRoles)
                .HasForeignKey(d => d.UserId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_UserRoles_Users");
        });

        modelBuilder.Entity<VwAvailableInventoryByWarehouse>(entity =>
        {
            entity
                .HasNoKey()
                .ToView("vw_AvailableInventoryByWarehouse");

            entity.Property(e => e.ItemCode)
                .HasMaxLength(40)
                .IsUnicode(false);
            entity.Property(e => e.ItemName).HasMaxLength(150);
            entity.Property(e => e.Unit).HasMaxLength(30);
            entity.Property(e => e.WarehouseCode)
                .HasMaxLength(30)
                .IsUnicode(false);
            entity.Property(e => e.WarehouseName).HasMaxLength(150);
        });

        modelBuilder.Entity<VwInventoryTransactionReport>(entity =>
        {
            entity
                .HasNoKey()
                .ToView("vw_InventoryTransactionReport");

            entity.Property(e => e.ItemCode)
                .HasMaxLength(40)
                .IsUnicode(false);
            entity.Property(e => e.ItemName).HasMaxLength(150);
            entity.Property(e => e.Unit).HasMaxLength(30);
            entity.Property(e => e.WarehouseName).HasMaxLength(150);
        });

        modelBuilder.Entity<VwRequestStatisticsByArea>(entity =>
        {
            entity
                .HasNoKey()
                .ToView("vw_RequestStatisticsByArea");

            entity.Property(e => e.AreaName).HasMaxLength(150);
            entity.Property(e => e.Province).HasMaxLength(100);
            entity.Property(e => e.Status)
                .HasMaxLength(30)
                .IsUnicode(false);
        });

        modelBuilder.Entity<Warehouse>(entity =>
        {
            entity.HasKey(e => e.WarehouseId).HasName("PK__Warehous__2608AFF9191D6434");

            entity.HasIndex(e => e.WarehouseCode, "UQ__Warehous__1686A056D8F7ED22").IsUnique();

            entity.Property(e => e.Address).HasMaxLength(255);
            entity.Property(e => e.IsActive).HasDefaultValue(true);
            entity.Property(e => e.Latitude).HasColumnType("decimal(9, 6)");
            entity.Property(e => e.Longitude).HasColumnType("decimal(9, 6)");
            entity.Property(e => e.WarehouseCode)
                .HasMaxLength(30)
                .IsUnicode(false);
            entity.Property(e => e.WarehouseName).HasMaxLength(150);

            entity.HasOne(d => d.Area).WithMany(p => p.Warehouses)
                .HasForeignKey(d => d.AreaId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_Warehouses_Areas");

            entity.HasOne(d => d.ManagerUser).WithMany(p => p.Warehouses)
                .HasForeignKey(d => d.ManagerUserId)
                .HasConstraintName("FK_Warehouses_Users");
        });

        modelBuilder.Entity<WarehouseTransferProposal>(entity =>
        {
            entity.HasKey(e => e.TransferId);

            entity.HasIndex(e => e.TransferCode)
                .IsUnique();

            entity.Property(e => e.TransferCode)
                .HasMaxLength(50)
                .IsUnicode(false);

            entity.Property(e => e.Reason)
                .HasMaxLength(300);

            entity.Property(e => e.DistanceKm)
                .HasColumnType("decimal(8, 2)")
                .HasDefaultValue(0m);

            entity.Property(e => e.Status)
                .HasMaxLength(20)
                .IsUnicode(false)
                .HasDefaultValue("PROPOSED");

            entity.Property(e => e.CreatedAt)
                .HasPrecision(0)
                .HasDefaultValueSql("(sysdatetime())");

            entity.Property(e => e.ExecutedAt)
                .HasPrecision(0);

            entity.HasOne(d => d.FromWarehouse)
                .WithMany()
                .HasForeignKey(d => d.FromWarehouseId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_WarehouseTransfers_FromWarehouse");

            entity.HasOne(d => d.ToWarehouse)
                .WithMany()
                .HasForeignKey(d => d.ToWarehouseId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_WarehouseTransfers_ToWarehouse");

            entity.HasOne(d => d.SupplyItem)
                .WithMany()
                .HasForeignKey(d => d.SupplyItemId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_WarehouseTransfers_SupplyItem");

            entity.HasOne(d => d.ExecutedByUser)
                .WithMany()
                .HasForeignKey(d => d.ExecutedByUserId)
                .HasConstraintName("FK_WarehouseTransfers_ExecutedBy");
        });

        OnModelCreatingPartial(modelBuilder);
    }

    partial void OnModelCreatingPartial(ModelBuilder modelBuilder);
}
