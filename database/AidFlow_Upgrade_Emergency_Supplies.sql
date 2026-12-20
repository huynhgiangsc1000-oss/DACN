-- ============================================================================
-- AidFlow Emergency Supplies Expansion
-- Seed specialized relief supplies & stock batches across all active regional warehouses
-- ============================================================================
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
GO

DECLARE @NewItems TABLE
(
    ItemCode       VARCHAR(40)   NOT NULL,
    ItemName       NVARCHAR(200) NOT NULL,
    Unit           NVARCHAR(30)  NOT NULL,
    CategoryId     INT           NOT NULL,
    MinStockAlert  INT           NOT NULL,
    HasExpiryDate  BIT           NOT NULL
);

INSERT INTO @NewItems (ItemCode, ItemName, Unit, CategoryId, MinStockAlert, HasExpiryDate)
VALUES
    ('ITEM-XUONG-01',    N'Xuồng cứu hộ / Phao bè',                       N'Bộ',    4,  3, 0),
    ('ITEM-DENPIN-01',   N'Đèn pin chống nước & Pin dự phòng',            N'Bộ',    4, 15, 0),
    ('ITEM-MATNA-01',    N'Mặt nạ phòng độc / Lọc khói',                  N'Chiếc', 4, 25, 1),
    ('ITEM-PCCC-01',     N'Bình chữa cháy & Dụng cụ phá dỡ',              N'Bộ',    4, 12, 1),
    ('ITEM-BONG-01',     N'Chăn chống cháy & Bộ sơ cứu bỏng',             N'Bộ',    3, 15, 1),
    ('ITEM-MU-01',       N'Mũ bảo hộ & Găng tay cứu nạn',                 N'Bộ',    4, 20, 0),
    ('ITEM-CANG-01',     N'Cáng cứu thương & Nẹp cố định',                N'Bộ',    3,  8, 0),
    ('ITEM-OXY-01',      N'Bình oxy y tế mini & Bông băng cầm máu',       N'Bộ',    3, 15, 1),
    ('ITEM-LUONGKHO-01', N'Lương khô dinh dưỡng khẩn cấp',                N'Thùng', 1, 25, 1);

INSERT INTO dbo.SupplyItems (CategoryId, ItemCode, ItemName, Unit, MinStockAlert, HasExpiryDate, IsActive)
SELECT ni.CategoryId, ni.ItemCode, ni.ItemName, ni.Unit, ni.MinStockAlert, ni.HasExpiryDate, 1
FROM @NewItems ni
WHERE NOT EXISTS (
    SELECT 1 FROM dbo.SupplyItems s WHERE s.ItemCode = ni.ItemCode
);

-- Seed initial stock batches for every active warehouse & active supply item missing a batch
DECLARE @Today DATE = CAST(GETDATE() AS DATE);
DECLARE @TwoYears DATE = DATEADD(YEAR, 2, @Today);

INSERT INTO dbo.InventoryBatches
(
    BatchCode,
    WarehouseId,
    SupplyItemId,
    ReceivedDate,
    ExpiryDate,
    OnHandQty,
    ReservedQty,
    DamagedQty,
    ExpiredQty,
    SafetyReserveQty,
    UpdatedAt
)
SELECT
    LEFT('BATCH-' + REPLACE(w.WarehouseCode, 'WH-', '') + '-' + CAST(s.SupplyItemId AS VARCHAR(10)), 50),
    w.WarehouseId,
    s.SupplyItemId,
    @Today,
    CASE WHEN s.HasExpiryDate = 1 THEN @TwoYears ELSE NULL END,
    CASE
        WHEN s.MinStockAlert <= 5  THEN 15
        WHEN s.MinStockAlert <= 15 THEN 50
        ELSE 100
    END,
    0,
    0,
    0,
    CASE
        WHEN s.MinStockAlert <= 5  THEN 3
        WHEN s.MinStockAlert <= 15 THEN 10
        ELSE 20
    END,
    SYSDATETIME()
FROM dbo.Warehouses w
CROSS JOIN dbo.SupplyItems s
WHERE w.IsActive = 1
  AND s.IsActive = 1
  AND NOT EXISTS (
      SELECT 1
      FROM dbo.InventoryBatches b
      WHERE b.WarehouseId = w.WarehouseId
        AND b.SupplyItemId = s.SupplyItemId
  );
GO
