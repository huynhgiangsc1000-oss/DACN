using System;
using System.Collections.Generic;

namespace AidFlow.Web.Models.Entities;

public partial class User
{
    public int UserId { get; set; }

    public string Username { get; set; } = null!;

    public string PasswordHash { get; set; } = null!;

    public string FullName { get; set; } = null!;

    public string Email { get; set; } = null!;

    public string? PhoneNumber { get; set; }

    public string? Organization { get; set; }

    public bool IsActive { get; set; }

    public bool IsLocked { get; set; }

    public string? LockedReason { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime? UpdatedAt { get; set; }

    public virtual ICollection<AiAdvisoryLog> AiAdvisoryLogs { get; set; } = new List<AiAdvisoryLog>();

    public virtual ICollection<AllocationPlan> AllocationPlans { get; set; } = new List<AllocationPlan>();

    public virtual ICollection<AuditLog> AuditLogs { get; set; } = new List<AuditLog>();

    public virtual ICollection<DeliveryOrder> DeliveryOrders { get; set; } = new List<DeliveryOrder>();

    public virtual ICollection<DiscrepancyReport> DiscrepancyReportReportedByNavigations { get; set; } = new List<DiscrepancyReport>();

    public virtual ICollection<DiscrepancyReport> DiscrepancyReportResolvedByNavigations { get; set; } = new List<DiscrepancyReport>();

    public virtual ICollection<InventoryTransaction> InventoryTransactions { get; set; } = new List<InventoryTransaction>();

    public virtual ICollection<Notification> Notifications { get; set; } = new List<Notification>();

    public virtual ICollection<ReliefRequest> ReliefRequests { get; set; } = new List<ReliefRequest>();

    public virtual ICollection<RequestApproval> RequestApprovals { get; set; } = new List<RequestApproval>();

    public virtual ICollection<RequestVerification> RequestVerifications { get; set; } = new List<RequestVerification>();

    public virtual ICollection<StockIssueVoucher> StockIssueVouchers { get; set; } = new List<StockIssueVoucher>();

    public virtual ICollection<UserRole> UserRoles { get; set; } = new List<UserRole>();

    public virtual ICollection<Warehouse> Warehouses { get; set; } = new List<Warehouse>();
}
