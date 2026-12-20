/* ============================================================================
   HỆ THỐNG ĐIỀU PHỐI CỨU TRỢ VÀ QUẢN LÝ CHUỖI CUNG ỨNG KHẨN CẤP - AIDFLOW
   DBMS: Microsoft SQL Server (T-SQL)
   Mô tả: Thiết kế CSDL bám sát quy trình nghiệp vụ và quy định QĐ01 - QĐ14
   ============================================================================ */

IF DB_ID(N'AidFlowDb') IS NULL
BEGIN
    CREATE DATABASE AidFlowDb;
END
GO

USE AidFlowDb;
GO

/* ============================================================================
   1. PHÂN HỆ NGƯỜI DÙNG, PHÂN QUYỀN & DANH MỤC DÙNG CHUNG
   ============================================================================ */

CREATE TABLE dbo.Roles (
    RoleId          INT IDENTITY(1,1) PRIMARY KEY,
    RoleCode        VARCHAR(50) NOT NULL UNIQUE,   -- REQUESTER, VERIFIER, COORDINATOR, WAREHOUSE, DELIVERY, ADMIN
    RoleName        NVARCHAR(100) NOT NULL,
    Description     NVARCHAR(255) NULL
);

CREATE TABLE dbo.Users (
    UserId          INT IDENTITY(1,1) PRIMARY KEY,
    Username        VARCHAR(50) NOT NULL UNIQUE,
    PasswordHash    NVARCHAR(255) NOT NULL,
    FullName        NVARCHAR(150) NOT NULL,
    Email           VARCHAR(150) NOT NULL UNIQUE,
    PhoneNumber     VARCHAR(20) NULL,
    Organization    NVARCHAR(150) NULL,
    IsActive        BIT NOT NULL DEFAULT 1,
    IsLocked        BIT NOT NULL DEFAULT 0,
    LockedReason    NVARCHAR(255) NULL,
    CreatedAt       DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME(),
    UpdatedAt       DATETIME2 NULL
);

CREATE TABLE dbo.UserRoles (
    UserId          INT NOT NULL,
    RoleId          INT NOT NULL,
    AssignedAt      DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME(),
    PRIMARY KEY (UserId, RoleId),
    CONSTRAINT FK_UserRoles_Users FOREIGN KEY (UserId) REFERENCES dbo.Users(UserId),
    CONSTRAINT FK_UserRoles_Roles FOREIGN KEY (RoleId) REFERENCES dbo.Roles(RoleId)
);

CREATE TABLE dbo.Areas (
    AreaId          INT IDENTITY(1,1) PRIMARY KEY,
    AreaCode        VARCHAR(30) NOT NULL UNIQUE,
    AreaName        NVARCHAR(150) NOT NULL,
    Province        NVARCHAR(100) NOT NULL,
    District        NVARCHAR(100) NULL,
    Ward            NVARCHAR(100) NULL,
    Latitude        DECIMAL(9,6) NULL,             -- Phục vụ bản đồ OpenStreetMap
    Longitude       DECIMAL(9,6) NULL,
    IsActive        BIT NOT NULL DEFAULT 1
);

-- QĐ12: Nhật ký hoạt động & các giao dịch quan trọng để kiểm tra, truy vết
CREATE TABLE dbo.AuditLogs (
    AuditLogId      BIGINT IDENTITY(1,1) PRIMARY KEY,
    UserId          INT NULL,
    Action          VARCHAR(80) NOT NULL,          -- CREATE, VERIFY, APPROVE, REJECT, ALLOCATE, ISSUE, DELIVER, LOCK_USER...
    EntityName      VARCHAR(80) NOT NULL,
    EntityId        VARCHAR(50) NOT NULL,
    OldDataJson     NVARCHAR(MAX) NULL,
    NewDataJson     NVARCHAR(MAX) NULL,
    Reason          NVARCHAR(500) NULL,
    IpAddress       VARCHAR(45) NULL,
    CreatedAt       DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME(),
    CONSTRAINT FK_AuditLogs_Users FOREIGN KEY (UserId) REFERENCES dbo.Users(UserId)
);

/* ============================================================================
   2. PHÂN HỆ KHO & HÀNG CỨU TRỢ (QĐ05, QĐ06, QĐ07, QĐ08)
   ============================================================================ */

CREATE TABLE dbo.SupplyCategories (
    CategoryId      INT IDENTITY(1,1) PRIMARY KEY,
    CategoryCode    VARCHAR(30) NOT NULL UNIQUE,
    CategoryName    NVARCHAR(100) NOT NULL,
    Description     NVARCHAR(255) NULL
);

CREATE TABLE dbo.SupplyItems (
    SupplyItemId    INT IDENTITY(1,1) PRIMARY KEY,
    CategoryId      INT NOT NULL,
    ItemCode        VARCHAR(40) NOT NULL UNIQUE,
    ItemName        NVARCHAR(150) NOT NULL,
    Unit            NVARCHAR(30) NOT NULL,         -- Thùng, Kg, Chai, Hộp, Bộ...
    MinStockAlert   INT NOT NULL DEFAULT 10,
    HasExpiryDate   BIT NOT NULL DEFAULT 1,
    IsActive        BIT NOT NULL DEFAULT 1,
    CONSTRAINT FK_SupplyItems_Categories FOREIGN KEY (CategoryId) REFERENCES dbo.SupplyCategories(CategoryId),
    CONSTRAINT CK_SupplyItems_MinStock CHECK (MinStockAlert >= 0)
);

