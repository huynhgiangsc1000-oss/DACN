using System;
using System.Collections.Generic;

namespace AidFlow.Web.Models.Entities;

public partial class DeliveryItem
{
    public int DeliveryItemId { get; set; }

    public int DeliveryOrderId { get; set; }

    public int BatchId { get; set; }

    public int SupplyItemId { get; set; }

    public int IssuedQty { get; set; }

    public int DeliveredQty { get; set; }

    public int? ReceivedQty { get; set; }

    public int DamagedQty { get; set; }

    public virtual InventoryBatch Batch { get; set; } = null!;

    public virtual DeliveryOrder DeliveryOrder { get; set; } = null!;

    public virtual SupplyItem SupplyItem { get; set; } = null!;
}
