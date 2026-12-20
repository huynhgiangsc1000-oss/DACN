/* ============================================================================
   Bổ sung 4 kho cứu trợ vùng miền (Hà Nội, Quảng Trị, TP.HCM, Cần Thơ)
   cùng tồn kho theo lô và dự trữ phòng thiếu để demo định tuyến kho gần nhất.
   ============================================================================ */
SET QUOTED_IDENTIFIER ON;
SET ANSI_NULLS ON;
GO

USE AidFlowDb;
GO

DECLARE @KhoUserId INT = (SELECT TOP 1 UserId FROM dbo.Users WHERE Username = 'kho01');
IF @KhoUserId IS NULL
    SET @KhoUserId = (SELECT TOP 1 UserId FROM dbo.Users ORDER BY UserId);

DECLARE @AreaHN INT  = (SELECT AreaId FROM dbo.Areas WHERE AreaCode = 'VN-HN');
DECLARE @AreaQT INT  = (SELECT AreaId FROM dbo.Areas WHERE AreaCode = 'VN-QT');
DECLARE @AreaHCM INT = (SELECT AreaId FROM dbo.Areas WHERE AreaCode = 'VN-HCM');
DECLARE @AreaCT INT  = (SELECT AreaId FROM dbo.Areas WHERE AreaCode = 'VN-CT');

IF NOT EXISTS (SELECT 1 FROM dbo.Warehouses WHERE WarehouseCode = 'WH-HN-01')
    INSERT INTO dbo.Warehouses (WarehouseCode, WarehouseName, AreaId, Address, Latitude, Longitude, ManagerUserId, IsActive)
    VALUES ('WH-HN-01', N'Kho Cứu Trợ Miền Bắc - Hà Nội', @AreaHN, N'Số 88 Giải Phóng, Hoàng Mai, Hà Nội', 21.028500, 105.854200, @KhoUserId, 1);

IF NOT EXISTS (SELECT 1 FROM dbo.Warehouses WHERE WarehouseCode = 'WH-QT-01')
    INSERT INTO dbo.Warehouses (WarehouseCode, WarehouseName, AreaId, Address, Latitude, Longitude, ManagerUserId, IsActive)
    VALUES ('WH-QT-01', N'Kho Cứu Trợ Bắc Trung Bộ - Quảng Trị', @AreaQT, N'Quốc lộ 1A, TP. Đông Hà, Quảng Trị', 16.816300, 107.100300, @KhoUserId, 1);

IF NOT EXISTS (SELECT 1 FROM dbo.Warehouses WHERE WarehouseCode = 'WH-HCM-01')
    INSERT INTO dbo.Warehouses (WarehouseCode, WarehouseName, AreaId, Address, Latitude, Longitude, ManagerUserId, IsActive)
    VALUES ('WH-HCM-01', N'Kho Tổng Cứu Trợ Miền Nam - TP.HCM', @AreaHCM, N'Số 250 Xa Lộ Hà Nội, TP. Thủ Đức, TP. Hồ Chí Minh', 10.823100, 106.629700, @KhoUserId, 1);

IF NOT EXISTS (SELECT 1 FROM dbo.Warehouses WHERE WarehouseCode = 'WH-CT-01')
    INSERT INTO dbo.Warehouses (WarehouseCode, WarehouseName, AreaId, Address, Latitude, Longitude, ManagerUserId, IsActive)
    VALUES ('WH-CT-01', N'Kho Cứu Trợ Tây Nam Bộ - Cần Thơ', @AreaCT, N'Số 45 Nguyễn Văn Cừ, Ninh Kiều, Cần Thơ', 10.045200, 105.746900, @KhoUserId, 1);

DECLARE @Batches TABLE (
    BatchCode        VARCHAR(50),
    WarehouseCode    VARCHAR(30),
    ItemCode         VARCHAR(40),
    ExpiryDate       DATE,
    OnHandQty        INT,
    SafetyReserveQty INT
);