CREATE TABLE dbo.Warehouses (
    WarehouseId     INT IDENTITY(1,1) PRIMARY KEY,
    WarehouseCode   VARCHAR(30) NOT NULL UNIQUE,
    WarehouseName   NVARCHAR(150) NOT NULL,
    AreaId          INT NOT NULL,
    Address         NVARCHAR(255) NOT NULL,
    Latitude        DECIMAL(9,6) NULL,
    Longitude       DECIMAL(9,6) NULL,
    ManagerUserId   INT NULL,
    IsActive        BIT NOT NULL DEFAULT 1,
    CONSTRAINT FK_Warehouses_Areas FOREIGN KEY (AreaId) REFERENCES dbo.Areas(AreaId),
    CONSTRAINT FK_Warehouses_Users FOREIGN KEY (ManagerUserId) REFERENCES dbo.Users(UserId)
);

-- Quản lý tồn kho theo lô để theo dõi hạn sử dụng, giữ chỗ và hàng hỏng/hết hạn
CREATE TABLE dbo.InventoryBatches (
    BatchId         INT IDENTITY(1,1) PRIMARY KEY,
    BatchCode       VARCHAR(50) NOT NULL UNIQUE,
    WarehouseId     INT NOT NULL,
    SupplyItemId    INT NOT NULL,
    ReceivedDate    DATE NOT NULL DEFAULT CAST(GETDATE() AS DATE),
    ExpiryDate      DATE NULL,
    OnHandQty       INT NOT NULL DEFAULT 0,        -- Thực tồn trong kho
    ReservedQty     INT NOT NULL DEFAULT 0,        -- QĐ06: Đã giữ chỗ cho yêu cầu đã phân bổ
    DamagedQty      INT NOT NULL DEFAULT 0,        -- QĐ08: Hàng hư hỏng (không được phân bổ)
    ExpiredQty      INT NOT NULL DEFAULT 0,        -- QĐ08: Hàng hết hạn (không được phân bổ)
    SafetyReserveQty INT NOT NULL DEFAULT 0,       -- Hàng dự trữ phòng thiếu (chỉ xuất khi huy động khẩn)
    AvailableQty    AS (OnHandQty - ReservedQty - DamagedQty - ExpiredQty - SafetyReserveQty) PERSISTED,
    RowVer          ROWVERSION NOT NULL,           -- Chống xung đột khi phân bổ đồng thời
    UpdatedAt       DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME(),
    CONSTRAINT FK_InventoryBatches_Warehouses FOREIGN KEY (WarehouseId) REFERENCES dbo.Warehouses(WarehouseId),
    CONSTRAINT FK_InventoryBatches_SupplyItems FOREIGN KEY (SupplyItemId) REFERENCES dbo.SupplyItems(SupplyItemId),
    CONSTRAINT CK_InventoryBatches_NonNegative CHECK (
        OnHandQty >= 0 AND ReservedQty >= 0 AND DamagedQty >= 0 AND ExpiredQty >= 0 AND SafetyReserveQty >= 0
    ),
    -- QĐ05 & QĐ06 & QĐ08: Không cho phép giữ chỗ/xuất vượt quá tồn khả dụng
    CONSTRAINT CK_InventoryBatches_Available CHECK (
        (OnHandQty - ReservedQty - DamagedQty - ExpiredQty - SafetyReserveQty) >= 0
    )
);

-- QĐ07 & QĐ14: Mọi giao dịch nhập/xuất/điều chỉnh phải ghi nhận thực tế
CREATE TABLE dbo.InventoryTransactions (
    TransactionId   BIGINT IDENTITY(1,1) PRIMARY KEY,
    TransactionCode VARCHAR(50) NOT NULL UNIQUE,
    BatchId         INT NOT NULL,
    TransactionType VARCHAR(30) NOT NULL,          -- IMPORT, EXPORT, ADJUST, RESERVE, RELEASE_RESERVE, MARK_DAMAGED, MARK_EXPIRED, SAFETY_RESERVE
    Quantity        INT NOT NULL,
    BeforeOnHand    INT NOT NULL,
    AfterOnHand     INT NOT NULL,
    ReferenceType   VARCHAR(50) NULL,              -- ALLOCATION, STOCK_ISSUE, DISCREPANCY, MANUAL
    ReferenceId     INT NULL,
    PerformedBy     INT NOT NULL,
    PerformedAt     DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME(),
    Note            NVARCHAR(500) NULL,
    CONSTRAINT FK_InvTrans_Batches FOREIGN KEY (BatchId) REFERENCES dbo.InventoryBatches(BatchId),
    CONSTRAINT FK_InvTrans_Users FOREIGN KEY (PerformedBy) REFERENCES dbo.Users(UserId),
    CONSTRAINT CK_InvTrans_Qty CHECK (Quantity > 0),
    CONSTRAINT CK_InvTrans_Type CHECK (
        TransactionType IN ('IMPORT', 'EXPORT', 'ADJUST', 'RESERVE', 'RELEASE_RESERVE', 'MARK_DAMAGED', 'MARK_EXPIRED', 'SAFETY_RESERVE')
    )
);

/* ============================================================================
   3. PHÂN HỆ YÊU CẦU CỨU TRỢ, XÁC MINH & PHÊ DUYỆT (QĐ01 - QĐ04)
   ============================================================================ */

