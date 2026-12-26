using System.Text.Json;
using InventoryApi.Controllers;
using InventoryApi.DTOs.Bill;
using InventoryApi.DTOs.Common;
using InventoryApi.DTOs.TransferInventory;
using InventoryApi.DTOs.TxnItemLine;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace InventoryApi.Tests;

public class TransferInventoryTests(TestDatabase database) : IClassFixture<TestDatabase>
{
    // ── Creating ─────────────────────────────────────────────────────────────

    [MySqlFact]
    public async Task Create_saves_the_header_and_lines()
    {
        var dto = ValidTransfer();
        dto.RefNumber = "  TR-001 ";
        dto.Memo = " ";

        var (status, body) = await CreateAsync(dto);

        Assert.Equal(201, status);
        await using var db = database.CreateContext();
        var saved = await db.TransferInventories.Include(t => t.LineItems)
            .SingleAsync(t => t.TxnID == body.Data!.TxnID);
        Assert.Equal(dto.TxnID, saved.TxnID);
        Assert.Equal("ADD", saved.Status);
        Assert.Equal("TR-001", saved.RefNumber);
        Assert.Null(saved.Memo);
        Assert.Null(saved.ExternalGUID);
        Assert.NotNull(saved.TxnDate);
        Assert.Equal("Warehouse", saved.FromInventorySiteRef_FullName);
        Assert.Equal("Display", saved.ToInventorySiteRef_FullName);

        var lines = saved.LineItems.OrderBy(l => l.SeqNum).ToList();
        Assert.Equal([1, 2], lines.Select(l => l.SeqNum!.Value));
        Assert.Equal(["Group:Item A", "Group:Item B"], lines.Select(l => l.ItemRef_FullName!));
        Assert.Equal([12m, 3m], lines.Select(l => l.QuantityTransferred!.Value));
        Assert.All(lines, l => Assert.NotEmpty(l.TxnLineID));
    }

    [MySqlFact]
    public async Task Create_without_a_TxnID_generates_one()
    {
        var dto = ValidTransfer();
        dto.TxnID = null;

        var (status, body) = await CreateAsync(dto);

        Assert.Equal(201, status);
        Assert.True(Guid.TryParse(body.Data!.TxnID, out _));
    }

    // ── Validation ───────────────────────────────────────────────────────────

    [MySqlFact]
    public async Task Create_rejects_invalid_requests_and_saves_nothing()
    {
        var cases = new Dictionary<string, Action<TransferInventoryCreateDto>>
        {
            ["TxnID must be"]            = d => d.TxnID = "not-a-guid",
            ["From site is required"]    = d => d.FromInventorySiteRef_ListID = " ",
            ["To site is required"]      = d => d.ToInventorySiteRef_ListID = null,
            ["must be different"]        = d => d.ToInventorySiteRef_ListID = TestDatabase.Warehouse,
            ["From site does not exist"] = d => d.FromInventorySiteRef_ListID = "UNKNOWN",
            ["To site does not exist"]   = d => d.ToInventorySiteRef_ListID = TestDatabase.InactiveSite,
            ["At least one item"]        = d => d.LineItems = [],
            ["needs an item"]            = d => d.LineItems![0].ItemRef_ListID = null,
            ["'UNKNOWN' does not exist"] = d => d.LineItems![0].ItemRef_ListID = "UNKNOWN",
            ["'ITEM-INACTIVE' does not"] = d => d.LineItems![0].ItemRef_ListID = TestDatabase.InactiveItem,
            ["more than once"]           = d => d.LineItems![1].ItemRef_ListID = TestDatabase.ItemA,
            ["greater than zero"]        = d => d.LineItems![0].Quantity = 0.0000001m,
            ["too large"]                = d => d.LineItems![0].Quantity = 10_000_000_000m,
            ["RefNumber must be"]        = d => d.RefNumber = new string('x', 26),
            ["Memo must be"]             = d => d.Memo = new string('x', 1001),
            ["RefNumber contains"]       = d => d.RefNumber = "₱1",
            ["Memo contains"]            = d => d.Memo = "worth ₱500",
        };
        var before = await CountRowsAsync();

        foreach (var (expected, change) in cases)
        {
            var dto = ValidTransfer();
            change(dto);
            var (status, body) = await CreateAsync(dto);

            Assert.True(status == 400, $"'{expected}' returned {status}");
            Assert.False(body.Success);
            Assert.Contains(expected, body.Message);
        }

        Assert.Equal(before, await CountRowsAsync());
    }

