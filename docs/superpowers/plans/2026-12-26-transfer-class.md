# Class on stock transfers - backend plan

Date: 2026-12-26. Status: **dropped by the user on 2026-12-26. Do not build it.** QuickBooks 12 has no class field on inventory transfers, so the user removed the whole class feature: the class list sync, `GET /api/class`, and the class pickers in the mobile app. `amedb` was never changed.

**Goal:** let the scanner app choose one optional QuickBooks class for a whole transfer.

The mobile side is already built in `mobile-scanner-app` (uncommitted at the time of writing). Do not change that project from here. The field names below are the contract it uses.

**Already in progress in this worktree (seen uncommitted on 2026-12-26):** the `class` table, `ClassSync`, `GET /api/class`, `RefKind.Class`, and classes on bills. This plan covers only what transfers still need on top of that.

## What QuickBooks allows

`TransferInventoryAdd` has no `ClassRef`. Read from Intuit's QBFC10 library (qbXML 10.0): `TxnDate, RefNumber, FromInventorySiteRef, ToInventorySiteRef, Memo, ExternalGUID, lines(ItemRef, QuantityToTransfer)`. Newer qbXML versions were not checked. The user accepted that the class reaches QuickBooks **as memo text only**.

## Safety

- `amedb` is production. Ask the user before running any SQL against it. Run tests on a separate database.
- **Add the columns before starting the new API or sync app.** Both will read the new columns, and every transfer request fails with "Unknown column" if they are missing.
- Keep the class optional everywhere. Existing transfers and older app versions send none.

## Contract with the mobile app

`GET /api/class?isActive=true` is already built and matches what the app needs:

```json
{ "listID": "80000001-1234567890", "name": "North", "fullName": "Retail:North", "isActive": "true" }
```

`POST /api/transferinventory` accepts one more optional field, `classRef_ListID`.

Transfer responses (POST, list and single) add `classRef_ListID` and `classRef_FullName`.

## Steps

### 1. Schema

- [ ] Add the columns to `schema/transferinventory.schema.sql`, and add `schema/transferinventory.class.alter.sql` for existing databases:

```sql
ALTER TABLE `transferinventory`
  ADD COLUMN `ClassRef_ListID` varchar(36) DEFAULT NULL,
  ADD COLUMN `ClassRef_FullName` varchar(159) DEFAULT NULL;
```

`transferinventory` is latin1. Give `ClassRef_FullName` `CHARACTER SET utf8mb4` if class names may contain other characters; otherwise saving such a name fails in strict mode.

### 2. API

- [ ] `TransferInventory` model: add both columns. Create DTO: `ClassRef_ListID`. Response DTO and `MapToResponse`: both fields.
- [ ] `Normalize`: clean `ClassRef_ListID` like the site IDs, so blank becomes null.
- [ ] `Create`: when an ID is given, require an existing, active class, else 400 "The class does not exist or is inactive.". Do this after the existing-`TxnID` check, like the sites. Store `FullName` from the table, not from the client.
- [ ] `HasSameContent`: compare `ClassRef_ListID` with `SameId`. A retry with a different class must give 409.

### 3. Sync app: send the class as memo text

- [ ] `TransferSummary` and `HeadSql` in `TransferStore`: add `ClassRef_FullName`.
- [ ] `TransferXml.Build`: put `Class: <full name>` before the memo, joined with ". " like the existing long-reference text. Order: reference, class, memo. Keep the `MaxMemo` cut.
- [ ] Show the class on the Transfers page.

### 4. Tests

- [ ] API: transfer with a class (201, name filled in); without one (201, null); unknown or inactive class (400, nothing saved); same retry (200); retry with another class (409); retry after the class was deactivated (200).
- [ ] Sync: memo with class only, with class and memo, with long reference, class and memo; no class leaves the request unchanged.
- [ ] Run the existing API and sync app test suites.

### 5. Release order

1. Back up `amedb`, then add the `class` table and the transfer columns, with the user's approval.
2. Deploy the API and sync app.
3. Sync **Classes** once.
4. Release the mobile build. With an older API the app shows that classes are not available and still submits without one.