CREATE TABLE dbo.ReliefRequests (
    RequestId           INT IDENTITY(1,1) PRIMARY KEY,
    RequestCode         VARCHAR(40) NOT NULL UNIQUE,   -- QĐ01: Mã định danh duy nhất
    RequesterId         INT NOT NULL,
    AreaId              INT NOT NULL,
    ContactName         NVARCHAR(150) NOT NULL,
    ContactPhone        VARCHAR(20) NOT NULL,
    AddressDetail       NVARCHAR(300) NOT NULL,
    Latitude            DECIMAL(9,6) NULL,
    Longitude           DECIMAL(9,6) NULL,
    DisasterType        NVARCHAR(80) NOT NULL,         -- Bão lũ, Sạt lở, Hỏa hoạn...
    Description         NVARCHAR(MAX) NOT NULL,        -- QĐ02: Thông tin thiệt hại bắt buộc
    AffectedPeopleCount INT NOT NULL,
    UrgencyLevel        TINYINT NOT NULL DEFAULT 2,    -- 1: Thấp, 2: Trung bình, 3: Cao, 4: Khẩn cấp
    Status              VARCHAR(30) NOT NULL DEFAULT 'PENDING_VERIFICATION',
    IsPotentialDuplicate BIT NOT NULL DEFAULT 0,
    DuplicateOfRequestId INT NULL,
    CreatedAt           DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME(),
    UpdatedAt           DATETIME2 NULL,
    CONSTRAINT FK_ReliefRequests_Users FOREIGN KEY (RequesterId) REFERENCES dbo.Users(UserId),
    CONSTRAINT FK_ReliefRequests_Areas FOREIGN KEY (AreaId) REFERENCES dbo.Areas(AreaId),
    CONSTRAINT FK_ReliefRequests_Dup FOREIGN KEY (DuplicateOfRequestId) REFERENCES dbo.ReliefRequests(RequestId),
    CONSTRAINT CK_ReliefRequests_People CHECK (AffectedPeopleCount > 0),
    CONSTRAINT CK_ReliefRequests_Urgency CHECK (UrgencyLevel BETWEEN 1 AND 4),
    CONSTRAINT CK_ReliefRequests_Status CHECK (
        Status IN (
            'DRAFT', 'PENDING_VERIFICATION', 'NEED_MORE_INFO',
            'VERIFIED', 'APPROVED', 'REJECTED',
            'ALLOCATED', 'DELIVERING', 'PARTIAL_DELIVERED', 'COMPLETED', 'CANCELLED'
        )
    )
);

CREATE TABLE dbo.ReliefRequestItems (
    RequestItemId   INT IDENTITY(1,1) PRIMARY KEY,
    RequestId       INT NOT NULL,
    SupplyItemId    INT NOT NULL,
    RequestedQty    INT NOT NULL,
    VerifiedQty     INT NULL,
    Note            NVARCHAR(255) NULL,
    CONSTRAINT FK_ReqItems_Requests FOREIGN KEY (RequestId) REFERENCES dbo.ReliefRequests(RequestId),
    CONSTRAINT FK_ReqItems_SupplyItems FOREIGN KEY (SupplyItemId) REFERENCES dbo.SupplyItems(SupplyItemId),
    CONSTRAINT UQ_ReqItems_Req_Item UNIQUE (RequestId, SupplyItemId),
    CONSTRAINT CK_ReqItems_Qty CHECK (RequestedQty > 0 AND (VerifiedQty IS NULL OR VerifiedQty >= 0))
);

CREATE TABLE dbo.RequestVerifications (
    VerificationId    INT IDENTITY(1,1) PRIMARY KEY,
    RequestId         INT NOT NULL,
    VerifierId        INT NOT NULL,
    VerificationResult VARCHAR(30) NOT NULL,       -- VALID, INVALID, NEED_MORE_INFO
    SuggestedPriority TINYINT NOT NULL,
    Notes             NVARCHAR(500) NOT NULL,
    VerifiedAt        DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME(),
    CONSTRAINT FK_Verifications_Requests FOREIGN KEY (RequestId) REFERENCES dbo.ReliefRequests(RequestId),
    CONSTRAINT FK_Verifications_Users FOREIGN KEY (VerifierId) REFERENCES dbo.Users(UserId),
    CONSTRAINT CK_Verifications_Result CHECK (VerificationResult IN ('VALID', 'INVALID', 'NEED_MORE_INFO')),
    CONSTRAINT CK_Verifications_Priority CHECK (SuggestedPriority BETWEEN 1 AND 4)
);

-- QĐ04: Mọi hoạt động phê duyệt hoặc từ chối phải lưu người thực hiện, thời gian và lý do
CREATE TABLE dbo.RequestApprovals (
    ApprovalId      INT IDENTITY(1,1) PRIMARY KEY,
    RequestId       INT NOT NULL,
    ApproverId      INT NOT NULL,
    Decision        VARCHAR(20) NOT NULL,          -- APPROVED, REJECTED, NEED_MORE_INFO
    Reason          NVARCHAR(500) NOT NULL,
    ApprovedAt      DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME(),
    CONSTRAINT FK_Approvals_Requests FOREIGN KEY (RequestId) REFERENCES dbo.ReliefRequests(RequestId),
    CONSTRAINT FK_Approvals_Users FOREIGN KEY (ApproverId) REFERENCES dbo.Users(UserId),
    CONSTRAINT CK_Approvals_Decision CHECK (Decision IN ('APPROVED', 'REJECTED', 'NEED_MORE_INFO'))
);

/* ============================================================================
   4. PHÂN HỆ PHÂN BỔ HÀNG CỨU TRỢ (QĐ03, QĐ05, QĐ06)
   ============================================================================ */

CREATE TABLE dbo.AllocationPlans (
    AllocationId    INT IDENTITY(1,1) PRIMARY KEY,
    AllocationCode  VARCHAR(40) NOT NULL UNIQUE,
    RequestId       INT NOT NULL,
    CoordinatorId   INT NOT NULL,
    Status          VARCHAR(20) NOT NULL DEFAULT 'CONFIRMED', -- DRAFT, CONFIRMED, ISSUED, CANCELLED
    CreatedAt       DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME(),
    UpdatedAt       DATETIME2 NULL,
    Note            NVARCHAR(500) NULL,
    CONSTRAINT FK_Allocations_Requests FOREIGN KEY (RequestId) REFERENCES dbo.ReliefRequests(RequestId),
    CONSTRAINT FK_Allocations_Users FOREIGN KEY (CoordinatorId) REFERENCES dbo.Users(UserId),
    CONSTRAINT CK_Allocations_Status CHECK (Status IN ('DRAFT', 'CONFIRMED', 'ISSUED', 'CANCELLED'))
);

