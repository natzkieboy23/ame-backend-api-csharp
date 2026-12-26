// Order matters: item sites refer to items and sites.
using AmeSync.Qb;
namespace AmeSync.Pulls;
public sealed record PullInfo(string Key, string Label, string Table, Func<string, IQbClient, IListPull> Create);
public static class PullCatalog
{
    public static readonly IReadOnlyList<PullInfo> All =
    [
        new("uom",        "UOM sets",        "unitofmeasureset", (db, qb) => new UOMSetSync(db, qb)),
        new("site",       "Inventory sites", "inventorysite",    (db, qb) => new InventorySiteSync(db, qb)),
        new("vendor",     "Vendors",         "vendor",           (db, qb) => new VendorSync(db, qb)),
        new("item",       "Items",           "iteminventory",    (db, qb) => new ItemSync(db, qb)),
        new("pricelevel", "Price levels",    "pricelevel",       (db, qb) => new PriceLevelSync(db, qb)),
        new("itemsite",   "Item sites",      "itemsites",        (db, qb) => new ItemSiteSync(db, qb)),
    ];
}
