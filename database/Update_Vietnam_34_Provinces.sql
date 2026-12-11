/* ============================================================================
   Cập nhật danh mục Khu vực thành 34 tỉnh/thành phố Việt Nam hiện hành (sau sáp nhập 2025)
   Giữ nguyên AreaId = 1, 2 để bảo toàn khóa ngoại với Warehouses và ReliefRequests.
   ============================================================================ */
USE AidFlowDb;
GO

-- Cập nhật 2 bản ghi mẫu ban đầu thành cấp Tỉnh/Thành phố tương ứng hiện hành
UPDATE dbo.Areas
SET AreaCode = 'VN-QT',
    AreaName = N'Tỉnh Quảng Trị',
    Province = N'Quảng Trị',
    District = NULL,
    Ward     = NULL,
    Latitude = 16.816300,
    Longitude = 107.100300,
    IsActive = 1
WHERE AreaId = 1;

UPDATE dbo.Areas
SET AreaCode = 'VN-DN',
    AreaName = N'Thành phố Đà Nẵng',
    Province = N'Thành phố Đà Nẵng',
    District = NULL,
    Ward     = NULL,
    Latitude = 16.054400,
    Longitude = 108.202200,
    IsActive = 1
WHERE AreaId = 2;

-- Thêm 32 tỉnh/thành phố còn lại nếu chưa tồn tại
DECLARE @Provinces TABLE (
    AreaCode VARCHAR(30),
    AreaName NVARCHAR(150),
    Province NVARCHAR(100),
    Latitude DECIMAL(9,6),
    Longitude DECIMAL(9,6)
);

INSERT INTO @Provinces (AreaCode, AreaName, Province, Latitude, Longitude) VALUES
('VN-HN',  N'Thành phố Hà Nội',         N'Thành phố Hà Nội',         21.028500, 105.854200),
('VN-HCM', N'Thành phố Hồ Chí Minh',    N'Thành phố Hồ Chí Minh',    10.823100, 106.629700),
('VN-HP',  N'Thành phố Hải Phòng',      N'Thành phố Hải Phòng',      20.844900, 106.688100),
('VN-CT',  N'Thành phố Cần Thơ',        N'Thành phố Cần Thơ',        10.045200, 105.746900),
('VN-HUE', N'Thành phố Huế',            N'Thành phố Huế',            16.463700, 107.590900),
('VN-TQ',  N'Tỉnh Tuyên Quang',         N'Tuyên Quang',              21.823300, 105.214200),
('VN-LC',  N'Tỉnh Lào Cai',             N'Lào Cai',                  22.485600, 103.970700),
('VN-TN',  N'Tỉnh Thái Nguyên',         N'Thái Nguyên',              21.594200, 105.848200),
('VN-PT',  N'Tỉnh Phú Thọ',             N'Phú Thọ',                  21.322700, 105.402000),
('VN-BN',  N'Tỉnh Bắc Ninh',            N'Bắc Ninh',                 21.186100, 106.076300),
('VN-CB',  N'Tỉnh Cao Bằng',            N'Cao Bằng',                 22.665700, 106.257900),
('VN-LCH', N'Tỉnh Lai Châu',            N'Lai Châu',                 22.396400, 103.458200),
('VN-DB',  N'Tỉnh Điện Biên',           N'Điện Biên',                21.386000, 103.023000),
('VN-LS',  N'Tỉnh Lạng Sơn',            N'Lạng Sơn',                 21.853700, 106.761500),
('VN-SL',  N'Tỉnh Sơn La',              N'Sơn La',                   21.325600, 103.918800),
('VN-QN',  N'Tỉnh Quảng Ninh',          N'Quảng Ninh',               20.959900, 107.042500),
('VN-HY',  N'Tỉnh Hưng Yên',            N'Hưng Yên',                 20.646400, 106.051100),
('VN-NB',  N'Tỉnh Ninh Bình',           N'Ninh Bình',                20.250600, 105.974500),
('VN-TH',  N'Tỉnh Thanh Hóa',           N'Thanh Hóa',                19.806700, 105.785200),
('VN-NA',  N'Tỉnh Nghệ An',             N'Nghệ An',                  18.679600, 105.681300),
('VN-HT',  N'Tỉnh Hà Tĩnh',             N'Hà Tĩnh',                  18.342800, 105.905700),
('VN-QNG', N'Tỉnh Quảng Ngãi',          N'Quảng Ngãi',               15.121400, 108.804400),
('VN-GL',  N'Tỉnh Gia Lai',             N'Gia Lai',                  13.983300, 108.000000),
('VN-DL',  N'Tỉnh Đắk Lắk',             N'Đắk Lắk',                  12.666700, 108.050000),
('VN-KH',  N'Tỉnh Khánh Hòa',           N'Khánh Hòa',                12.238800, 109.196700),
('VN-LD',  N'Tỉnh Lâm Đồng',            N'Lâm Đồng',                 11.940400, 108.458300),
('VN-DNA', N'Tỉnh Đồng Nai',            N'Đồng Nai',                 10.957400, 106.842700),
('VN-TNI', N'Tỉnh Tây Ninh',            N'Tây Ninh',                 11.335200, 106.109900),
('VN-DT',  N'Tỉnh Đồng Tháp',           N'Đồng Tháp',                10.459200, 105.632700),
('VN-VL',  N'Tỉnh Vĩnh Long',           N'Vĩnh Long',                10.253700, 105.972200),
('VN-AG',  N'Tỉnh An Giang',            N'An Giang',                 10.386400, 105.435200),
('VN-CM',  N'Tỉnh Cà Mau',              N'Cà Mau',                    9.176800, 105.152400);

-- Sửa lại các tên đã có để phục hồi dữ liệu nếu lần chạy trước sai encoding
UPDATE a
SET AreaName = p.AreaName,
    Province = p.Province,
    District = NULL,
    Ward = NULL,
    Latitude = p.Latitude,
    Longitude = p.Longitude,
    IsActive = 1
FROM dbo.Areas AS a
JOIN @Provinces AS p ON p.AreaCode = a.AreaCode;

INSERT INTO dbo.Areas (AreaCode, AreaName, Province, District, Ward, Latitude, Longitude, IsActive)
SELECT p.AreaCode, p.AreaName, p.Province, NULL, NULL, p.Latitude, p.Longitude, 1
FROM @Provinces p
WHERE NOT EXISTS (SELECT 1 FROM dbo.Areas a WHERE a.AreaCode = p.AreaCode);
GO

SELECT COUNT(*) AS TotalAreas FROM dbo.Areas WHERE IsActive = 1;
GO