CREATE TABLE dbo.AllocationItems (
    AllocationItemId INT IDENTITY(1,1) PRIMARY KEY,
    AllocationId     INT NOT NULL,
    BatchId          INT NOT NULL,
    SupplyItemId     INT NOT NULL,
    AllocatedQty     INT NOT NULL,
    IssuedQty        INT NOT NULL DEFAULT 0,
    CONSTRAINT FK_AllocItems_Allocations FOREIGN KEY (AllocationId) REFERENCES dbo.AllocationPlans(AllocationId),
    CONSTRAINT FK_AllocItems_Batches FOREIGN KEY (BatchId) REFERENCES dbo.InventoryBatches(BatchId),
    CONSTRAINT FK_AllocItems_SupplyItems FOREIGN KEY (SupplyItemId) REFERENCES dbo.SupplyItems(SupplyItemId),
    CONSTRAINT CK_AllocItems_Qty CHECK (AllocatedQty > 0 AND IssuedQty >= 0 AND IssuedQty <= AllocatedQty)
);

/* ============================================================================
   5. PHÂN HỆ XUẤT KHO, VẬN CHUYỂN & BÀN GIAO (QĐ07, QĐ09, QĐ10, QĐ11)
   ============================================================================ */

CREATE TABLE dbo.StockIssueVouchers (
    VoucherId        INT IDENTITY(1,1) PRIMARY KEY,
    VoucherCode      VARCHAR(40) NOT NULL UNIQUE,
    AllocationId     INT NOT NULL,
    WarehouseId      INT NOT NULL,
    WarehouseStaffId INT NOT NULL,
    QRCodeValue      NVARCHAR(255) NULL,           -- Tính năng nâng cao: QR phiếu xuất
    Status           VARCHAR(20) NOT NULL DEFAULT 'CREATED', -- CREATED, ISSUED, CANCELLED
    IssuedAt         DATETIME2 NULL,
    Note             NVARCHAR(500) NULL,
    CONSTRAINT FK_Vouchers_Allocations FOREIGN KEY (AllocationId) REFERENCES dbo.AllocationPlans(AllocationId),
    CONSTRAINT FK_Vouchers_Warehouses FOREIGN KEY (WarehouseId) REFERENCES dbo.Warehouses(WarehouseId),
    CONSTRAINT FK_Vouchers_Users FOREIGN KEY (WarehouseStaffId) REFERENCES dbo.Users(UserId),
    CONSTRAINT CK_Vouchers_Status CHECK (Status IN ('CREATED', 'ISSUED', 'CANCELLED'))
);

CREATE TABLE dbo.StockIssueItems (
    IssueItemId      INT IDENTITY(1,1) PRIMARY KEY,
    VoucherId        INT NOT NULL,
    BatchId          INT NOT NULL,
    SupplyItemId     INT NOT NULL,
    PlannedQty       INT NOT NULL,
    ActualIssuedQty  INT NOT NULL,
    CONSTRAINT FK_IssueItems_Vouchers FOREIGN KEY (VoucherId) REFERENCES dbo.StockIssueVouchers(VoucherId),
    CONSTRAINT FK_IssueItems_Batches FOREIGN KEY (BatchId) REFERENCES dbo.InventoryBatches(BatchId),
    CONSTRAINT FK_IssueItems_SupplyItems FOREIGN KEY (SupplyItemId) REFERENCES dbo.SupplyItems(SupplyItemId),
    CONSTRAINT CK_IssueItems_Qty CHECK (PlannedQty > 0 AND ActualIssuedQty >= 0)
);

-- QĐ09: Mỗi lần giao hàng phải gắn với yêu cầu cứu trợ và phiếu xuất hàng tương ứng
CREATE TABLE dbo.DeliveryOrders (
    DeliveryOrderId       INT IDENTITY(1,1) PRIMARY KEY,
    DeliveryCode          VARCHAR(40) NOT NULL UNIQUE,
    RequestId             INT NOT NULL,
    VoucherId             INT NOT NULL,
    DeliveryStaffId       INT NOT NULL,
    QRCodeValue           NVARCHAR(255) NULL,
    Status                VARCHAR(25) NOT NULL DEFAULT 'ASSIGNED', -- ASSIGNED, IN_TRANSIT, DELIVERED, PARTIAL, FAILED
    AssignedAt            DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME(),
    StartedAt             DATETIME2 NULL,
    CompletedAt           DATETIME2 NULL,
    FailureOrPartialReason NVARCHAR(500) NULL,     -- QĐ10: Ghi nhận nguyên nhân nếu thất bại/một phần
    ConfirmedByRequester  BIT NOT NULL DEFAULT 0,
    RequesterConfirmedAt  DATETIME2 NULL,
    CONSTRAINT FK_Deliveries_Requests FOREIGN KEY (RequestId) REFERENCES dbo.ReliefRequests(RequestId),
    CONSTRAINT FK_Deliveries_Vouchers FOREIGN KEY (VoucherId) REFERENCES dbo.StockIssueVouchers(VoucherId),
    CONSTRAINT FK_Deliveries_Users FOREIGN KEY (DeliveryStaffId) REFERENCES dbo.Users(UserId),
    CONSTRAINT CK_Deliveries_Status CHECK (Status IN ('ASSIGNED', 'IN_TRANSIT', 'DELIVERED', 'PARTIAL', 'FAILED'))
);

