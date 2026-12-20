/* ============================================================================
   Nâng cấp CSDL AidFlowDb:
   1. Thêm cột SafetyReserveQty (Tồn dự trữ phòng thiếu) vào dbo.InventoryBatches
      và cập nhật cột tính toán AvailableQty + view vw_AvailableInventoryByWarehouse.
   2. Bổ sung loại giao dịch 'SAFETY_RESERVE' và loại gợi ý AI 'DANGER_EQUIPMENT'.
   3. Bổ sung tọa độ mặc định từ Areas cho các ReliefRequests chưa có tọa độ.
   ============================================================================ */
SET QUOTED_IDENTIFIER ON;
SET ANSI_NULLS ON;
GO

USE AidFlowDb;
GO

IF COL_LENGTH('dbo.InventoryBatches', 'SafetyReserveQty') IS NULL
BEGIN
    ALTER TABLE dbo.InventoryBatches
        ADD SafetyReserveQty INT NOT NULL CONSTRAINT DF_InventoryBatches_SafetyReserve DEFAULT (0);

    IF OBJECT_ID('dbo.CK_InventoryBatches_Available', 'C') IS NOT NULL
        ALTER TABLE dbo.InventoryBatches DROP CONSTRAINT CK_InventoryBatches_Available;

    IF OBJECT_ID('dbo.CK_InventoryBatches_NonNegative', 'C') IS NOT NULL
        ALTER TABLE dbo.InventoryBatches DROP CONSTRAINT CK_InventoryBatches_NonNegative;

    ALTER TABLE dbo.InventoryBatches DROP COLUMN AvailableQty;

    EXEC(N'ALTER TABLE dbo.InventoryBatches ADD AvailableQty AS (OnHandQty - ReservedQty - DamagedQty - ExpiredQty - SafetyReserveQty) PERSISTED;');
    EXEC(N'ALTER TABLE dbo.InventoryBatches ADD CONSTRAINT CK_InventoryBatches_NonNegative CHECK (OnHandQty >= 0 AND ReservedQty >= 0 AND DamagedQty >= 0 AND ExpiredQty >= 0 AND SafetyReserveQty >= 0);');
    EXEC(N'ALTER TABLE dbo.InventoryBatches ADD CONSTRAINT CK_InventoryBatches_Available CHECK ((OnHandQty - ReservedQty - DamagedQty - ExpiredQty - SafetyReserveQty) >= 0);');

    -- Trích lập 10% tồn khả dụng ban đầu làm dự trữ phòng thiếu cho các lô mẫu
    EXEC(N'
        UPDATE dbo.InventoryBatches
        SET SafetyReserveQty = CAST((OnHandQty - ReservedQty - DamagedQty - ExpiredQty) * 0.10 AS INT)
        WHERE SafetyReserveQty = 0
          AND (OnHandQty - ReservedQty - DamagedQty - ExpiredQty) >= 20;
    ');
END
GO

ALTER VIEW dbo.vw_AvailableInventoryByWarehouse AS
SELECT
    w.WarehouseId,
    w.WarehouseCode,
    w.WarehouseName,
    si.SupplyItemId,
    si.ItemCode,
    si.ItemName,
    si.Unit,
    SUM(ib.OnHandQty)        AS TotalOnHand,
    SUM(ib.ReservedQty)      AS TotalReserved,
    SUM(ib.DamagedQty)       AS TotalDamaged,
    SUM(ib.ExpiredQty)       AS TotalExpired,
    SUM(ib.SafetyReserveQty) AS TotalSafetyReserve,
    SUM(CASE
        WHEN ib.ExpiryDate IS NOT NULL AND ib.ExpiryDate < CAST(GETDATE() AS DATE) THEN 0
        ELSE ib.AvailableQty
    END) AS TotalAvailable,
    MIN(CASE
        WHEN ib.AvailableQty > 0
            AND (ib.ExpiryDate IS NULL OR ib.ExpiryDate >= CAST(GETDATE() AS DATE))
        THEN ib.ExpiryDate
    END) AS NearestExpiryDate
FROM dbo.InventoryBatches ib
JOIN dbo.Warehouses w ON ib.WarehouseId = w.WarehouseId
JOIN dbo.SupplyItems si ON ib.SupplyItemId = si.SupplyItemId
GROUP BY
    w.WarehouseId,
    w.WarehouseCode,
    w.WarehouseName,
    si.SupplyItemId,
    si.ItemCode,
    si.ItemName,
    si.Unit;
GO

IF OBJECT_ID('dbo.CK_InvTrans_Type', 'C') IS NOT NULL
    ALTER TABLE dbo.InventoryTransactions DROP CONSTRAINT CK_InvTrans_Type;
GO

ALTER TABLE dbo.InventoryTransactions
    ADD CONSTRAINT CK_InvTrans_Type CHECK (
        TransactionType IN ('IMPORT', 'EXPORT', 'ADJUST', 'RESERVE', 'RELEASE_RESERVE', 'MARK_DAMAGED', 'MARK_EXPIRED', 'SAFETY_RESERVE')
    );
GO

IF OBJECT_ID('dbo.CK_AiLogs_Type', 'C') IS NOT NULL
    ALTER TABLE dbo.AiAdvisoryLogs DROP CONSTRAINT CK_AiLogs_Type;
GO

ALTER TABLE dbo.AiAdvisoryLogs
    ADD CONSTRAINT CK_AiLogs_Type CHECK (
        AdvisoryType IN ('CLASSIFY', 'SUMMARIZE', 'PRIORITY', 'ALLOCATION', 'DUPLICATE_CHECK', 'DANGER_EQUIPMENT')
    );
GO

UPDATE rr
SET rr.Latitude = a.Latitude,
    rr.Longitude = a.Longitude
FROM dbo.ReliefRequests rr
JOIN dbo.Areas a ON rr.AreaId = a.AreaId
WHERE rr.Latitude IS NULL OR rr.Longitude IS NULL;
GO