    [MySqlFact]
    public async Task Create_rejects_negative_and_missing_quantities()
    {
        foreach (decimal? quantity in new decimal?[] { null, 0m, -1m })
        {
            var dto = ValidTransfer();
            dto.LineItems![0].Quantity = quantity;
            Assert.Equal(400, (await CreateAsync(dto)).Status);
        }
    }

    // ── Retrying ─────────────────────────────────────────────────────────────

    [MySqlFact]
    public async Task Retrying_the_same_request_returns_the_saved_transfer()
    {
        var id = Guid.NewGuid().ToString();
        TransferInventoryCreateDto Request()
        {
            var dto = ValidTransfer(id);
            dto.RefNumber = "TR-002";
            dto.LineItems![0].Quantity = 1.23456789m; // stored as 1.234568
            return dto;
        }

        var first = await CreateAsync(Request());
        var before = await CountRowsAsync();
        var second = await CreateAsync(Request());

        Assert.Equal(201, first.Status);
        Assert.Equal(200, second.Status);
        Assert.Equal(id, second.Body.Data!.TxnID);
        Assert.Equal(before, await CountRowsAsync());
    }

    [MySqlFact]
    public async Task Retrying_with_different_content_conflicts()
    {
        var id = Guid.NewGuid().ToString();
        await CreateAsync(ValidTransfer(id));

        var changes = new Action<TransferInventoryCreateDto>[]
        {
            d => d.LineItems![0].Quantity = 13,
            d => d.LineItems!.RemoveAt(1),
            d => d.Memo = "changed",
            d => d.RefNumber = "changed",
            d => (d.FromInventorySiteRef_ListID, d.ToInventorySiteRef_ListID) =
                 (d.ToInventorySiteRef_ListID, d.FromInventorySiteRef_ListID),
        };
        foreach (var change in changes)
        {
            var dto = ValidTransfer(id);
            change(dto);
            Assert.Equal(409, (await CreateAsync(dto)).Status);
        }
    }

    [MySqlFact]
    public async Task Retrying_a_deleted_transfer_conflicts()
    {
        var id = Guid.NewGuid().ToString();
        await CreateAsync(ValidTransfer(id));
        await using (var db = database.CreateContext())
        {
            (await db.TransferInventories.SingleAsync(t => t.TxnID == id)).Status = "Deleted";
            await db.SaveChangesAsync();
        }

        Assert.Equal(409, (await CreateAsync(ValidTransfer(id))).Status);
    }

    [MySqlFact]
    public async Task Retrying_succeeds_after_a_site_was_deactivated()
    {
        const string site = "SITE-CLOSING";
        await using (var db = database.CreateContext())
        {
            db.InventorySites.Add(new() { ListID = site, Name = "Closing", IsActive = "true" });
            await db.SaveChangesAsync();
        }
        var id = Guid.NewGuid().ToString();
        TransferInventoryCreateDto Request()
        {
            var dto = ValidTransfer(id);
            dto.ToInventorySiteRef_ListID = site;
            return dto;
        }
        Assert.Equal(201, (await CreateAsync(Request())).Status);
        await using (var db = database.CreateContext())
        {
            (await db.InventorySites.SingleAsync(s => s.ListID == site)).IsActive = "false";
            await db.SaveChangesAsync();
        }

        Assert.Equal(200, (await CreateAsync(Request())).Status);
    }

    [MySqlFact]
    public async Task Simultaneous_identical_requests_save_one_transfer()
    {
        for (var round = 0; round < 10; round++)
        {
            var id = Guid.NewGuid().ToString();

            var results = await Task.WhenAll(
                Enumerable.Range(0, 4).Select(_ => Task.Run(() => CreateAsync(ValidTransfer(id)))));

            Assert.Equal([200, 200, 200, 201], results.Select(r => r.Status).Order());
            await using var db = database.CreateContext();
            Assert.Equal(1, await db.TransferInventories.CountAsync(t => t.TxnID == id));
            Assert.Equal(2, await db.TransferInventoryLineDetails.CountAsync(l => l.IDKEY == id));
        }
    }

    // ── Reading ──────────────────────────────────────────────────────────────

