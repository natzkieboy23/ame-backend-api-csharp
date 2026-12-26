using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using InventoryApi.Data;
using InventoryApi.DTOs.Common;
using InventoryApi.DTOs.TransferInventory;
using InventoryApi.Helpers;
using InventoryApi.Models;
using MySqlConnector;

namespace InventoryApi.Controllers;

/// <summary>
/// Stock transfers between inventory sites. Saving a transfer does not change stock
/// quantities: QuickBooks does that once the transfer has been sent to it.
/// </summary>
[ApiController]
[Route("api/transferinventory")]
public class TransferInventoryController : ControllerBase
{
    private const int     MaxRefNumberLength = 25;
    private const int     MaxMemoLength      = 1000;
    private const decimal MaxQuantity        = 9_999_999_999m; // decimal(16,6)

    private readonly InventoryDbContext _db;

    public TransferInventoryController(InventoryDbContext db) => _db = db;

    /// <summary>
    /// GET /api/transferinventory
    /// Optional filter: ?status=
    /// Returns transfers with their line items, newest first.
    /// </summary>
    [HttpGet]
    public async Task<ActionResult<ApiResponse<IEnumerable<TransferInventoryResponseDto>>>> GetAll(
        [FromQuery] string? status)
    {
        IQueryable<TransferInventory> query = _db.TransferInventories
            .AsNoTracking()
            .Include(t => t.LineItems);

        if (!string.IsNullOrWhiteSpace(status))
            query = query.Where(t => t.Status == status);

        var transfers = await query.OrderByDescending(t => t.TimeCreated).ToListAsync();
        var dtos = transfers.Select(MapToResponse).ToList();

        return Ok(ApiResponse<IEnumerable<TransferInventoryResponseDto>>.Ok(dtos, totalCount: dtos.Count));
    }

    /// <summary>
    /// GET /api/transferinventory/{id}
    /// Returns a single transfer with its line items.
    /// </summary>
    [HttpGet("{id}")]
    public async Task<ActionResult<ApiResponse<TransferInventoryResponseDto>>> GetById(string id)
    {
        var transfer = await FindTransferAsync(id);

        if (transfer is null)
            return NotFound(ApiResponse<TransferInventoryResponseDto>
                .Fail($"Transfer with TxnID '{id}' was not found."));

        return Ok(ApiResponse<TransferInventoryResponseDto>.Ok(MapToResponse(transfer)));
    }