INSERT INTO @Batches (BatchCode, WarehouseCode, ItemCode, ExpiryDate, OnHandQty, SafetyReserveQty) VALUES
-- Miền Bắc - Hà Nội (tồn kho lớn)
('BATCH-HN-MI-202612',   'WH-HN-01',  'ITEM-MI-01',   '2027-08-01', 420, 45),
('BATCH-HN-GAO-202612',  'WH-HN-01',  'ITEM-GAO-01',  '2027-12-01', 260, 30),
('BATCH-HN-NUOC-202612', 'WH-HN-01',  'ITEM-NUOC-01', '2027-10-01', 380, 40),
('BATCH-HN-YTE-202612',  'WH-HN-01',  'ITEM-YTE-01',  '2028-02-01', 140, 15),
('BATCH-HN-AP-202612',   'WH-HN-01',  'ITEM-AP-01',   NULL,         180, 20),

-- Bắc Trung Bộ - Quảng Trị (tồn vừa phải để demo huy động dự trữ + chuyển tiếp kho Đà Nẵng khi thiếu)
('BATCH-QT-MI-202612',   'WH-QT-01',  'ITEM-MI-01',   '2027-07-01', 120, 18),
('BATCH-QT-GAO-202612',  'WH-QT-01',  'ITEM-GAO-01',  '2027-11-01',  80, 12),
('BATCH-QT-NUOC-202612', 'WH-QT-01',  'ITEM-NUOC-01', '2027-09-01',  60, 12),
('BATCH-QT-YTE-202612',  'WH-QT-01',  'ITEM-YTE-01',  '2028-01-01',  45,  8),
('BATCH-QT-AP-202612',   'WH-QT-01',  'ITEM-AP-01',   NULL,          35, 10),

-- Miền Nam - TP.HCM (tồn kho lớn)
('BATCH-HCM-MI-202612',   'WH-HCM-01', 'ITEM-MI-01',   '2027-09-01', 550, 55),
('BATCH-HCM-GAO-202612',  'WH-HCM-01', 'ITEM-GAO-01',  '2027-12-15', 340, 35),
('BATCH-HCM-NUOC-202612', 'WH-HCM-01', 'ITEM-NUOC-01', '2027-11-01', 500, 50),
('BATCH-HCM-YTE-202612',  'WH-HCM-01', 'ITEM-YTE-01',  '2028-03-01', 190, 20),
('BATCH-HCM-AP-202612',   'WH-HCM-01', 'ITEM-AP-01',   NULL,         220, 25),

-- Tây Nam Bộ - Cần Thơ
('BATCH-CT-MI-202612',   'WH-CT-01',  'ITEM-MI-01',   '2027-08-15', 240, 25),
('BATCH-CT-GAO-202612',  'WH-CT-01',  'ITEM-GAO-01',  '2027-12-01', 210, 22),
('BATCH-CT-NUOC-202612', 'WH-CT-01',  'ITEM-NUOC-01', '2027-10-01', 260, 30),
('BATCH-CT-YTE-202612',  'WH-CT-01',  'ITEM-YTE-01',  '2028-01-15',  95, 10),
('BATCH-CT-AP-202612',   'WH-CT-01',  'ITEM-AP-01',   NULL,         160, 20);

INSERT INTO dbo.InventoryBatches (
    BatchCode, WarehouseId, SupplyItemId, ReceivedDate, ExpiryDate,
    OnHandQty, ReservedQty, DamagedQty, ExpiredQty, SafetyReserveQty
)
SELECT
    b.BatchCode,
    w.WarehouseId,
    si.SupplyItemId,
    CAST(GETDATE() AS DATE),
    b.ExpiryDate,
    b.OnHandQty,
    0,
    0,
    0,
    b.SafetyReserveQty
FROM @Batches b
JOIN dbo.Warehouses w ON w.WarehouseCode = b.WarehouseCode
JOIN dbo.SupplyItems si ON si.ItemCode = b.ItemCode
WHERE NOT EXISTS (
    SELECT 1 FROM dbo.InventoryBatches ib WHERE ib.BatchCode = b.BatchCode
);
GO
