-- ============================================================================
-- AidFlow Clean Demo Reset Script
-- Xoa toan bo don cuu tro va giao dich test de bat dau luong moi sach se,
-- nhung giu nguyen du lieu nen: 5 Kho vung mien, 16 Mat hang, 80 Lo hang, Khu vuc & Tai khoan.
-- ============================================================================
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
SET NOCOUNT ON;
GO

BEGIN TRAN;

DELETE FROM dbo.DiscrepancyReports;
DELETE FROM dbo.DeliveryItems;
DELETE FROM dbo.DeliveryOrders;
DELETE FROM dbo.StockIssueItems;
DELETE FROM dbo.StockIssueVouchers;
DELETE FROM dbo.AllocationItems;
DELETE FROM dbo.AllocationPlans;
DELETE FROM dbo.AiAdvisoryLogs;
DELETE FROM dbo.RequestApprovals;
DELETE FROM dbo.RequestVerifications;
DELETE FROM dbo.ReliefRequestItems;

UPDATE dbo.ReliefRequests SET DuplicateOfRequestId = NULL;
DELETE FROM dbo.ReliefRequests;

DELETE FROM dbo.WarehouseTransferProposals;
DELETE FROM dbo.InventoryTransactions;
DELETE FROM dbo.Notifications;
DELETE FROM dbo.AuditLogs;

-- Giai phong toan bo hang giu cho va khoi phuc dinh muc ton/du tru an toan cho cac lo bi thieu
UPDATE b
SET
    b.ReservedQty = 0,
    b.DamagedQty = 0,
    b.ExpiredQty = 0,
    b.SafetyReserveQty = CASE
        WHEN s.MinStockAlert <= 5  THEN 3
        WHEN s.MinStockAlert <= 15 THEN 10
        ELSE 20
    END,
    b.OnHandQty = CASE
        WHEN b.OnHandQty < (s.MinStockAlert + CASE WHEN s.MinStockAlert <= 5 THEN 3 WHEN s.MinStockAlert <= 15 THEN 10 ELSE 20 END)
            THEN CASE
                WHEN s.MinStockAlert <= 5  THEN 15
                WHEN s.MinStockAlert <= 15 THEN 50
                ELSE 120
            END
        ELSE b.OnHandQty
    END,
    b.UpdatedAt = SYSDATETIME()
FROM dbo.InventoryBatches b
INNER JOIN dbo.SupplyItems s ON b.SupplyItemId = s.SupplyItemId;

COMMIT TRAN;
GO

DBCC CHECKIDENT ('dbo.ReliefRequests', RESEED, 0);
DBCC CHECKIDENT ('dbo.AllocationPlans', RESEED, 0);
DBCC CHECKIDENT ('dbo.StockIssueVouchers', RESEED, 0);
DBCC CHECKIDENT ('dbo.DeliveryOrders', RESEED, 0);
DBCC CHECKIDENT ('dbo.DiscrepancyReports', RESEED, 0);
DBCC CHECKIDENT ('dbo.WarehouseTransferProposals', RESEED, 0);
DBCC CHECKIDENT ('dbo.Notifications', RESEED, 0);
GO
