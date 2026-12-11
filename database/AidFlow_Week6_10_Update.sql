USE AidFlowDb;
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
    SUM(ib.OnHandQty) AS TotalOnHand,
    SUM(ib.ReservedQty) AS TotalReserved,
    SUM(ib.DamagedQty) AS TotalDamaged,
    SUM(ib.ExpiredQty) AS TotalExpired,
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
