using AidFlow.Web.Data;
using AidFlow.Web.Models.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AidFlow.Web.Controllers;

[Authorize(Roles = "COORDINATOR,WAREHOUSE,ADMIN")]
public class ReportsController : Controller
{
    private readonly AidFlowDbContext _context;

    public ReportsController(AidFlowDbContext context)
    {
        _context = context;
    }

    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        var fulfillment = await _context.DeliveryItems
            .AsNoTracking()
            .Where(i => i.ReceivedQty.HasValue)
            .GroupBy(i => new { i.SupplyItem.ItemName, i.SupplyItem.Unit })
            .Select(g => new SupplyFulfillmentViewModel
            {
                ItemName = g.Key.ItemName,
                Unit = g.Key.Unit,
                IssuedQty = g.Sum(i => i.IssuedQty),
                ReceivedQty = g.Sum(i => i.ReceivedQty ?? 0)
            })
            .ToListAsync(cancellationToken);

        var availableInventory = await _context.VwAvailableInventoryByWarehouses
            .AsNoTracking()
            .OrderBy(v => v.WarehouseName)
            .ThenBy(v => v.ItemName)
            .ToListAsync(cancellationToken);

        var minStockMap = await _context.SupplyItems
            .AsNoTracking()
            .ToDictionaryAsync(s => s.SupplyItemId, s => s.MinStockAlert, cancellationToken);

        var itemStockSummary = availableInventory
            .GroupBy(v => new { v.SupplyItemId, v.ItemName, v.Unit })
            .Select(g => new ItemStockChartRowViewModel
            {
                ItemName = g.Key.ItemName,
                Unit = g.Key.Unit,
                Available = g.Sum(x => x.TotalAvailable ?? 0),
                SafetyReserve = g.Sum(x => x.TotalSafetyReserve ?? 0),
                Reserved = g.Sum(x => x.TotalReserved ?? 0),
                DamagedOrExpired = g.Sum(x => (x.TotalDamaged ?? 0) + (x.TotalExpired ?? 0)),
                MinStockAlert = minStockMap.GetValueOrDefault(g.Key.SupplyItemId, 0)
            })
            .OrderBy(x => x.ItemName)
            .ToList();

        var model = new ReportsDashboardViewModel
        {
            AvailableInventory = availableInventory,
            ItemStockSummary = itemStockSummary,
            TotalSafetyReserveUnits = availableInventory.Sum(v => v.TotalSafetyReserve ?? 0),
            RequestsByArea = await _context.VwRequestStatisticsByAreas
                .AsNoTracking()
                .OrderBy(v => v.Province)
                .ThenBy(v => v.AreaName)
                .ToListAsync(cancellationToken),
            InventoryTransactions = await _context.VwInventoryTransactionReports
                .AsNoTracking()
                .OrderBy(v => v.WarehouseName)
                .ThenBy(v => v.ItemName)
                .ToListAsync(cancellationToken),
            RequestStatuses = await _context.ReliefRequests
                .AsNoTracking()
                .GroupBy(r => r.Status)
                .Select(g => new RequestStatusCountViewModel { Status = g.Key, Count = g.Count() })
                .OrderBy(s => s.Status)
                .ToListAsync(cancellationToken),
            Discrepancies = await _context.DiscrepancyReports
                .AsNoTracking()
                .GroupBy(r => r.DiscrepancyType)
                .Select(g => new DiscrepancyTypeCountViewModel
                {
                    Type = g.Key,
                    OpenCount = g.Count(r => r.ResolutionStatus == "OPEN"),
                    ResolvedCount = g.Count(r => r.ResolutionStatus == "RESOLVED")
                })
                .OrderBy(d => d.Type)
                .ToListAsync(cancellationToken),
            FulfillmentByItem = fulfillment,
            TotalRequests = await _context.ReliefRequests.CountAsync(cancellationToken),
            OpenDiscrepancyCount = await _context.DiscrepancyReports
                .CountAsync(r => r.ResolutionStatus == "OPEN", cancellationToken)
        };