CREATE TABLE dbo.DeliveryItems (
    DeliveryItemId   INT IDENTITY(1,1) PRIMARY KEY,
    DeliveryOrderId  INT NOT NULL,
    BatchId          INT NOT NULL,
    SupplyItemId     INT NOT NULL,
    IssuedQty        INT NOT NULL,
    DeliveredQty     INT NOT NULL DEFAULT 0,       -- Số lượng nhân viên giao báo đã giao
    ReceivedQty      INT NULL,                     -- Số lượng người yêu cầu xác nhận thực nhận
    DamagedQty       INT NOT NULL DEFAULT 0,
    CONSTRAINT FK_DelItems_Orders FOREIGN KEY (DeliveryOrderId) REFERENCES dbo.DeliveryOrders(DeliveryOrderId),
    CONSTRAINT FK_DelItems_Batches FOREIGN KEY (BatchId) REFERENCES dbo.InventoryBatches(BatchId),
    CONSTRAINT FK_DelItems_SupplyItems FOREIGN KEY (SupplyItemId) REFERENCES dbo.SupplyItems(SupplyItemId),
    CONSTRAINT CK_DelItems_Qty CHECK (
        IssuedQty >= 0 AND DeliveredQty >= 0 AND DamagedQty >= 0 AND (ReceivedQty IS NULL OR ReceivedQty >= 0)
    )
);

-- QĐ11: Mọi chênh lệch giữa xuất kho và bàn giao phải lập biên bản đối soát
CREATE TABLE dbo.DiscrepancyReports (
    DiscrepancyId     INT IDENTITY(1,1) PRIMARY KEY,
    ReportCode        VARCHAR(40) NOT NULL UNIQUE,
    DeliveryOrderId   INT NOT NULL,
    SupplyItemId      INT NOT NULL,
    IssuedQty         INT NOT NULL,
    ActualReceivedQty INT NOT NULL,
    DiscrepancyQty    AS (IssuedQty - ActualReceivedQty) PERSISTED,
    DiscrepancyType   VARCHAR(25) NOT NULL,        -- SHORTAGE, DAMAGED, LOST, SURPLUS
    Reason            NVARCHAR(500) NOT NULL,
    ResolutionStatus  VARCHAR(20) NOT NULL DEFAULT 'OPEN', -- OPEN, RESOLVED
    ReportedBy        INT NOT NULL,
    ResolvedBy        INT NULL,
    CreatedAt         DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME(),
    ResolvedAt        DATETIME2 NULL,
    CONSTRAINT FK_Discrepancy_Orders FOREIGN KEY (DeliveryOrderId) REFERENCES dbo.DeliveryOrders(DeliveryOrderId),
    CONSTRAINT FK_Discrepancy_Items FOREIGN KEY (SupplyItemId) REFERENCES dbo.SupplyItems(SupplyItemId),
    CONSTRAINT FK_Discrepancy_Reporter FOREIGN KEY (ReportedBy) REFERENCES dbo.Users(UserId),
    CONSTRAINT FK_Discrepancy_Resolver FOREIGN KEY (ResolvedBy) REFERENCES dbo.Users(UserId),
    CONSTRAINT CK_Discrepancy_Type CHECK (DiscrepancyType IN ('SHORTAGE', 'DAMAGED', 'LOST', 'SURPLUS')),
    CONSTRAINT CK_Discrepancy_Status CHECK (ResolutionStatus IN ('OPEN', 'RESOLVED'))
);

/* ============================================================================
   6. PHÂN HỆ HỖ TRỢ AI & THÔNG BÁO (QĐ13)
   ============================================================================ */

-- QĐ13: AI chỉ đưa ra gợi ý tham khảo, quyết định do người có thẩm quyền thực hiện
CREATE TABLE dbo.AiAdvisoryLogs (
    AiLogId             BIGINT IDENTITY(1,1) PRIMARY KEY,
    RequestId           INT NULL,
    AdvisoryType        VARCHAR(30) NOT NULL,      -- CLASSIFY, SUMMARIZE, PRIORITY, ALLOCATION, DUPLICATE_CHECK, DANGER_EQUIPMENT
    InputPromptSummary  NVARCHAR(1000) NULL,
    SuggestedResultJson NVARCHAR(MAX) NOT NULL,
    ConfidenceScore     DECIMAL(5,4) NULL,
    IsAcceptedByHuman   BIT NULL,
    ReviewedBy          INT NULL,
    ReviewedAt          DATETIME2 NULL,
    CreatedAt           DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME(),
    CONSTRAINT FK_AiLogs_Requests FOREIGN KEY (RequestId) REFERENCES dbo.ReliefRequests(RequestId),
    CONSTRAINT FK_AiLogs_Users FOREIGN KEY (ReviewedBy) REFERENCES dbo.Users(UserId),
    CONSTRAINT CK_AiLogs_Type CHECK (AdvisoryType IN ('CLASSIFY', 'SUMMARIZE', 'PRIORITY', 'ALLOCATION', 'DUPLICATE_CHECK', 'DANGER_EQUIPMENT'))
);

CREATE TABLE dbo.Notifications (
    NotificationId   BIGINT IDENTITY(1,1) PRIMARY KEY,
    UserId           INT NOT NULL,
    Title            NVARCHAR(200) NOT NULL,
    Message          NVARCHAR(500) NOT NULL,
    NotificationType VARCHAR(30) NOT NULL,         -- LOW_STOCK, EXPIRING_SOON, DELIVERY_DELAY, REQUEST_UPDATE
    ReferenceType    VARCHAR(50) NULL,
    ReferenceId      INT NULL,
    IsRead           BIT NOT NULL DEFAULT 0,
    CreatedAt        DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME(),
    CONSTRAINT FK_Notifications_Users FOREIGN KEY (UserId) REFERENCES dbo.Users(UserId)
);

/* ============================================================================
   7. INDEX TỐI ƯU TRUY VẤN
   ============================================================================ */