    /// <summary>
    /// POST /api/transferinventory
    /// Creates a transfer. An optional client-generated TxnID (GUID) makes the request safe
    /// to retry: 201 when created, 200 with the existing transfer when the same content was
    /// already saved, 409 when that TxnID belongs to a different or deleted transfer.
    /// </summary>
    [HttpPost]
    public async Task<ActionResult<ApiResponse<TransferInventoryResponseDto>>> Create(
        [FromBody] TransferInventoryCreateDto dto)
    {
        Normalize(dto);

        string txnId;
        if (dto.TxnID is null)
        {
            txnId = Guid.NewGuid().ToString();
        }
        else
        {
            if (!Guid.TryParse(dto.TxnID, out var clientId))
                return Invalid("TxnID must be a valid GUID.");

            txnId = clientId.ToString("D");

            // Checked before validation, so a retry still succeeds if a site or item
            // was deactivated after the first attempt was saved.
            var existing = await FindTransferAsync(txnId);
            if (existing is not null)
                return ExistingTransferResult(existing, dto);
        }

        var requestError = ValidateRequest(dto);
        if (requestError is not null) return Invalid(requestError);

        var fromSite = await FindActiveSiteAsync(dto.FromInventorySiteRef_ListID!);
        if (fromSite is null) return Invalid("The From site does not exist or is inactive.");

        var toSite = await FindActiveSiteAsync(dto.ToInventorySiteRef_ListID!);
        if (toSite is null) return Invalid("The To site does not exist or is inactive.");

        var itemIds = dto.LineItems!.Select(l => l.ItemRef_ListID!).ToList();
        var items = (await _db.ItemInventories
                .AsNoTracking()
                .Where(i => itemIds.Contains(i.ListID) && i.IsActive == "true")
                .Select(i => new { i.ListID, i.FullName, i.Name })
                .ToListAsync())
            .ToDictionary(i => i.ListID, StringComparer.OrdinalIgnoreCase);

        var missingId = itemIds.FirstOrDefault(id => !items.ContainsKey(id));
        if (missingId is not null)
            return Invalid($"Item '{missingId}' does not exist or is inactive.");

        var now = DateTime.UtcNow;
        var transfer = new TransferInventory
        {
            TxnID                         = txnId,
            TimeCreated                   = now,
            TimeModified                  = now,
            EditSequence                  = EditSequenceHelper.Generate(),
            TxnDate                       = dto.TxnDate ?? now,
            RefNumber                     = dto.RefNumber,
            Memo                          = dto.Memo,
            FromInventorySiteRef_ListID   = fromSite.ListID,
            FromInventorySiteRef_FullName = fromSite.Name,
            ToInventorySiteRef_ListID     = toSite.ListID,
            ToInventorySiteRef_FullName   = toSite.Name,
            Status                        = "ADD",
            LineItems = dto.LineItems!.Select((line, index) =>
            {
                var item = items[line.ItemRef_ListID!];
                return new TransferInventoryLineDetail
                {
                    TxnLineID           = Guid.NewGuid().ToString(),
                    IDKEY               = txnId,
                    SeqNum              = index + 1,
                    ItemRef_ListID      = item.ListID,
                    ItemRef_FullName    = item.FullName ?? item.Name,
                    QuantityTransferred = line.Quantity,
                };
            }).ToList(),
        };

        _db.TransferInventories.Add(transfer);
        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateException ex)
            when (ex.InnerException is MySqlException { ErrorCode: MySqlErrorCode.DuplicateKeyEntry })
        {
            // A simultaneous request with the same TxnID was saved first.
            _db.ChangeTracker.Clear();
            var existing = await FindTransferAsync(txnId);
            if (existing is null) throw;
            return ExistingTransferResult(existing, dto);
        }