        return View(model);
    }

    [HttpGet]
    public async Task<IActionResult> Map(int? requestId = null, CancellationToken cancellationToken = default)
    {
        var stockByWarehouse = await _context.VwAvailableInventoryByWarehouses
            .AsNoTracking()
            .GroupBy(v => v.WarehouseId)
            .Select(g => new
            {
                WarehouseId = g.Key,
                AvailableQty = g.Sum(x => x.TotalAvailable ?? 0),
                SafetyReserveQty = g.Sum(x => x.TotalSafetyReserve ?? 0)
            })
            .ToDictionaryAsync(x => x.WarehouseId, cancellationToken);

        var warehouseEntities = await _context.Warehouses
            .AsNoTracking()
            .Include(w => w.Area)
            .Where(w => w.IsActive && ((w.Latitude.HasValue && w.Longitude.HasValue) || (w.Area.Latitude.HasValue && w.Area.Longitude.HasValue)))
            .ToListAsync(cancellationToken);

        var warehouses = warehouseEntities.Select(w =>
        {
            var stock = stockByWarehouse.GetValueOrDefault(w.WarehouseId);
            return new MapMarkerViewModel
            {
                Id = w.WarehouseId,
                MarkerType = "WAREHOUSE",
                Label = w.WarehouseName,
                Details = w.Address,
                Latitude = (w.Latitude ?? w.Area.Latitude)!.Value,
                Longitude = (w.Longitude ?? w.Area.Longitude)!.Value,
                AvailableQty = stock?.AvailableQty ?? 0,
                SafetyReserveQty = stock?.SafetyReserveQty ?? 0
            };
        }).ToList();

        var requestEntities = await _context.ReliefRequests
            .AsNoTracking()
            .Include(r => r.Area)
            .Include(r => r.RequestVerifications)
            .Where(r => r.Status != "CANCELLED"
                && ((r.Latitude.HasValue && r.Longitude.HasValue) || (r.Area.Latitude.HasValue && r.Area.Longitude.HasValue)))
            .OrderByDescending(r => r.UrgencyLevel)
            .ThenByDescending(r => r.CreatedAt)
            .ToListAsync(cancellationToken);

        var requestPoints = requestEntities.Select(r => new
        {
            Request = r,
            Lat = (r.Latitude ?? r.Area.Latitude)!.Value,
            Lng = (r.Longitude ?? r.Area.Longitude)!.Value
        }).ToList();

        var requests = requestPoints.Select(item =>
        {
            var r = item.Request;
            var lat = item.Lat;
            var lng = item.Lng;

            MapMarkerViewModel? nearest = null;
            double? minDist = null;
            foreach (var wh in warehouses)
            {
                var dist = HaversineKm((double)lat, (double)lng, (double)wh.Latitude, (double)wh.Longitude);
                if (!minDist.HasValue || dist < minDist.Value)
                {
                    minDist = dist;
                    nearest = wh;
                }
            }

            var hasExactGps = r.Latitude.HasValue && r.Longitude.HasValue;
            var latestVer = r.RequestVerifications
                .OrderByDescending(v => v.VerifiedAt)
                .ThenByDescending(v => v.VerificationId)
                .FirstOrDefault();

            var isUnreachable = r.Status is not ("COMPLETED" or "CANCELLED" or "REJECTED")
                && latestVer is not null
                && latestVer.VerificationResult == "NEED_MORE_INFO"
                && (latestVer.Notes ?? string.Empty).Contains("Không nghe máy", StringComparison.OrdinalIgnoreCase);

            var searchRadiusMeters = isUnreachable ? (hasExactGps ? 150 : 500) : 0;

            var nearby = requestPoints
                .Where(other => other.Request.RequestId != r.RequestId
                    && HaversineKm((double)lat, (double)lng, (double)other.Lat, (double)other.Lng) <= 2.0)
                .Select(other => other.Request)
                .ToList();

            var nearbyCount = nearby.Count;
            string? nearbyContextSummary = null;
            if (nearbyCount > 0)
            {
                var allTypes = nearby
                    .Select(n => n.DisasterType)
                    .Where(t => !string.IsNullOrWhiteSpace(t))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
                var knownTypes = allTypes
                    .Where(t => !t.StartsWith("Chưa rõ", StringComparison.OrdinalIgnoreCase))
                    .ToList();
                var types = knownTypes.Count > 0 ? knownTypes : allTypes;
                nearbyContextSummary = types.Count > 0
                    ? $"{nearbyCount} ca SOS trong bán kính 2 km ({string.Join(", ", types)})"
                    : $"{nearbyCount} ca SOS trong bán kính 2 km";
            }

            return new MapMarkerViewModel
            {
                Id = r.RequestId,
                MarkerType = "REQUEST",
                Label = r.RequestCode,
                Details = $"{r.DisasterType} · {r.Area.AreaName} · {r.AffectedPeopleCount} người",
                Latitude = lat,
                Longitude = lng,
                UrgencyLevel = r.UrgencyLevel,
                Status = r.Status,
                AffectedPeopleCount = r.AffectedPeopleCount,
                NearestWarehouseName = nearest?.Label,
                NearestWarehouseLat = nearest?.Latitude,
                NearestWarehouseLng = nearest?.Longitude,
                DistanceKm = minDist.HasValue ? Math.Round(minDist.Value, 1) : null,
                IsUnreachable = isUnreachable,
                HasExactGps = hasExactGps,
                AddressDetail = r.AddressDetail,
                ContactName = r.ContactName,
                ContactPhone = r.ContactPhone,
                LastGpsAtText = r.CreatedAt.ToLocalTime().ToString("HH:mm dd/MM/yyyy"),
                SearchRadiusMeters = searchRadiusMeters,
                NearbyCasesCount = nearbyCount,
                NearbyContextSummary = nearbyContextSummary
            };
        })
        .OrderByDescending(x => x.IsUnreachable)
        .ThenByDescending(x => x.UrgencyLevel)
        .ThenByDescending(x => x.Id)
        .ToList();

        return View(new AidMapViewModel
        {
            Requests = requests,
            Warehouses = warehouses,
            FocusRequestId = requestId,
            UnreachableCount = requests.Count(x => x.IsUnreachable)
        });
    }

    private static double HaversineKm(double lat1, double lon1, double lat2, double lon2)
    {
        const double r = 6371.0;
        var dLat = (lat2 - lat1) * Math.PI / 180.0;
        var dLon = (lon2 - lon1) * Math.PI / 180.0;
        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2)
            + Math.Cos(lat1 * Math.PI / 180.0) * Math.Cos(lat2 * Math.PI / 180.0)
            * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        return r * 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));
    }
}
