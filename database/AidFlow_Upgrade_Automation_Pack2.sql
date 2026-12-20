-- ============================================================================
-- AidFlow Automation Pack 2 (Gói 2: Tự động hóa nâng cao)
-- Idempotent migration script for dbo.WarehouseTransferProposals
-- ============================================================================
SET QUOTED_IDENTIFIER ON;
GO

IF OBJECT_ID('dbo.WarehouseTransferProposals', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.WarehouseTransferProposals
    (
        TransferId        INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_WarehouseTransferProposals PRIMARY KEY,
        TransferCode      VARCHAR(50)       NOT NULL CONSTRAINT UQ_WarehouseTransferProposals_Code UNIQUE,
        FromWarehouseId   INT               NOT NULL,
        ToWarehouseId     INT               NOT NULL,
        SupplyItemId      INT               NOT NULL,
        Quantity          INT               NOT NULL CONSTRAINT CK_WarehouseTransferProposals_Qty CHECK (Quantity > 0),
        Reason            NVARCHAR(300)     NOT NULL,
        DistanceKm        DECIMAL(8, 2)     NOT NULL CONSTRAINT DF_WarehouseTransferProposals_Dist DEFAULT (0),
        Status            VARCHAR(20)       NOT NULL CONSTRAINT DF_WarehouseTransferProposals_Status DEFAULT ('PROPOSED'),
        CreatedAt         DATETIME2(0)      NOT NULL CONSTRAINT DF_WarehouseTransferProposals_CreatedAt DEFAULT (SYSDATETIME()),
        ExecutedAt        DATETIME2(0)      NULL,
        ExecutedByUserId  INT               NULL,
        CONSTRAINT FK_WarehouseTransfers_FromWarehouse FOREIGN KEY (FromWarehouseId) REFERENCES dbo.Warehouses(WarehouseId),
        CONSTRAINT FK_WarehouseTransfers_ToWarehouse   FOREIGN KEY (ToWarehouseId)   REFERENCES dbo.Warehouses(WarehouseId),
        CONSTRAINT FK_WarehouseTransfers_SupplyItem    FOREIGN KEY (SupplyItemId)    REFERENCES dbo.SupplyItems(SupplyItemId),
        CONSTRAINT FK_WarehouseTransfers_ExecutedBy    FOREIGN KEY (ExecutedByUserId) REFERENCES dbo.Users(UserId),
        CONSTRAINT CK_WarehouseTransfers_Status CHECK (Status IN ('PROPOSED', 'COMPLETED', 'CANCELLED')),
        CONSTRAINT CK_WarehouseTransfers_DiffWh CHECK (FromWarehouseId <> ToWarehouseId)
    );
END
GO

IF NOT EXISTS (
    SELECT 1
    FROM sys.indexes
    WHERE name = 'IX_WarehouseTransfers_Status_Created'
      AND object_id = OBJECT_ID('dbo.WarehouseTransferProposals')
)
BEGIN
    CREATE INDEX IX_WarehouseTransfers_Status_Created
        ON dbo.WarehouseTransferProposals (Status, CreatedAt DESC)
        INCLUDE (FromWarehouseId, ToWarehouseId, SupplyItemId, Quantity);
END
GO