        return CreatedAtAction(nameof(GetById), new { id = transfer.TxnID },
            ApiResponse<TransferInventoryResponseDto>.Ok(MapToResponse(transfer), "Created successfully."));
    }

    // ─── Validation ───────────────────────────────────────────────────────────

    // Trims text, turns blanks into null and rounds quantities the way MySQL stores
    // them, so a retry compares equal to what was saved.
    private static void Normalize(TransferInventoryCreateDto dto)
    {
        static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

        dto.TxnID                       = Clean(dto.TxnID);
        dto.RefNumber                   = Clean(dto.RefNumber);
        dto.Memo                        = Clean(dto.Memo);
        dto.FromInventorySiteRef_ListID = Clean(dto.FromInventorySiteRef_ListID);
        dto.ToInventorySiteRef_ListID   = Clean(dto.ToInventorySiteRef_ListID);

        dto.LineItems = (dto.LineItems ?? [])
            .Select(l => new TransferInventoryLineCreateDto
            {
                ItemRef_ListID = Clean(l?.ItemRef_ListID),
                Quantity       = l?.Quantity is { } quantity
                    ? Math.Round(quantity, 6, MidpointRounding.AwayFromZero)
                    : null,
            })
            .ToList();
    }

    /// <summary>Checks that need no database. Returns the problem, or null if there is none.</summary>
    private static string? ValidateRequest(TransferInventoryCreateDto dto)
    {
        if (dto.FromInventorySiteRef_ListID is null) return "The From site is required.";
        if (dto.ToInventorySiteRef_ListID is null)   return "The To site is required.";
        if (SameId(dto.FromInventorySiteRef_ListID, dto.ToInventorySiteRef_ListID))
            return "The From and To sites must be different.";

        if (dto.RefNumber?.Length > MaxRefNumberLength)
            return $"RefNumber must be at most {MaxRefNumberLength} characters.";
        if (dto.Memo?.Length > MaxMemoLength)
            return $"Memo must be at most {MaxMemoLength} characters.";
        if (!Latin1Text.CanStore(dto.RefNumber)) return "RefNumber contains a character that cannot be saved.";
        if (!Latin1Text.CanStore(dto.Memo))      return "Memo contains a character that cannot be saved.";

        if (dto.LineItems is not { Count: > 0 }) return "At least one item is required.";

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in dto.LineItems)
        {
            if (line.ItemRef_ListID is null) return "Every line needs an item.";
            if (!seen.Add(line.ItemRef_ListID))
                return $"Item '{line.ItemRef_ListID}' is listed more than once.";
            if (line.Quantity is not > 0)
                return $"Item '{line.ItemRef_ListID}' needs a quantity greater than zero.";
            if (line.Quantity > MaxQuantity)
                return $"The quantity for item '{line.ItemRef_ListID}' is too large.";
        }

        return null;
    }

    private BadRequestObjectResult Invalid(string message) =>
        BadRequest(ApiResponse<TransferInventoryResponseDto>.Fail(message));

    private static bool SameId(string? a, string? b) =>
        string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    // ─── Queries ──────────────────────────────────────────────────────────────

    private Task<InventorySite?> FindActiveSiteAsync(string listId) =>
        _db.InventorySites
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.ListID == listId && s.IsActive == "true");

    private Task<TransferInventory?> FindTransferAsync(string txnId) =>
        _db.TransferInventories
            .AsNoTracking()
            .Include(t => t.LineItems)
            .FirstOrDefaultAsync(t => t.TxnID == txnId);

    // ─── Idempotent create helpers ────────────────────────────────────────────

    // Response for a create request whose TxnID is already in use. Never modifies the transfer.
    private ActionResult<ApiResponse<TransferInventoryResponseDto>> ExistingTransferResult(
        TransferInventory existing, TransferInventoryCreateDto dto)
    {
        if (existing.Status == "Deleted")
            return Conflict(ApiResponse<TransferInventoryResponseDto>
                .Fail($"Transfer with TxnID '{existing.TxnID}' was already submitted and has been deleted."));

        if (!HasSameContent(existing, dto))
            return Conflict(ApiResponse<TransferInventoryResponseDto>
                .Fail($"Transfer with TxnID '{existing.TxnID}' was already submitted with different contents."));

        return Ok(ApiResponse<TransferInventoryResponseDto>
            .Ok(MapToResponse(existing), "Transfer already exists."));
    }

    // Compares only what the client decides. Expects a normalized dto.
    private static bool HasSameContent(TransferInventory saved, TransferInventoryCreateDto dto)
    {
        if (!SameId(saved.FromInventorySiteRef_ListID, dto.FromInventorySiteRef_ListID) ||
            !SameId(saved.ToInventorySiteRef_ListID, dto.ToInventorySiteRef_ListID) ||
            saved.RefNumber != dto.RefNumber ||
            saved.Memo != dto.Memo)
            return false;

        var savedLines = saved.LineItems.OrderBy(l => l.SeqNum).ToList();

        return savedLines.Count == dto.LineItems!.Count &&
               savedLines.Zip(dto.LineItems).All(pair =>
                   SameId(pair.First.ItemRef_ListID, pair.Second.ItemRef_ListID) &&
                   pair.First.QuantityTransferred == pair.Second.Quantity);
    }

    // ─── Mapper ───────────────────────────────────────────────────────────────

    private static TransferInventoryResponseDto MapToResponse(TransferInventory t) => new()
    {
        TxnID                         = t.TxnID,
        TimeCreated                   = t.TimeCreated,
        TimeModified                  = t.TimeModified,
        EditSequence                  = t.EditSequence,
        TxnDate                       = t.TxnDate,
        RefNumber                     = t.RefNumber,
        Memo                          = t.Memo,
        FromInventorySiteRef_ListID   = t.FromInventorySiteRef_ListID,
        FromInventorySiteRef_FullName = t.FromInventorySiteRef_FullName,
        ToInventorySiteRef_ListID     = t.ToInventorySiteRef_ListID,
        ToInventorySiteRef_FullName   = t.ToInventorySiteRef_FullName,
        Status                        = t.Status,
        ExternalGUID                  = t.ExternalGUID,
        LineItems = t.LineItems.OrderBy(l => l.SeqNum).Select(l => new TransferInventoryLineResponseDto
        {
            TxnLineID        = l.TxnLineID,
            SeqNum           = l.SeqNum,
            ItemRef_ListID   = l.ItemRef_ListID,
            ItemRef_FullName = l.ItemRef_FullName,
            Quantity         = l.QuantityTransferred,
        }).ToList(),
    };
}