    [MySqlFact]
    public async Task GetById_returns_the_transfer_or_404()
    {
        var id = Guid.NewGuid().ToString();
        await CreateAsync(ValidTransfer(id));

        await using var db = database.CreateContext();
        var controller = new TransferInventoryController(db);
        var found = Read(await controller.GetById(id));
        var missing = Read(await controller.GetById("missing"));

        Assert.Equal(200, found.Status);
        Assert.Equal(2, found.Body.Data!.LineItems.Count);
        Assert.Equal(404, missing.Status);
    }

    [MySqlFact]
    public async Task GetAll_filters_by_status_and_lists_newest_first()
    {
        var (olderId, newerId) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        await CreateAsync(ValidTransfer(olderId));
        await CreateAsync(ValidTransfer(newerId));
        await using (var setup = database.CreateContext())
        {
            foreach (var t in setup.TransferInventories.Where(t => t.TxnID == olderId || t.TxnID == newerId))
            {
                t.Status = "Synced";
                t.TimeCreated = t.TxnID == newerId ? new DateTime(2030, 1, 2) : new DateTime(2030, 1, 1);
            }
            await setup.SaveChangesAsync();
        }

        await using var db = database.CreateContext();
        var (status, body) = Read(await new TransferInventoryController(db).GetAll("Synced"));

        Assert.Equal(200, status);
        Assert.Equal([newerId, olderId], body.Data!.Select(t => t.TxnID));
        Assert.All(body.Data!, t => Assert.Equal(2, t.LineItems.Count));
    }

    // ── JSON and bills ───────────────────────────────────────────────────────

    [Fact]
    public void Request_json_from_the_app_binds_to_the_dto()
    {
        const string json = """
            {
              "txnID": "id", "refNumber": "ref", "memo": "note",
              "fromInventorySiteRef_ListID": "from", "toInventorySiteRef_ListID": "to",
              "lineItems": [{ "itemRef_ListID": "item", "quantity": 12 }]
            }
            """;

        var dto = JsonSerializer.Deserialize<TransferInventoryCreateDto>(
            json, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;

        Assert.Equal("id", dto.TxnID);
        Assert.Equal("ref", dto.RefNumber);
        Assert.Equal("note", dto.Memo);
        Assert.Equal("from", dto.FromInventorySiteRef_ListID);
        Assert.Equal("to", dto.ToInventorySiteRef_ListID);
        Assert.Equal("item", dto.LineItems!.Single().ItemRef_ListID);
        Assert.Equal(12, dto.LineItems!.Single().Quantity);
    }

    [MySqlFact]
    public async Task Creating_a_bill_still_works()
    {
        var id = Guid.NewGuid().ToString();
        BillCreateDto Bill() => new()
        {
            TxnID = id,
            RefNumber = "PO-1",
            LineItems = [new TxnItemLineCreateDto { ItemRef_ListID = TestDatabase.ItemA, Quantity = 2 }],
        };

        await using var first = database.CreateContext();
        await using var second = database.CreateContext();

        Assert.Equal(201, Read(await new BillController(first).Create(Bill())).Status);
        Assert.Equal(200, Read(await new BillController(second).Create(Bill())).Status);
    }

    // ── Helpers ──────────────────────────────────────────────────────────────

    private static TransferInventoryCreateDto ValidTransfer(string? id = null) => new()
    {
        TxnID = id ?? Guid.NewGuid().ToString(),
        FromInventorySiteRef_ListID = TestDatabase.Warehouse,
        ToInventorySiteRef_ListID = TestDatabase.Display,
        LineItems =
        [
            new() { ItemRef_ListID = TestDatabase.ItemA, Quantity = 12 },
            new() { ItemRef_ListID = TestDatabase.ItemB, Quantity = 3 },
        ],
    };

    private async Task<(int Status, ApiResponse<TransferInventoryResponseDto> Body)> CreateAsync(
        TransferInventoryCreateDto dto)
    {
        await using var db = database.CreateContext();
        return Read(await new TransferInventoryController(db).Create(dto));
    }

    private static (int Status, ApiResponse<T> Body) Read<T>(ActionResult<ApiResponse<T>> result)
    {
        var response = Assert.IsAssignableFrom<ObjectResult>(result.Result);
        return (response.StatusCode!.Value, Assert.IsType<ApiResponse<T>>(response.Value));
    }

    private async Task<(int Transfers, int Lines)> CountRowsAsync()
    {
        await using var db = database.CreateContext();
        return (await db.TransferInventories.CountAsync(), await db.TransferInventoryLineDetails.CountAsync());
    }
}