CREATE INDEX IX_ReliefRequests_Status_Urgency ON dbo.ReliefRequests(Status, UrgencyLevel DESC, CreatedAt);
CREATE INDEX IX_ReliefRequests_AreaId ON dbo.ReliefRequests(AreaId);
CREATE INDEX IX_InventoryBatches_Wh_Item ON dbo.InventoryBatches(WarehouseId, SupplyItemId, ExpiryDate);
CREATE INDEX IX_InvTransactions_Batch_Date ON dbo.InventoryTransactions(BatchId, PerformedAt DESC);
CREATE INDEX IX_DeliveryOrders_Staff_Status ON dbo.DeliveryOrders(DeliveryStaffId, Status);
CREATE INDEX IX_AuditLogs_Entity ON dbo.AuditLogs(EntityName, EntityId, CreatedAt DESC);
GO

/* ============================================================================
   8. VIEWS BÁO CÁO THỐNG KÊ DỰA TRÊN GIAO DỊCH THỰC TẾ (QĐ14)
   ============================================================================ */

-- Xem tồn kho khả dụng theo từng kho và mặt hàng
CREATE VIEW dbo.vw_AvailableInventoryByWarehouse AS
SELECT
    w.WarehouseId,
    w.WarehouseCode,
    w.WarehouseName,
    si.SupplyItemId,
    si.ItemCode,
    si.ItemName,
    si.Unit,
    SUM(ib.OnHandQty)    AS TotalOnHand,
    SUM(ib.ReservedQty)  AS TotalReserved,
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
GROUP BY w.WarehouseId, w.WarehouseCode, w.WarehouseName, si.SupplyItemId, si.ItemCode, si.ItemName, si.Unit;
GO

-- Thống kê yêu cầu cứu trợ theo khu vực và trạng thái
CREATE VIEW dbo.vw_RequestStatisticsByArea AS
SELECT
    a.AreaId,
    a.AreaName,
    a.Province,
    rr.Status,
    COUNT(rr.RequestId) AS RequestCount,
    SUM(rr.AffectedPeopleCount) AS TotalAffectedPeople
FROM dbo.ReliefRequests rr
JOIN dbo.Areas a ON rr.AreaId = a.AreaId
GROUP BY a.AreaId, a.AreaName, a.Province, rr.Status;
GO

-- Báo cáo nhập/xuất/hư hỏng dựa trên giao dịch thực tế (QĐ14)
CREATE VIEW dbo.vw_InventoryTransactionReport AS
SELECT
    w.WarehouseName,
    si.ItemCode,
    si.ItemName,
    si.Unit,
    SUM(CASE WHEN it.TransactionType = 'IMPORT' THEN it.Quantity ELSE 0 END) AS TotalImported,
    SUM(CASE WHEN it.TransactionType = 'EXPORT' THEN it.Quantity ELSE 0 END) AS TotalExported,
    SUM(CASE WHEN it.TransactionType = 'MARK_DAMAGED' THEN it.Quantity ELSE 0 END) AS TotalDamaged,
    SUM(CASE WHEN it.TransactionType = 'MARK_EXPIRED' THEN it.Quantity ELSE 0 END) AS TotalExpired
FROM dbo.InventoryTransactions it
JOIN dbo.InventoryBatches ib ON it.BatchId = ib.BatchId
JOIN dbo.Warehouses w ON ib.WarehouseId = w.WarehouseId
JOIN dbo.SupplyItems si ON ib.SupplyItemId = si.SupplyItemId
GROUP BY w.WarehouseName, si.ItemCode, si.ItemName, si.Unit;
GO

/* ============================================================================
   9. STORED PROCEDURES NGHIỆP VỤ AN TOÀN TRANSACTION (QĐ03, QĐ05, QĐ06, QĐ07)
   ============================================================================ */

-- Giữ chỗ hàng hóa khi lập phương án phân bổ (kiểm tra QĐ03, QĐ05, QĐ06)
CREATE PROCEDURE dbo.sp_CreateAllocationAndReserve
    @AllocationCode VARCHAR(40),
    @RequestId      INT,
    @CoordinatorId  INT,
    @BatchId        INT,
    @SupplyItemId   INT,
    @AllocateQty    INT,
    @Note           NVARCHAR(500) = NULL
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    BEGIN TRY
        BEGIN TRANSACTION;

        -- QĐ03: Chỉ yêu cầu đã phê duyệt (hoặc đang phân bổ thêm) mới được phân bổ
        IF NOT EXISTS (
            SELECT 1 FROM dbo.ReliefRequests WITH (UPDLOCK)
            WHERE RequestId = @RequestId AND Status IN ('APPROVED', 'ALLOCATED')
        )
        BEGIN
            RAISERROR(N'Yêu cầu chưa được phê duyệt hoặc không ở trạng thái hợp lệ để phân bổ (QĐ03).', 16, 1);
        END

        -- Khóa dòng tồn kho để kiểm tra tồn khả dụng (QĐ05, QĐ06)
        DECLARE @OnHand INT, @Available INT;
        SELECT @OnHand = OnHandQty, @Available = AvailableQty
        FROM dbo.InventoryBatches WITH (UPDLOCK, ROWLOCK)
        WHERE BatchId = @BatchId AND SupplyItemId = @SupplyItemId;

        IF @Available IS NULL
        BEGIN
            RAISERROR(N'Không tìm thấy lô hàng phù hợp.', 16, 1);
        END

        IF @AllocateQty <= 0 OR @AllocateQty > @Available
        BEGIN
            RAISERROR(N'Số lượng phân bổ vượt quá số lượng hàng khả dụng (QĐ05, QĐ06).', 16, 1);
        END

        DECLARE @AllocationId INT;
        INSERT INTO dbo.AllocationPlans (AllocationCode, RequestId, CoordinatorId, Status, Note)
        VALUES (@AllocationCode, @RequestId, @CoordinatorId, 'CONFIRMED', @Note);
        SET @AllocationId = SCOPE_IDENTITY();

        INSERT INTO dbo.AllocationItems (AllocationId, BatchId, SupplyItemId, AllocatedQty)
        VALUES (@AllocationId, @BatchId, @SupplyItemId, @AllocateQty);

        -- Tăng số lượng giữ chỗ
        UPDATE dbo.InventoryBatches
        SET ReservedQty = ReservedQty + @AllocateQty,
            UpdatedAt = SYSUTCDATETIME()
        WHERE BatchId = @BatchId;

        -- Cập nhật trạng thái yêu cầu
        UPDATE dbo.ReliefRequests
        SET Status = 'ALLOCATED',
            UpdatedAt = SYSUTCDATETIME()
        WHERE RequestId = @RequestId AND Status = 'APPROVED';

        -- Ghi giao dịch giữ chỗ
        INSERT INTO dbo.InventoryTransactions (
            TransactionCode, BatchId, TransactionType, Quantity,
            BeforeOnHand, AfterOnHand, ReferenceType, ReferenceId, PerformedBy, Note
        )
        VALUES (
            'RES-' + @AllocationCode, @BatchId, 'RESERVE', @AllocateQty,
            @OnHand, @OnHand, 'ALLOCATION', @AllocationId, @CoordinatorId, @Note
        );

        COMMIT TRANSACTION;
    END TRY
    BEGIN CATCH
        IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH
