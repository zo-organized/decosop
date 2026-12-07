# DecoLibrary pilot — release spec

**Status:** v5. v4 after three external reviews; v5 drops the legacy Favorites carry-over (D14), matches imports by source file, writes down the pre-pilot page rule (D15) and the single-department import (§6.7). Decisions D1–D15 settled; remaining items in §10.
**Date:** 2026-12-03
**Based on:** `origin/main` at `b7c7f41` (Online Binder + users/lists from PR #3, catalog-sync fix from PR #4).
**Installed today on DECO-HOST:** v2.2.3 (fix-only; no Binder).

---

## 1. Goal

Move the practice's Word SOPs into the Online Binder, where they become the official, editable
procedures, while every other file (Excel, PDF, images, scans) stays a synced file opened the way it
is today. Staff use one place for both: **DecoLibrary**, with two areas, **SOPs** and **Docs**.

The pilot is one department, in two stages (§8.4):

**Ready to archive** — staff in that department can, from ordinary staff PCs:

1. find the official SOP page by browsing, search, Favorites or To Review;
2. edit it, and see the change in its history;
3. open a workbook linked from it in Excel, as today.

**Pilot complete** — after that department's verified originals are archived:

4. the archived Word original can be found and recovered;
5. every accepted page still opens through the Library (old Favorites and links of archived Word
   files are not carried over: D14);
6. a restored Binder backup contains the page with its official history.

## 2. Decisions already made

| # | Decision |
|---|---|
| D1 | Word SOPs are imported into Binder pages. Once accepted, the Binder page is the official SOP and is edited online. |
| D2 | Excel, PDF, image and scan files stay synced files and open as they do now. PDFs are **not** converted to HTML. |
| D3 | After acceptance, Word originals move **out** of the synced SOP folders into a OneDrive archive folder (e.g. `z KEEP ARCHIVE WORD SOPs`), same department structure. Moves are per verified file list, never a whole folder blindly. |
| D4 | No Word exporter. If the practice ever goes back to Word: unchanged SOPs use the archived original; edited SOPs get their Binder edits applied by hand; Binder-only SOPs are copied into Word. The "Changes since switching to Binder" report (§6.5) is the to-do list for that. |
| D5 | **Option A — live edits.** Saving an official SOP page makes the new content official immediately. Every official version is kept permanently (§6.3). Draft-and-publish (Option B) is deferred until employee review is built. |
| D6 | SOPs get their own **business module**. Docs do not get one yet: they are synced files shown in the Library. File handling and page editing are shared capabilities (§4). |
| D7 | Three actions stay separate everywhere: **Accept** an import ("this Binder copy is ready and official"), **To Review** ("bookmark for me"), **Assign** ("these employees must review this version" — future, §9). |
| D8 | "Saved by" is recorded from day one, separately from "made official by". It records the **chosen profile**, not a verified person (§6.4). |
| D9 | Staff-facing name is **DecoLibrary**, in the header and window title only. The `DecoSOP` Windows service, repository, updater settings, installer display name, install paths and database file names do **not** change in the pilot. |
| D10 | No MediatR. Plain command/query handler classes. EF Core + SQLite stay underneath. Dapper and SQL Server are separate, later decisions. |
| D11 | Existing **Docs** Binder pages stay available, and staff may create new ones. They are ordinary pages: history and "saved by", but no acceptance, official versions or report. |
| D12 | Old list entries are **not rewritten** at acceptance. While an accepted SOP's Word file is still in the catalog, opening it (from a list or anywhere else) leads to the official page (§6.2). Favorites on renamed files may still be lost, as already accepted. |
| D14 | **No legacy Favorites carry-over.** Favorites and lists are barely used yet, so nothing special keeps them working after an original is archived: the folder sync removes the archived file's Favorite as for any removed file, and an old To Review or custom-list entry shows as missing. Staff remove it and add the Binder page. Favorites and lists of Binder pages and of files that stay in place work as before. |
| D15 | **Pre-pilot pages are read-only.** A Binder SOP page with no SOP record (written before the pilot, including earlier trial imports) can be read, and is labelled "Pre-pilot, not an official SOP". Editing and restoring an earlier version are refused; delete goes through Retire (which records the retirement); there is no way to adopt such a page as an official SOP. Re-import the Word original instead. |
| D13 | Branches follow `docs/GIT-PROTOCOL.md`: work branches from `development` (fast-forwarded to `main` on 2026-12-03); pull requests target `development`. |

## 3. Terms

| Term | Meaning |
|---|---|
| **Library** | The staff-facing app (DecoLibrary): browsing, search, lists, viewing. |
| **SOPs / Docs** | The two areas of the Library. Each mirrors one root folder. Both can hold Binder pages, but only SOP pages follow SOP rules (D6, D11). |
| **Section** | A folder in the Binder (OneNote's word). Sections mirror the department folder structure. |
| **Page** | A rich-text Binder page with version history. |
| **Synced file** | A file in a watched folder, catalogued by the folder sync. |
| **SOP record** | The Sop module's record that a procedure exists, where it came from, and which copy is official. |
| **Official version** | An unchangeable snapshot of SOP content that staff were directed to at some point. |

## 4. Architecture

### 4.1 Target shape (ZO conventions)

Same folder, project and namespace conventions as ZO, so modules are easy to find, reference, and
later move or swap.

```
_Core/
  Core.Domain/            small shared kernel (base entity types), same names as ZO
  Core.Application/       ICommandHandler<TCommand,TResult>, IQueryHandler<TQuery,TResult>
_Modules/
  Sop/                    BUSINESS — which copy is official, acceptance, retiring,
    Sop.Domain/             official versions, "changes since switching" report
    Sop.Application/
    Sop.Infrastructure/
  File/                   CAPABILITY — folder sync, file catalog, preview/PDF conversion,
                            opening in Office, text extraction. Knows nothing about SOPs.
  Pages/                  CAPABILITY — rich-text pages, versions, restore, Word→HTML import,
                            sanitising. Knows nothing about SOPs.
  Search/                 CAPABILITY — index and search across whatever registers with it.
DecoSOP (host project)    Blazor screens ("Library"), Program.cs, Windows service, installer.
tests/                    one test project per module, plus the existing DecoSOP.Tests.
```

Rules (same as ZO):

- Dependencies point inward: Infrastructure → Application → Domain.
- Modules refer to each other **only by IDs and strings** — never each other's classes or tables.
- All SQL / EF code stays in `*.Infrastructure`. Swapping SQLite for SQL Server means replacing
  those projects only.
- One folder per command or query: `Commands/AcceptImportedSop/AcceptImportedSopCommand.cs` +
  `AcceptImportedSopCommandHandler.cs`.
- Each module registers itself with one call (`services.AddSopModule(...)`).
- Namespaces follow folders (`Sop.Application.Commands.AcceptImportedSop`).

### 4.2 What the pilot builds vs. what moves later

The pilot does **not** reorganise the whole app first. It builds the **Sop module** in the target
shape, beside today's code:

- `Sop.Application` declares the interfaces it needs from the rest of the app
  (for example `ISopPageStore`, `ISourceFileCatalog`). The host wires them to today's
  `OnlineBinderService` and catalog services through small adapters.
- The working folder sync is **not** touched: file matching, rename handling, catalog removal
  and the cleanup of a removed file's Favorites stay exactly as they are (D14).
- Moving `File`, `Pages` and `Search` into their own modules happens afterwards, one pull request
  each, with all tests passing at every step and no behaviour change.

### 4.3 Data ownership

- Existing tables stay as they are, including the `Module` (`sop` / `doc`) field on Binder
  sections and pages. It identifies which library a page belongs to; SOP rules do not depend on it.
- The Sop module owns **new** tables only (§6.1). They live in `decosop-online.db`, next to the
  pages they refer to, so that saving an official page and recording its official version commit
  in **one transaction**. The tables are Sop-owned; no other module reads them directly.
- Page IDs and Binder links do not change.

### 4.4 The boundary test

`AcceptImportedSopCommandHandler` (and the other Sop handlers) must be unit-testable with **no**
Blazor, EF Core, SQLite or folder sync — only fakes of the Sop interfaces. If that is true, the
boundary is right.

## 5. What exists today (`origin/main`)

| Area | Today |
|---|---|
| Binder pages | `OnlineSection` / `OnlinePage` / `OnlinePageVersion` in `decosop-online.db`. Saving stores the **previous** content as a version. Version history keeps the **50 most recent** per page; older ones are deleted (`OnlineBinderService.PruneVersionsAsync`). Concurrent edits are detected (version check). Restore puts an old version back. Pages are soft-deleted. |
| Version metadata | `Version`, `Title`, `Html`, `SavedAt`. **No "saved by".** |
| Write paths | Screens call the Binder service directly: the editor calls `CreatePageAsync` and `SavePageAsync` (including "save anyway" over a conflicting edit, and moving a page to another section); the page view calls `RestoreVersionAsync` and `DeletePageAsync`. Sections can only be deleted when empty. |
| Schema upgrades | The app adds missing **tables** at startup (`SchemaUpgrader`), but **not new columns** on existing tables — those need their own upgrade step. The importer CLI calls `EnsureCreatedAsync` only, so it does not add new tables to an existing Binder database. |
| Word import | CLI `DecoSOP.exe import-online "<folder>" [--module sop\|doc] [--db <path>] [--dry-run]` (as it was before the pilot; §6.7 for the pilot version). Skips `!` folders, `TO FILE` / `TO GO THRU`, `tmp`, and `z` folders except `z CATALOGS` / `z QUICK REFS`. Skips a page whose title already exists in its section. Records **no link back** to the source file. |
| Users and lists | `AppUser` profiles chosen from a **Choose user** menu (no sign-in). Built-in lists **Favorites** and **To Review**, plus custom lists. List items reference `EntityType` + `EntityId` (`SopFile`, `OfficeDocument`, categories, `OnlinePage`). |
| Layout | One left menu (folder tree, with the open folder's pages under "Contents"). A middle column appears only when a list is open. |
| Open in Office | `ms-word:` / `ms-excel:` links built from an open-base setting. The server is set to "Local path (same machine only)", which does not work from staff PCs. |

## 6. SOP behaviour

### 6.1 SOP record and states

Each imported Word SOP gets one **SOP record**:

| Field | Purpose |
|---|---|
| `SopId` | Identity. |
| `PageId` | The Binder page. |
| `SourceRelativePath` | The Word file's path under the SOP root at import (kept after the file is archived). This is the SOP's **source identity** for the importer (§6.7). |
| `SourceCatalogId` | The Word file's catalog ID (`SopFile.Id`) at import, used to send readers to the page while the file is in the catalog (§6.2). Kept after the file leaves the catalog, for the record. |
| `SourceHash` | SHA-256 of the Word file's content at import, re-checked at acceptance and before archiving (§6.6). Size and modified time are recorded for display only. |
| `State` | See below. |
| `ImportedAt`, `AcceptedAt`, `AcceptedBy`, `RetiredAt`, `RetiredBy` | Who did what, when (profiles — see §6.4). |
| `ArchivedPath`, `ArchivedAt` | Where the Word original actually went, recorded only once the move is verified (§8.4). |
| `OfficialVersionId` | The current official version (§6.3). |

States:

| State | Browsing, search and lists open | Where the page can be edited |
|---|---|---|
| **Imported** | The Word original | Nowhere — waiting in **Review imports**. |
| **Flagged** | The Word original | Only inside **Review imports**, to fix the conversion. Accept when fixed. |
| **Official** | The Binder page | The normal editor — every save is official (D5). |
| **Retired** | Nothing (shown as retired) | Nowhere. |

- **Review imports** is an explicit workflow screen listing Imported and Flagged SOPs and the
  exceptions list. It is the **only** place an unaccepted working copy can be opened or edited.
  Ordinary browsing, search and lists never open a working copy; they open the Word original.
- This is a **workflow boundary, not access control.** Anyone who opens Review imports can use it;
  the chosen profile only records who did. A named reviewer owns it during the pilot (§10). An
  enforceable restriction needs real sign-in (§9).

- **Pre-pilot pages (D15):** a Binder SOP page with no SOP record, including pages from earlier
  trial imports, is readable and labelled **"Pre-pilot, not an official SOP"**. Edit and restore
  are refused with that reason; delete goes through **Retire**, like any SOP; there is no adopt
  feature.
- **Binder-only SOPs** (written directly in the Binder, no Word original): the first save creates
  the SOP record directly as **Official**, records official version 1, and puts it on the report
  as **New in Binder**. It never passes through Imported or Flagged.
- Acceptance can be done one SOP at a time or **for a whole section at once**. Section acceptance
  skips Flagged SOPs and any SOP whose source fails the hash check (§6.6); those stay on the
  exceptions list.
- **Responsibility:** one named person (or a small named group) owns Review imports: acceptance
  and clearing the exceptions list during the pilot (§10).

### 6.2 Readers are sent to the official copy

One rule: **while an Official SOP's Word file is still in the catalog, anything that opens it
opens the official page instead.** The Sop module answers "is this catalog file ID an Official
SOP's source, and if so, which page?"; browsing, search and the Word file's own address ask it.

- **The stored catalog ID is authoritative.** The lookup is by `SourceCatalogId` only.
  `SourceRelativePath` is for display, the report and the importer. If an unrelated Word file is
  later put at the old path, it gets a new catalog ID and opens normally. Catalog IDs must never
  be reused (the table's key is `AUTOINCREMENT`; tested).
- Opening the Word file in the Library shows **"This SOP now lives in the Binder"** with a link to
  the page, not the Word content. A list entry that points at the Word file leads there too.
- Search results for the Word file point to the page.
- Imported and Flagged working copies are never opened by browsing, search or lists (§6.1).
- **No legacy Favorites carry-over (D14).** List entries are not rewritten (D12), and nothing keeps
  them working after the original is archived:
  - after archiving, the folder sync **removes the archived file's Favorite**, as it does for any
    file that leaves the catalog;
  - an old **To Review** or custom-list entry may remain and **show as missing**. Staff remove it
    and add the Binder page instead. There is no promise that old stars or links keep working.
  - Favorites and lists of Binder pages, and of files that stay in place, work as before.

### 6.3 Official versions are kept, unchanged

Under D5 every save of an Official page is official. So:

- **At acceptance and on every save of an Official page**, the Sop module stores an **official
  version**: an unchangeable copy of the content (`Title`, `Html`), the page version number, the
  time, the profile that saved it, and why (`Accepted`, `Edited`, `Restored`).
- Official versions are **never pruned**. The 50-version limit continues to apply to ordinary
  Binder history only.
- The page save and the official-version record commit together, or neither does (§4.3). If the
  official-version write fails, the page keeps its previous official content.

**Every way a page can change goes through one Sop operation.** Today the screens call the Binder
service directly (§5), so adding an Accept handler alone would leave back doors. For pages that
belong to an SOP record:

| Screen action today | Goes through |
|---|---|
| Create page (SOP area) | `CreateBinderSop` — creates the page, the Official SOP record and official version 1 together. |
| Save, including "save anyway" over a conflict and moving to another section | `SaveSopPage` — saves and records the official version (Official), or saves the reviewer's working copy (Flagged); refused for Imported and Retired. |
| Restore an old version | `RestoreSopVersion` — a save like any other; produces a new official version. |
| Delete page | `RetireSop` — retires the SOP (with confirmation); the page is soft-deleted and its official versions are kept. An Official SOP page cannot be deleted without being retired. |
| Accept / Flag | `AcceptImportedSop` / `FlagImportedSop`. |

The Binder service's direct write methods are no longer called by screens for SOP pages. Docs
pages keep using them (D11).

**Acceptance tests:**

- Accept an SOP, then save it 51 more times. The first official version (and every one after it)
  still opens, with exactly the content it had.
- Two editors save the same version at once: one wins, the other gets the conflict; if the second
  chooses "save anyway", both saves have official versions.
- Restore an old version: a new official version appears.
- Force the official-version write to fail (real SQLite, not a fake): the page still shows its
  previous official content, and no partial version is left.

### 6.4 "Saved by" and "made official by"

- Add `SavedBy` (the chosen profile) to Binder page saves and versions, for SOP and Docs pages
  alike. It is a Pages capability, not a Sop rule. Versions saved before the upgrade show
  **"unknown"**.
- `SavedBy` is a **new column on existing tables**, which `SchemaUpgrader` does not add (§5).
  PR 1 must include an explicit column upgrade step for `decosop-online.db`, tested on a copy of
  a real Binder database.
- `AcceptedBy` / `RetiredBy` on the SOP record and on official versions are separate from
  `SavedBy`.
- The **Choose user** menu is a profile picker, not a sign-in. Recording it is useful edit
  history; it is **not** evidence that a particular person read or approved something. Real
  sign-in must be decided before employee review and acknowledgment are built (§9).

### 6.5 Report: "Changes since switching to Binder"

One screen (and export to Excel), listing:

| Column | Content |
|---|---|
| SOP | Title and section. |
| Original | Word path at import (and archive location once moved). |
| Became official | Date and official version. |
| Edits since | Number of official versions after acceptance; last edit date; last saved by. |
| Kind | **Edited since switch**, **New in Binder** (no Word original), or **Retired**. |

A new SOP written once in the Binder and never edited **must** appear (it is "New in Binder"),
which is why this report is driven by SOP records, not by "version > 1".

### 6.6 Changed originals — checked at acceptance and before archiving

The Word file's **content hash** is the deciding check. A changed modified-time with the same hash
does not block anything.

| When | Check | If it fails |
|---|---|---|
| **At acceptance** (single or section-wide) | Hash matches `SourceHash` | Not accepted; goes on the exceptions list. |
| **Before archiving** (§8.4) | Hash still matches | **Not moved, and the Binder page stays official** — staff may already have edited it. The Word file stays where it is and goes on the exceptions list; the reviewer reconciles the Word edit into the page (or decides it can be dropped), then the file can be archived. |

- A **changed, missing or unreadable** file stays on the exceptions list until the responsible
  person resolves it. Which copy staff are sent to depends on the SOP's state, not on the
  exception: before acceptance the Word file stays official; after acceptance the Binder page does.
- The Binder page is never overwritten automatically.
- After a move is verified, the actual archive destination is recorded on the SOP record
  (`ArchivedPath`, `ArchivedAt`).

### 6.7 Importing: one SOP per Word file

The importer matches SOPs by their **source** (the Word file's path under the SOP root), never by
title. Re-running it is safe:

- Two different Word files with the same title (for example `Opening.doc` and `Opening.docx` in
  one folder) are two SOPs, and both are imported.
- A Word file that already has an SOP record is **never imported again and never overwritten**:
  - unchanged (same content hash): skipped;
  - changed, and its SOP is still **Imported** or **Flagged**: it is flagged in **Review imports**
    with the reason "The Word original has changed since it was imported";
  - changed, and its SOP is **Official**: the Binder page stays official (§6.6); the reason is
    recorded on the SOP for the exceptions list;
  - its SOP is retired: skipped.
- Each skip and its reason is in the import report.

**Importing one department.** The source path is always taken under the **SOP root** (the folder
the app syncs, `FolderSync:Sop:Root`), never under the folder being imported, so it matches the
file catalog and a later import from the root sees the same files. The Binder folders are built
from the SOP root too, so the department is kept as the top folder. For an SOP import
`--sop-root` is **required**; it has no default, because a department folder taken as the root
could still match a root file of the same name in the catalog. The import folder must be inside
`--sop-root`. An SOP import is refused before anything is written (the Binder database is not
created or upgraded) when `--sop-root` is missing, when the folder is outside it, when the folder
has no Word files to import, or when **no** file is in the file catalog (almost always a wrong
`--sop-root` or `--catalog-db`). A single file missing from the catalog is still imported and
shows as an exception in Review imports. Docs imports (`--module doc`) do not use `--sop-root`.

Pilot import of one department, on DECO-HOST, with the data directory `C:\DecoSOP`. Preview with
`--dry-run` first (it writes nothing and reports how many files the catalog matched), then run it
without:

```powershell
C:\DecoSOP\DecoSOP.exe import-online "<SOP root>\<Department>" --sop-root "<SOP root>" --db C:\DecoSOP\decosop-online.db --catalog-db C:\DecoSOP\decosop.db --dry-run
```

`<SOP root>` is exactly the value of `FolderSync:Sop:Root` in `appsettings.Production.json`, and
`<Department>` the pilot department's folder under it (§10). The CSV report is written beside
`decosop-online.db`.

## 7. Library screens

### 7.1 OneNote-style layout

```
| Sections (left) | Contents of the selected section (middle) | Page or file (right) |
```

- **Left:** the section tree for the current area (SOPs or Docs). Nested folders stay nested.
- **Middle:** everything in the selected section — Binder pages **and** that folder's synced files
  (Excel, PDF, images), with subsections as collapsible groups. Sections mirror folder paths, so
  the pages and files of one department appear together.
- **Right:** the page or the file viewer.
- **Favorites, To Review and custom lists** open in the same middle column, **grouped by
  section**. Their entries open through the same route as normal browsing (§6.2).

### 7.2 Buttons by type

| Item | Primary action |
|---|---|
| Official SOP page | **Edit page** (online editor) |
| Imported / Flagged SOP | **Open original** (staff); the working copy opens only from **Review imports** (§6.1) |
| Excel workbook | **Open in Excel** |
| Word file (not an SOP, or not yet official) | **Open in Word** / **View** |
| PDF, image, scan | **View file** |

### 7.3 Naming

Header and window title read **DecoLibrary**. Navigation shows **SOPs** and **Docs**. Nothing else
is renamed (D9).

## 8. Release plan

### 8.1 Pull requests (each reviewed and merged separately)

1. **Sop module — first complete workflow.** Sop projects in the ZO shape; SOP record, states,
   accept (single and by section, with the hash check), flag, retire; every page write routed
   through a Sop operation (§6.3); official versions; Binder-only SOPs; the "official copy" lookup
   used when an Official SOP's Word file is opened or found (§6.2; no legacy Favorites carry-over,
   D14); the Review imports screen (§6.1); `SavedBy` with its column upgrade step (§6.4);
   importer records source path, catalog ID and hash, creates SOP records, matches by source
   rather than title (§6.7), and upgrades an existing Binder database the same way the app does.
   Tests per §8.2.
2. **Library layout.** OneNote-style three columns (§7), buttons by type, DecoLibrary header.
3. **Report and safety.** "Changes since switching" report (§6.5); changed-originals exceptions
   (§6.6); **automatic verified Binder backup** (scheduled SQLite backup of `decosop-online.db` to
   a folder outside the synced folders, checked with an integrity check, several kept);
   ImageSharp update for the known advisory.
4. **Module moves (can follow the pilot).** `Pages`, then `File`, then `Search` into `_Modules`,
   one PR each, no behaviour change.

### 8.2 Tests required before release

- Sop handler unit tests with fakes only (boundary test, §4.4).
- The four §6.3 acceptance tests (51+ saves; simultaneous saves; restore; failed official-version
  write on real SQLite).
- No screen can change or delete an SOP page without going through a Sop operation.
- Accept-by-section skips Flagged SOPs and SOPs that fail the hash check.
- Hash check: changed content blocks acceptance and archiving; a modified-time change alone does
  not; missing and unreadable files go to the exceptions list.
- Redirect: while an Official SOP's Word file is in the catalog, the file, its search hit and a
  list entry pointing at it all lead to the page.
- **After archiving (documented behaviour, D14):** the sync removes the archived file's Favorite;
  an old To Review entry shows as missing; staff can remove it and add the Binder page, which then
  appears once. A file that stays in place keeps its Favorite.
- **Same path, different file:** after archiving, put an unrelated Word file at the old path. It
  gets a new catalog ID and opens normally. Catalog IDs are not reused.
- **Failed archive check after acceptance:** edit the Word file after its SOP is Official. The file
  is not moved, it goes on the exceptions list, and opening the Word file still leads to the
  Binder page throughout.
- A Binder-only SOP becomes Official on first save and appears in the report as "New in Binder".
- Imported and Flagged working copies open only from Review imports; browsing, search and lists
  open the Word original.
- `SavedBy` column upgrade on a copy of an existing Binder database.
- Importer run against an **existing** Binder database creates the new tables and columns.
- Importer by source (§6.7): two distinct sources with the same title both import; re-running an
  unchanged source creates no duplicate; re-running a changed source never overwrites: an Imported
  SOP is flagged in Review imports with the reason, an Official one stays official.
- Importing one department (§6.7): a department-folder import stores catalog-matching paths and
  keeps the department folder; importing from the SOP root afterwards creates no duplicates; a
  folder outside `--sop-root` is refused; an SOP import matching no catalog file is refused; an SOP
  import without `--sop-root` is refused even when a file name matches a root file; an SOP import
  of a folder with no Word files is refused and creates no database.
- All existing tests, including the 19 folder-sync regressions, still pass.

### 8.3 Before installing on DECO-HOST

1. **Rehearse the import** into a fresh database from a copy of the server's current SOP files.
   Check counts, skipped folders, and a sample of complex SOPs (tables, images, links).
   *(The 1,038-page Binder on Jennifer's PC is a trial; it is not carried over unless decided.)*
2. **Rehearse a second import into that same database** (and into a copy of an older Binder
   database), to prove the importer upgrades an existing database — not only a fresh one.
3. **Upgrade test** on a copy of the v2.2.3 database: install the release candidate, confirm the
   catalog, favorites and sync still work and the new tables are created.
4. **Staff-PC test:** from an ordinary staff PC, browse, search, open a page, edit it. Open a test
   workbook in Excel, save a harmless change, and reopen it from a **second** PC to confirm the
   change arrived. This requires **Open in Office** to be switched to the SharePoint/OneDrive URL.
5. **Binder backup restore test:** restore the automatic Binder backup and open an edited page
   with its history and official versions.
6. **Fresh stopped-service backup** of `C:\DecoSOP` data (service name exactly `DecoSOP`).
7. Release, then install — each with Jennifer's separate approval.

### 8.4 Pilot and rollout

**Stage 1 — Ready to archive**

1. **Pilot department** (small). Start fresh: import that department's current Word SOPs with
   the command in §6.7 (`--sop-root` set to the synced SOP root), check, accept by section, staff
   use it.
2. Stage 1 passes when checks 1–3 in §1 work for that department's staff on ordinary staff PCs.

**Stage 2 — Archive and complete**

3. **Before moving any Word originals:** remove the auto-`--resync` fallback from the rclone sync
   script (it can bring moved files back), and preview the sync's planned changes.
4. Build the move list from SOPs that are Official **and** pass the hash check again (§6.6).
   Files that fail are not moved and go on the exceptions list. Which copy stays official follows
   the SOP's state: Imported and Flagged SOPs stay official in Word; an Official SOP that fails the
   check stays official in the **Binder**, and the reviewer reconciles the Word edit.
5. **Archive** those originals via OneDrive web "Move to", into the archive folder.
6. Verify each move (file present in the archive, gone from the synced folder, sync quiet), then
   record `ArchivedPath` / `ArchivedAt`.
7. **Pilot complete** when checks 4–6 in §1 pass: recover one archived original (this also proves
   the archive is covered by the server backups); open accepted pages through the Library,
   by browsing and search; restore a Binder backup and find the official history.
8. Repeat per department.

## 9. Out of scope (planned or possible later)

| Item | Note |
|---|---|
| **Employee review / acknowledgment** | Planned SOP feature. Assignments point to an **official version**, which §6.3 already keeps. Needs real sign-in first, and likely draft-and-publish (Option B). |
| Sign-in / verified identity | Required before acknowledgments mean anything. |
| Docs business module | Only when a real document rule appears (issuing forms, replacing manuals, retention). |
| Dapper, SQL Server | Separate decisions; only `*.Infrastructure` changes. |
| PDF→HTML, Word exporter | Not planned (D2, D4). |
| Renaming service, repo, installer, paths | Not in the pilot (D9). |
| Copy-link subheader, Rename button, broken-link report | Optional extras. |

## 10. Open decisions for Jennifer

**Settled:** branch flow (D13) and Docs pages (D11), both 2026-12-03.

**Before the staff pilot**

1. **Pilot department** — which one.
2. **Reviewer** — the named person (or people) who owns Review imports and the exceptions list.

**Before moving any Word files**

3. **Archive folder** — exact OneDrive location (outside the synced SOP folder).

**Separate**

4. **GitHub runner on DECO-HOST** (`actions.runner.Susguine-decosop.DECO-HOST`) — stopped since
   2026-12-03, unused by releases; leave stopped or remove.