END
GO

/* ============================================================================
   10. DỮ LIỆU KHỞI TẠO MẪU (SEED DATA)
   ============================================================================ */

INSERT INTO dbo.Roles (RoleCode, RoleName, Description) VALUES
('REQUESTER',   N'Người gửi yêu cầu cứu trợ',      N'Người dân hoặc đại diện khu vực bị ảnh hưởng'),
('VERIFIER',    N'Nhân viên xác minh',              N'Kiểm tra tính xác thực và đề xuất mức ưu tiên'),
('COORDINATOR', N'Quản lý điều phối cứu trợ',       N'Phê duyệt yêu cầu và phân bổ nguồn lực'),
('WAREHOUSE',   N'Nhân viên kho',                   N'Quản lý nhập/xuất/tồn kho và hạn sử dụng'),
('DELIVERY',    N'Nhân viên vận chuyển / giao nhận',N'Vận chuyển hàng hóa và cập nhật bàn giao'),
('ADMIN',       N'Quản trị viên hệ thống',          N'Quản lý tài khoản, phân quyền và nhật ký');

INSERT INTO dbo.Users (Username, PasswordHash, FullName, Email, PhoneNumber, Organization) VALUES
('admin',       N'HASH_ADMIN_DEMO',       N'Nguyễn Quản Trị',   'admin@aidflow.vn',       '0901000001', N'Ban Điều Hành AidFlow'),
('dieuphoi01',  N'HASH_COORD_DEMO',       N'Trần Điều Phối',    'coord@aidflow.vn',       '0901000002', N'Ban Chỉ Huy Cứu Trợ'),
('xacminh01',   N'HASH_VERIF_DEMO',       N'Lê Xác Minh',       'verify@aidflow.vn',      '0901000003', N'Đội Xác Minh Thực Địa'),
('kho01',       N'HASH_WAREHOUSE_DEMO',   N'Phạm Thủ Kho',      'warehouse@aidflow.vn',   '0901000004', N'Kho Trung Tâm Miền Trung'),
('giaohang01',  N'HASH_DELIVERY_DEMO',    N'Hoàng Vận Chuyển',  'delivery@aidflow.vn',    '0901000005', N'Đội Xe Cứu Trợ 01'),
('nguoidan01',  N'HASH_REQUESTER_DEMO',   N'Võ Văn Dân',        'dan.vo@aidflow.vn',      '0901000006', N'Thôn An Phú');

INSERT INTO dbo.UserRoles (UserId, RoleId)
SELECT u.UserId, r.RoleId
FROM dbo.Users u
JOIN dbo.Roles r ON
    (u.Username = 'admin'      AND r.RoleCode = 'ADMIN') OR
    (u.Username = 'dieuphoi01' AND r.RoleCode = 'COORDINATOR') OR
    (u.Username = 'xacminh01'  AND r.RoleCode = 'VERIFIER') OR
    (u.Username = 'kho01'      AND r.RoleCode = 'WAREHOUSE') OR
    (u.Username = 'giaohang01' AND r.RoleCode = 'DELIVERY') OR
    (u.Username = 'nguoidan01' AND r.RoleCode = 'REQUESTER');

INSERT INTO dbo.Areas (AreaCode, AreaName, Province, District, Ward, Latitude, Longitude) VALUES
('VN-QT',  N'Tỉnh Quảng Trị',           N'Quảng Trị',                NULL, NULL, 16.816300, 107.100300),
('VN-DN',  N'Thành phố Đà Nẵng',        N'Thành phố Đà Nẵng',        NULL, NULL, 16.054400, 108.202200),
('VN-HN',  N'Thành phố Hà Nội',         N'Thành phố Hà Nội',         NULL, NULL, 21.028500, 105.854200),
('VN-HCM', N'Thành phố Hồ Chí Minh',    N'Thành phố Hồ Chí Minh',    NULL, NULL, 10.823100, 106.629700),
('VN-HP',  N'Thành phố Hải Phòng',      N'Thành phố Hải Phòng',      NULL, NULL, 20.844900, 106.688100),
('VN-CT',  N'Thành phố Cần Thơ',        N'Thành phố Cần Thơ',        NULL, NULL, 10.045200, 105.746900),
('VN-HUE', N'Thành phố Huế',            N'Thành phố Huế',            NULL, NULL, 16.463700, 107.590900),
('VN-TQ',  N'Tỉnh Tuyên Quang',         N'Tuyên Quang',              NULL, NULL, 21.823300, 105.214200),
('VN-LC',  N'Tỉnh Lào Cai',             N'Lào Cai',                  NULL, NULL, 22.485600, 103.970700),
('VN-TN',  N'Tỉnh Thái Nguyên',         N'Thái Nguyên',              NULL, NULL, 21.594200, 105.848200),
('VN-PT',  N'Tỉnh Phú Thọ',             N'Phú Thọ',                  NULL, NULL, 21.322700, 105.402000),
('VN-BN',  N'Tỉnh Bắc Ninh',            N'Bắc Ninh',                 NULL, NULL, 21.186100, 106.076300),
('VN-CB',  N'Tỉnh Cao Bằng',            N'Cao Bằng',                 NULL, NULL, 22.665700, 106.257900),
('VN-LCH', N'Tỉnh Lai Châu',            N'Lai Châu',                 NULL, NULL, 22.396400, 103.458200),
('VN-DB',  N'Tỉnh Điện Biên',           N'Điện Biên',                NULL, NULL, 21.386000, 103.023000),
('VN-LS',  N'Tỉnh Lạng Sơn',            N'Lạng Sơn',                 NULL, NULL, 21.853700, 106.761500),
('VN-SL',  N'Tỉnh Sơn La',              N'Sơn La',                   NULL, NULL, 21.325600, 103.918800),
('VN-QN',  N'Tỉnh Quảng Ninh',          N'Quảng Ninh',               NULL, NULL, 20.959900, 107.042500),
('VN-HY',  N'Tỉnh Hưng Yên',            N'Hưng Yên',                 NULL, NULL, 20.646400, 106.051100),
('VN-NB',  N'Tỉnh Ninh Bình',           N'Ninh Bình',                NULL, NULL, 20.250600, 105.974500),
('VN-TH',  N'Tỉnh Thanh Hóa',           N'Thanh Hóa',                NULL, NULL, 19.806700, 105.785200),
('VN-NA',  N'Tỉnh Nghệ An',             N'Nghệ An',                  NULL, NULL, 18.679600, 105.681300),
('VN-HT',  N'Tỉnh Hà Tĩnh',             N'Hà Tĩnh',                  NULL, NULL, 18.342800, 105.905700),
('VN-QNG', N'Tỉnh Quảng Ngãi',          N'Quảng Ngãi',               NULL, NULL, 15.121400, 108.804400),
('VN-GL',  N'Tỉnh Gia Lai',             N'Gia Lai',                  NULL, NULL, 13.983300, 108.000000),
('VN-DL',  N'Tỉnh Đắk Lắk',             N'Đắk Lắk',                  NULL, NULL, 12.666700, 108.050000),
('VN-KH',  N'Tỉnh Khánh Hòa',           N'Khánh Hòa',                NULL, NULL, 12.238800, 109.196700),
('VN-LD',  N'Tỉnh Lâm Đồng',            N'Lâm Đồng',                 NULL, NULL, 11.940400, 108.458300),
('VN-DNA', N'Tỉnh Đồng Nai',            N'Đồng Nai',                 NULL, NULL, 10.957400, 106.842700),
('VN-TNI', N'Tỉnh Tây Ninh',            N'Tây Ninh',                 NULL, NULL, 11.335200, 106.109900),
('VN-DT',  N'Tỉnh Đồng Tháp',           N'Đồng Tháp',                NULL, NULL, 10.459200, 105.632700),
('VN-VL',  N'Tỉnh Vĩnh Long',           N'Vĩnh Long',                NULL, NULL, 10.253700, 105.972200),
('VN-AG',  N'Tỉnh An Giang',            N'An Giang',                 NULL, NULL, 10.386400, 105.435200),
('VN-CM',  N'Tỉnh Cà Mau',              N'Cà Mau',                   NULL, NULL, 9.176800,  105.152400);

INSERT INTO dbo.SupplyCategories (CategoryCode, CategoryName) VALUES
('FOOD',    N'Lương thực - Thực phẩm'),
('WATER',   N'Nước uống & Sinh hoạt'),
('MEDICAL', N'Y tế & Thuốc men'),
('GEAR',    N'Nhu yếu phẩm & Áo phao');

INSERT INTO dbo.SupplyItems (CategoryId, ItemCode, ItemName, Unit, MinStockAlert, HasExpiryDate) VALUES
(1, 'ITEM-MI-01',   N'Mì gói ăn liền',          N'Thùng', 50, 1),
(1, 'ITEM-GAO-01',  N'Gạo tẻ đóng bao 10kg',    N'Bao',   30, 1),
(2, 'ITEM-NUOC-01', N'Nước suối đóng chai 500ml',N'Thùng', 60, 1),
(3, 'ITEM-YTE-01',  N'Bộ sơ cứu y tế cơ bản',   N'Bộ',    20, 1),
(4, 'ITEM-AP-01',   N'Áo phao cứu sinh',        N'Chiếc', 25, 0);

INSERT INTO dbo.Warehouses (WarehouseCode, WarehouseName, AreaId, Address, Latitude, Longitude, ManagerUserId) VALUES
('WH-DN-01', N'Kho Tổng Cứu Trợ Đà Nẵng', 2, N'Số 120 Nguyễn Lương Bằng, Liên Chiểu, Đà Nẵng', 16.073800, 108.149900, 4);

INSERT INTO dbo.InventoryBatches (BatchCode, WarehouseId, SupplyItemId, ReceivedDate, ExpiryDate, OnHandQty, ReservedQty, DamagedQty, ExpiredQty) VALUES
('BATCH-MI-202612',   1, 1, '2026-12-01', '2027-06-01', 500, 0, 5, 0),
('BATCH-GAO-202612',  1, 2, '2026-12-02', '2027-12-01', 300, 0, 0, 0),
('BATCH-NUOC-202612', 1, 3, '2026-12-03', '2027-09-01', 400, 0, 0, 0),
('BATCH-YTE-202612',  1, 4, '2026-12-01', '2028-01-01', 150, 0, 0, 0),
('BATCH-AP-202612',   1, 5, '2026-11-20', NULL,         200, 0, 2, 0);
GO
