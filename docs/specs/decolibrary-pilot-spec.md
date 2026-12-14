# DecoLibrary pilot — release spec

**Status:** v6. v5 dropped the legacy Favorites carry-over (D14), matched imports by source file,
wrote down the pre-pilot page rule (D15) and the single-department import (§6.7). **v6 replaces the
department-by-department switch with one announced go-live date** (D16–D19): conversions are
reviewed beforehand without changing what staff see, the reviewed pages are published together on
go-live, and only the verified list of migrated Word SOPs is archived, in batches. v6 also writes
down what opens where (§7.2, D20) and the behaviour baseline every review compares against (§7.4).
Decisions D1–D20 settled; remaining items in §10.
**Date:** 2026-12-07
**Based on:** `development` at `9354c1c` (Sop module from PR #7, Library layout from PR #8).
**Installed today on DECO-HOST:** v2.2.3 (fix-only; no Binder).

---

## 1. Goal

Move the practice's Word SOPs into the Online Binder, where they become the official, editable
procedures, while every other file (forms, Excel, PDF, images, scans) stays a synced file opened the
way it is today. Staff use one place for both: **DecoLibrary**, with two areas, **SOPs** and
**Docs**.

**One go-live date for everyone** (D16). Before it, conversions are reviewed department by
department, and staff keep using the Word SOPs exactly as now. On the announced date, every reviewed
SOP becomes official in the Binder at once, and from that day the Binder is the only official home
for SOPs. Forms stay Word files and workbooks stay Excel files.

The rollout has three checkpoints (§8.4):

**Ready for go-live** — every SOP on the migration list is reviewed and unchanged since its review,
the go-live rehearsal (§8.3) has passed, and Jennifer has said go.

**Live** — on go-live day, staff can, from ordinary staff PCs:

1. find the official SOP page by browsing, search, Favorites or To Review;
2. edit it, and see the change in its history;
3. open a workbook or form linked from it in Excel or Word, as today;
4. create a new SOP as a Binder page, or from a Word document, with no file moving (§6.8).

**Archive complete** — after the verified Word SOPs are moved out of the synced folders:

5. every archived Word original is in the archive inventory and can be found and recovered;
6. every published page still opens through the Library (old Favorites and links of archived Word
   files are not carried over: D14);
7. a restored Binder backup contains the pages with their official history.

## 2. Decisions already made

| # | Decision |
|---|---|
| D1 | Word SOPs are imported into Binder pages and reviewed before go-live. On go-live the reviewed page becomes the official SOP and is edited online from then on (D16, D17). |
| D2 | Forms (Word), Excel, PDF, image and scan files stay synced files and open as they do now. PDFs are **not** converted to HTML. Only Word files that became official SOPs are migrated. |
| D3 | During the go-live maintenance window, the Word originals **on the verified migration list** move **out** of the synced SOP folders into a OneDrive archive folder (e.g. `z KEEP ARCHIVE WORD SOPs`), same department structure, in verified batches recorded in an archive inventory (§8.4). Forms and other files beside them stay where they are. Never a whole folder blindly. |
| D4 | No Word exporter. If the practice ever goes back to Word: unchanged SOPs use the archived original; edited SOPs get their Binder edits applied by hand; Binder-only SOPs are copied into Word. The "Changes since switching to Binder" report (§6.5) is the to-do list for that. |
| D5 | **Option A — live edits.** Saving an official SOP page makes the new content official immediately. Every official version is kept permanently (§6.3). Draft-and-publish (Option B) is deferred until employee review is built. D5 applies from go-live on; the one exception is the initial migration, where review and publishing are separate steps (D17). |
| D6 | SOPs get their own **business module**. Docs do not get one yet: they are synced files shown in the Library. File handling and page editing are shared capabilities (§4). |
| D7 | Three actions stay separate everywhere: **Review** an import and later **Publish** it ("this Binder copy is checked" / "it is now official", D17), **To Review** ("bookmark for me"), **Assign** ("these employees must review this version" — future, §9). |
| D8 | "Saved by" is recorded from day one, separately from "made official by". It records the **chosen profile**, not a verified person (§6.4). |
| D9 | Staff-facing name is **DecoLibrary**, in the header and window title only. The `DecoSOP` Windows service, repository, updater settings, installer display name, install paths and database file names do **not** change in the pilot. |
| D10 | No MediatR. Plain command/query handler classes. EF Core + SQLite stay underneath. Dapper and SQL Server are separate, later decisions. |
| D11 | Existing **Docs** Binder pages stay available, and staff may create new ones. They are ordinary pages: history and "saved by", but no acceptance, official versions or report. |
| D12 | Old list entries are **not rewritten** at publish. While a published SOP's Word file is still in the catalog, opening it (from a list or anywhere else) leads to the official page (§6.2). Favorites on renamed files may still be lost, as already accepted. |
| D14 | **No legacy Favorites carry-over.** Favorites and lists are barely used yet, so nothing special keeps them working after an original is archived: the folder sync removes the archived file's Favorite as for any removed file, and an old To Review or custom-list entry shows as missing. Staff remove it and add the Binder page. Favorites and lists of Binder pages and of files that stay in place work as before. |
| D15 | **Pre-pilot pages are read-only.** A Binder SOP page with no SOP record (written before the pilot, including earlier trial imports) can be read, and is labelled "Pre-pilot, not an official SOP". Editing and restoring an earlier version are refused; delete goes through Retire (which records the retirement); there is no way to adopt such a page as an official SOP. Re-import the Word original instead. |
| D13 | Branches follow `docs/GIT-PROTOCOL.md`: work branches from `development` (fast-forwarded to `main` on 2026-12-03); pull requests target `development`. |
| D16 | **One announced go-live date.** Conversions may be reviewed department by department beforehand, but staff do not switch at different times: until go-live every SOP is read from Word, and from go-live every migrated SOP is read from the Binder. The Binder is the only official home for SOPs from that day. If something important is unresolved, the switch is held (§8.4). |
| D17 | **"Reviewed" is separate from "live", for the initial migration only.** A review records the Word source's fingerprint (content hash) **and** the exact Binder page version checked, and changes nothing staff see. If either changes before go-live, the SOP needs another review. On go-live the reviewed versions are **published**, not re-imported. Before go-live, unchanged sources keep their reviewed pages; only changed or new sources are converted again and reviewed again (§6.7). |
| D18 | **Archive only the verified migration list, in batches.** The list is exactly the Word files whose SOPs were published on go-live and whose content still matches the reviewed fingerprint. Before anything moves, the actual rclone task on DECO-HOST is checked so it cannot `--resync` moved files back (§8.3). A restorable Binder backup and an archive inventory are kept (§8.4). |
| D19 | **Future SOPs need no file moving.** After go-live a staff member either creates a Binder page or imports a Word document: upload it, preview the conversion, and save it as a Binder page (§6.8). There is no watched import folder and nothing to move afterwards. The uploaded Word file is **not** kept permanently unless Jennifer later asks for it. |
| D20 | **What opens where** is one written rule (§7.2): clicking an item reads it in the right-hand column; only an explicit **Edit** opens the Binder editor or the native app; no row launches an app or starts a download. Every review compares behaviour with the baseline in §7.4. |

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
| **Go-live** | The one announced date on which reviewed SOPs are published and the Binder becomes the official home for SOPs (D16). |
| **Reviewed** | A reviewer has checked a converted page against its Word original. Records the Word fingerprint and the page version checked; staff still read Word (D17). |
| **Publish** | The go-live command that makes every reviewed, unchanged SOP official, using the exact page version reviewed (§6.1). |
| **Migration list** | The Word files whose SOPs were published on go-live and still match their reviewed fingerprint: the only files that are archived (D18). |
| **Archive inventory** | The record of every archived Word file: SOP, original path, fingerprint, archive path, batch, and who verified it when (§8.4). |
| **Form** | A Word document that is filled in, not followed (a template, sign-in sheet, consent form). Not an SOP; stays a Word file (D2). |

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

## 5. What existed before the pilot (`main` at `b7c7f41`)

PR #7 (Sop module) and PR #8 (Library layout) have since changed some of this on `development`;
the behaviour staff saw before them is the baseline in §7.4.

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
| `SourceHash` | SHA-256 of the Word file's content at **import**. Kept for provenance; never changed by a review. Size and modified time are recorded for display only. |
| `ConvertedHash` | SHA-256 of the Word bytes the current working copy was converted from. Equals `SourceHash` until a changed source is converted again before go-live (§6.7). |
| `ReviewedHash`, `ReviewedPageVersion`, `ReviewedAt`, `ReviewedBy` | The Word fingerprint and the exact Binder page version the reviewer checked (D17). `ReviewedHash` is the fingerprint used at publish and before archiving (§6.6). Cleared when the review no longer holds. |
| `State` | See below. |
| `ImportedAt`, `AcceptedAt`, `AcceptedBy`, `RetiredAt`, `RetiredBy` | Who did what, when (profiles — see §6.4). For migrated SOPs, `AcceptedAt`/`AcceptedBy` record the **publish** at go-live. |
| `ArchivedPath`, `ArchivedAt`, `ArchiveBatch` | Where the Word original actually went, and in which batch, recorded only once the move is verified (§8.4). |
| `OfficialVersionId` | The current official version (§6.3). |

States:

| State | Browsing, search and lists open | Where the page can be edited |
|---|---|---|
| **Imported** | The Word original | Nowhere — waiting in **Review imports**. |
| **Flagged** | The Word original | Only inside **Review imports**, to fix the conversion. Mark reviewed when fixed. |
| **Reviewed** | The Word original (nothing changes for staff) | Only inside **Review imports**. Any save there changes the page version, so the review no longer holds and the SOP goes back to **Flagged**. |
| **Official** | The Binder page | The normal editor — every save is official (D5). |
| **Retired** | Nothing (shown as retired) | Nowhere. |
| **Not an SOP** | The Word file, as an ordinary Word file (a form, §6.7) | Nowhere; the working copy is soft-deleted. |

**Before go-live (migration).** Review imports offers **Mark reviewed** (one SOP or a whole
section), not Accept. Marking reviewed checks that the Word file's current hash equals
`ConvertedHash` (the bytes the working copy came from), then records `ReviewedHash` and
`ReviewedPageVersion`. It does not change
what staff see. **Marking a whole section reviewed skips** Flagged SOPs and SOPs that fail the hash
check (§8.2): each of those is reviewed on its own, so a flagged page is never marked reviewed just
because the rest of its section is ready.

A review **stops holding**, and the SOP needs another review, when either:

- the Word file's content changes (detected by the importer re-run and by the go-live check, §6.6);
- the working copy's page version changes (any save in Review imports).

**On go-live: Publish** (`PublishReviewedSops`, one command for the whole migration). For each
Reviewed SOP it re-checks both conditions, then makes the SOP **Official** with official version 1
equal to **the exact page version reviewed** (reason `Accepted`, recording who published and when).
It does not re-import or re-convert anything. An SOP that fails either check is not published and
is listed; whether the switch goes ahead with any SOP left out is Jennifer's go/no-go decision
(§8.4). Publish is all-or-nothing in one transaction: if it fails, nothing is official and staff
keep reading Word.

**After go-live.** The migration is closed: section-wide Mark reviewed and the go-live Publish are
no longer offered. An SOP still in Imported, Flagged or Reviewed after go-live was deliberately
left out at the go/no-go (a **named holdback**) and is listed on the exceptions list. Only a named
holdback can still be marked reviewed and published, one SOP at a time with the same checks, or
retired. No other SOP enters this path. If a holdback's Word file changes, the reviewer can
**re-import that file into the same held-back SOP** (§6.7): it becomes a new page version, any
earlier review is cancelled, and Word stays official until the SOP is reviewed again and published.

- **Review imports** is an explicit workflow screen listing Imported, Flagged and Reviewed SOPs and
  the exceptions list. It is the **only** place an unpublished working copy can be opened or edited.
  Ordinary browsing, search and lists never open a working copy; they open the Word original.
- This is a **workflow boundary, not access control.** Anyone who opens Review imports can use it;
  the chosen profile only records who did. A named reviewer owns it during the pilot (§10). An
  enforceable restriction needs real sign-in (§9).
- The **go/no-go screen**, which has the Publish button, is not in the sidebar. It is reached from a
  link on Review imports (Jennifer, 2026-12-13). This makes an accidental publish less likely; it
  does not restrict who can open the page.
- **Anyone may press Publish** (Jennifer, 2026-12-13). The app makes no check on the chosen
  profile, or that one is chosen; it only records it. What protects the switch is the go-live
  checks above, the tick box and the confirmation. Whether and when to go live is still Jennifer's
  decision (§8.4 step 6).

- **Pre-pilot pages (D15):** a Binder SOP page with no SOP record, including pages from earlier
  trial imports, is readable and labelled **"Pre-pilot, not an official SOP"**. Edit and restore
  are refused with that reason; delete goes through **Retire**, like any SOP; there is no adopt
  feature.
- **Binder-only SOPs** (written directly in the Binder, no Word original, or made from an uploaded
  Word document after go-live, §6.8): the first save creates the SOP record directly as
  **Official**, records official version 1, and puts it on the report as **New in Binder**. It
  never passes through Imported, Flagged or Reviewed.
- Mark reviewed can be done one SOP at a time or **for a whole section at once**. Section review
  skips Flagged SOPs and any SOP whose source fails the hash check (§6.6); those stay on the
  exceptions list.
- **Responsibility:** one named person (or a small named group) owns Review imports: reviewing
  and clearing the exceptions list before go-live (§10).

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
- Imported, Flagged and Reviewed working copies are never opened by browsing, search or lists
  (§6.1).
- **No legacy Favorites carry-over (D14).** List entries are not rewritten (D12), and nothing keeps
  them working after the original is archived:
  - after archiving, the folder sync **removes the archived file's Favorite**, as it does for any
    file that leaves the catalog;
  - an old **To Review** or custom-list entry may remain and **show as missing**. Staff remove it
    and add the Binder page instead. There is no promise that old stars or links keep working.
  - Favorites and lists of Binder pages, and of files that stay in place, work as before.

### 6.3 Official versions are kept, unchanged

Under D5 every save of an Official page is official. So:

- **At publish and on every save of an Official page**, the Sop module stores an **official
  version**: an unchangeable copy of the content (`Title`, `Html`), the page version number, the
  time, the profile that saved it, and why (`Accepted` — used for the go-live publish —,
  `Edited`, `Restored`).
- Official versions are **never pruned**. The 50-version limit continues to apply to ordinary
  Binder history only.
- The page save and the official-version record commit together, or neither does (§4.3). If the
  official-version write fails, the page keeps its previous official content.

**Every way a page can change goes through one Sop operation.** Today the screens call the Binder
service directly (§5), so adding an Accept handler alone would leave back doors. For pages that
belong to an SOP record:

| Screen action today | Goes through |
|---|---|
| Create page (SOP area), including a page made from an uploaded Word document (§6.8) | `CreateBinderSop` — creates the page, the Official SOP record and official version 1 together. |
| Save, including "save anyway" over a conflict and moving to another section | `SaveSopPage` — saves and records the official version (Official), or saves the reviewer's working copy (Flagged; a Reviewed SOP goes back to Flagged); refused for Imported and Retired. |
| Restore an old version | `RestoreSopVersion` — a save like any other; produces a new official version. |
| Delete page | `RetireSop` — retires the SOP (with confirmation); the page is soft-deleted and its official versions are kept. An Official SOP page cannot be deleted without being retired. |
| Mark reviewed / Flag (before go-live) | `MarkSopReviewed` / `FlagImportedSop`. |
| Publish (go-live) | `PublishReviewedSops` — all reviewed, unchanged SOPs at once (§6.1); after go-live, the single-SOP form for an SOP left out at the go/no-go. |

The Binder service's direct write methods are no longer called by screens for SOP pages. Docs
pages keep using them (D11).

**Acceptance tests:**

- Publish an SOP, then save it 51 more times. The first official version (and every one after it)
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
| Edits since | Number of official versions after publish; last edit date; last saved by. |
| Kind | **Edited since switch**, **New in Binder** (no Word original), or **Retired**. |

A new SOP written once in the Binder and never edited **must** appear (it is "New in Binder"),
which is why this report is driven by SOP records, not by "version > 1".

### 6.6 Changed originals — checked at review, at publish and before archiving

The Word file's **content hash** is the deciding check. A changed modified-time with the same hash
does not block anything. Two hashes are kept apart: `SourceHash` (the original import, for
provenance) and `ReviewedHash` (the fingerprint the reviewer checked, used by the later checks).

| When | Check | If it fails |
|---|---|---|
| **Mark reviewed** (single or section-wide) | Hash matches `ConvertedHash` | Not marked reviewed; goes on the exceptions list. Before go-live the next importer run converts it again; after go-live the reviewer re-imports a named holdback (§6.7). |
| **Publish at go-live** | Hash matches `ReviewedHash` **and** the page is still at `ReviewedPageVersion` | Not published; listed for the go/no-go (§8.4). Staff keep reading that SOP's Word file until it is reviewed and published. |
| **Before each archive batch** (§8.4) | Hash still matches the reviewed (or reconciled) hash | **Not moved, and the Binder page stays official.** The Word file stays where it is and goes on the exceptions list. |

**Resolving an Official SOP's changed Word file** (someone edited the Word copy after it was
reviewed). The reviewer opens the Word file and the page side by side (no diff viewer) and chooses:

- **Incorporate** — the Word change is brought into the page by hand, which saves a new official
  version;
- **Decline** — the reason is recorded; no content edit is made.

Both record the exact Word hash looked at and the profile. If the SOP was already in a pending
archive batch, the old entry is **superseded** in the same transaction (kept as history, never
deleted), and the file can be archived in a later batch, provided its hash still matches the one
recorded. A further Word edit puts it back on the exceptions list.

- A **changed, missing or unreadable** file stays on the exceptions list until the responsible
  person resolves it. Which copy staff are sent to depends on the SOP's state, not on the
  exception: before publish the Word file stays official; after publish the Binder page does.
- The Binder page is never overwritten automatically after publish.
- After a move is verified, the actual archive destination and batch are recorded on the SOP
  record (`ArchivedPath`, `ArchivedAt`, `ArchiveBatch`) and in the archive inventory (§8.4).

### 6.7 Importing: one SOP per Word file

The importer matches SOPs by their **source** (the Word file's path under the SOP root), never by
title. Re-running it is safe:

- Two different Word files with the same title (for example `Opening.doc` and `Opening.docx` in
  one folder) are two SOPs, and both are imported.
- A Word file that already has an SOP record never creates a second SOP:
  - **unchanged** (hash equals `ConvertedHash`): skipped. Its working copy, and its review if it
    has one, are kept;
  - **changed, before go-live** (SOP is Imported, Flagged or Reviewed): **converted again** into
    the same working-copy page as a new page version. The earlier version stays in the page's
    history, so a reviewer's hand fixes can be copied across. `ConvertedHash` is updated, any review
    is cleared, and the SOP goes back to **Flagged** with the reason "The Word original changed;
    converted again". It needs another review;
  - **changed, and its SOP is Official**: never re-converted. The Binder page stays official
    (§6.6); the reason is recorded on the SOP for the exceptions list;
  - its SOP is retired: skipped.
- Each skip, re-conversion and its reason is in the import report.
- The importer is the **migration tool**. It is run before go-live (as often as needed, to pick up
  new and changed Word SOPs) and is not used for SOPs after go-live, except for the single
  re-import below; new SOPs then come from §6.8.
  After go-live an SOP-area import is refused before anything is written, with a message pointing
  to §6.8's Import Word document.
- **Re-importing a named holdback after go-live** (Jennifer, 2026-12-13). Only a named holdback
  that is still unpublished can be re-imported, one at a time, from its own Word file into its
  existing SOP and page. It becomes a new page version (the earlier one stays in history) and
  any review is cleared. Staff keep reading the Word file. Any other file or SOP is refused, and
  the general importer stays closed.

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

Importing one department for review, on DECO-HOST, with the data directory `C:\DecoSOP`. Departments
can be imported and reviewed one after another before go-live; staff see no change. Preview with
`--dry-run` first (it writes nothing and reports how many files the catalog matched), then run it
without:

```powershell
C:\DecoSOP\DecoSOP.exe import-online "<SOP root>\<Department>" --sop-root "<SOP root>" --db C:\DecoSOP\decosop-online.db --catalog-db C:\DecoSOP\decosop.db --dry-run
```

`<SOP root>` is exactly the value of `FolderSync:Sop:Root` in `appsettings.Production.json`, and
`<Department>` the department's folder under it. The CSV report is written beside
`decosop-online.db`.

**Forms are not SOPs.** A Word file that is a form (template, sign-in sheet, consent form) stays a
Word file (D2). The reviewer marks its imported record **Not an SOP** in Review imports
(`MarkNotSop`): the working copy is soft-deleted, and the Word file is left in place and shown as an
ordinary Word file — never published and never on the migration list. (This is deliberately not
Retire: a retired SOP's Word file is hidden.) (Folders that hold only forms can be skipped at import instead; which folders those
are is listed during the rehearsal, §8.3.)

### 6.8 New SOPs after go-live: no file moving

After go-live a staff member creates a new SOP in one of two ways, both in the SOP area of the
Library, both ending as an **Official** Binder page through `CreateBinderSop` (§6.3), reported as
**New in Binder** (§6.5):

1. **New page** — write it in the Binder editor, as today.
2. **Import Word document** — choose a `.docx` (or `.doc`) file from the PC in the browser, and the
   section and title. The app converts it with the same converter and sanitiser the importer uses
   and **shows a preview** of the converted page. The author can then:
   - **Save as SOP page** — creates the Official page from the preview;
   - **Edit before saving** — opens the converted content in the editor; saving creates the page;
   - **Cancel** — nothing is kept.

Rules:

- No watched folder, no import queue, nothing written into the synced folders, and nothing to move
  afterwards.
- The uploaded Word file is used only for the conversion and is **not kept** once the page is saved
  or the import is cancelled (D19). Its SHA-256 and original file name are recorded on the SOP
  record for provenance (`SourceHash`; `SourceRelativePath` holds `upload:<file name>`, with no
  catalog ID), so the report can say where it came from. Permanent retention of uploads is a later
  decision only if Jennifer asks for it.
- Upload size is limited (the existing upload limit), and files that are not Word documents are
  refused with a reason.
- A Word file that staff save into a synced SOP folder after go-live is shown like any other synced
  Word file (§7.2). It is not an SOP and is not imported automatically.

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

### 7.2 What opens where (D20)

**The rule: click to read, Edit to change.**

1. **Clicking an item** — its title or its row, in the middle column, a list, search results or the
   start page — **reads it in the right-hand column**. It never launches a desktop app and never
   starts a download.
2. **Only an explicit Edit** changes anything: **Edit page** opens the Binder editor; **Edit in
   Word / Excel / PowerPoint** opens the native app. Edit buttons appear in the right-hand column
   (the page or the viewer), not on middle-column rows.
3. **Download** is only ever an explicit button in the viewer, never the default action.

| Item | Click shows (right-hand column) | Edit |
|---|---|---|
| Official SOP | The Binder page (HTML) | **Edit page** → Binder editor |
| SOP not yet published (Imported, Flagged, Reviewed; before go-live) | The Word file in the viewer, as a preview | **Edit in Word**, with this note beside it, shown once per pane: "If you change and save the Word file, the Binder copy must be checked against the updated file before it can go live." (§6.6). PR 11 adds the note for Imported and Flagged SOPs; PR 4 extends it to Reviewed |
| Retired SOP (old link or list entry) | "This SOP is retired" notice | None |
| Pre-pilot page (D15) | The page, read-only, labelled "Pre-pilot, not an official SOP" | None |
| Docs page | The Binder page | **Edit page** → Binder editor |
| Word file (form or other document), Excel workbook, PowerPoint | The viewer, with a preview | **Edit in Word / Excel / PowerPoint** |
| PDF, image | The viewer, shown inline | None (as v2.2.3) |
| Other file types | The viewer: file details | **Download** only |

**Previews.** Word, Excel and PowerPoint previews are made **on the DecoLibrary host** by
LibreOffice converting the file to PDF. Staff PCs do not need LibreOffice. **When a preview cannot
be made**, the viewer **says why** in plain words and offers explicit choices; nothing happens until
the person clicks one:

| Reason | Choices |
|---|---|
| LibreOffice missing on the host | **Edit in Word/Excel/PowerPoint** first, **Download** second |
| The file couldn't be converted (damaged, password-protected, not what its name says, or the conversion took too long) | **Edit in Word/Excel/PowerPoint** first, **Download** second |
| The file isn't on the server (moved, renamed, deleted or still syncing) | None: both would fail. The message says to try again later |
| A type the Library never previews | **Download** |

**Where staff open Office files.** Edit in Word/Excel uses the `ms-word:` / `ms-excel:` links built
from the Open-in-Office base setting (§5). From staff PCs that base must be the SharePoint/OneDrive
URL or a UNC path; checking the live value on DECO-HOST is part of the rehearsal (§8.3).

**Tests.** No middle-column row, list entry or search result link is an `ms-word:`, `ms-excel:`,
`ms-powerpoint:` or download link; the viewer of every Word/Excel/PowerPoint file offers Edit; the
no-preview viewer shows the reason and both choices.

### 7.3 Naming

Header and window title read **DecoLibrary**. Navigation shows **SOPs** and **Docs**. Nothing else
is renamed (D9).

### 7.4 Behaviour baseline (what staff had before)

Every PR review compares the change with this baseline. Any difference staff would notice must be
listed in the PR description and approved by Jennifer; a difference that is not listed is a
must-fix.

| Item | v2.2.3, Local mode (installed on DECO-HOST) | Online Binder before PR #7 (`main` at `b7c7f41`) |
|---|---|---|
| Word file | Click → viewer: LibreOffice PDF preview + details; **Open in Word** button in the viewer | Not shown in Online mode; the imported Binder page stood in |
| Excel workbook | Click → viewer (preview); **Open in Excel** in the viewer | — |
| PDF, image | Click → viewer, shown inline | — |
| Binder page | — | Click → the page as HTML; **Edit** → Binder editor |
| No preview possible | Viewer shows details and **Download** | — |
| Office links | Only from inside the viewer | — |
| Layout | Folder tree with files, viewer on the right; Local/Online switch | Tree with the folder's pages under "Contents"; middle column only for a list |
| Favorites | Sidebar Favorites block | Same |

Differences already approved: the three-column layout, removal of the Local/Online switch and of
the sidebar Favorites block, one Upload and one New subfolder per section (PR #8). Known difference
**not yet fixed**: PR #8 put direct Office links on middle-column rows ("Open original", "Open in
Word/Excel"); §7.2 removes them.

Approved for the migration and go-live work (PR #13), Jennifer, 2026-12-13:

1. Review imports: **Accept** becomes **Mark reviewed**, with Flag, Fix and Not an SOP. A review no
   longer makes the SOP official; staff keep reading the Word file until go-live (§6.1).
2. Three new SOP sidebar links, visible to everyone: Exceptions, Changes since switch and Archive.
   The go/no-go screen is linked from Review imports, not from the sidebar (§6.1).
3. **Not an SOP** removes the form's Binder working copy; its Word file reads as an ordinary Word
   file (§6.7).
4. Re-running the importer before go-live converts a changed Word file again and replaces
   corrections made on its working copy; the earlier version stays in the page history (§6.7).
5. After go-live the importer refuses SOP imports and points to New page or Import Word document
   (§6.7, §6.8).

## 8. Release plan

### 8.1 Pull requests (each reviewed and merged separately)

For operation contracts, layer ownership, handoffs and executable acceptance cases, see [Appendix A](#appendix-a-layer-by-layer-use-case-implementation-tables) (implementation tables for items 4–7).

Every review checks the change against this spec, the §8.2 tests and the **§7.4 baseline**.

1. **Sop module — first complete workflow.** *Merged (PR #7).* Sop projects in the ZO shape; SOP
   record, states, accept, flag, retire; every page write routed through a Sop operation (§6.3);
   official versions; Binder-only SOPs; the "official copy" lookup (§6.2, D14); Review imports;
   `SavedBy` with its column upgrade; importer by source (§6.7).
2. **Library layout.** *Merged (PR #8).* Three columns (§7), DecoLibrary header, retired SOPs
   hidden, one Upload and New subfolder per section.
3. **What opens where (§7.2).** Rows read in the right-hand column; Edit buttons only in the page or
   viewer; the no-preview viewer explains why and offers Edit and Download. Removes the row Office
   links PR #8 added. Small; can go before PR 4.
4. **Migration and go-live** (the old "PR 3", rewritten for D16–D18):
   - the **Reviewed** state: `MarkSopReviewed` (single and by section) recording `ReviewedHash` and
     `ReviewedPageVersion`; any save in Review imports returns a Reviewed SOP to Flagged (§6.1);
   - **Not an SOP** for forms (§6.7);
   - importer: re-convert a changed source before go-live as a new page version, keep `SourceHash`,
     update `ConvertedHash`, clear the review (§6.7); refuse SOP-area imports after go-live;
   - **`PublishReviewedSops`**: one transaction, re-checks both fingerprints, official version 1 =
     the reviewed page version; a **go/no-go screen** (read-only query) listing what would be
     published and what would not, and why;
   - **migration list and archive batches**: `PrepareArchiveBatch` (command: rechecks hashes,
     records the batch and its exceptions), a read-only batch screen and CSV, and
     `ConfirmArchiveBatch` (command, after the manual OneDrive move: records `ArchivedPath`,
     `ArchivedAt`, `ArchiveBatch` only after verifying, §8.4);
   - exceptions: **Incorporate** / **Decline** for an Official SOP's changed Word file (§6.6);
   - the "Changes since switching to Binder" report (§6.5);
   - **automatic verified Binder backup**: scheduled SQLite backup of `decosop-online.db` to a
     folder outside the synced folders and outside `C:\DecoSOP-backup-2026-12-03-070034`, checked
     with an integrity check, several kept (retention chosen after checking DECO-HOST's free space);
   - ImageSharp update for the known advisory.
   Keep it simple: Word and the page side by side, no diff viewer, no automatic file mover.
5. **Import Word document (§6.8).** Upload, preview the conversion, save as an Official SOP page;
   the upload is not kept.
6. **Sync script.** Remove the automatic `--resync` fallback from the scheduled rclone task written
   by `installer/Configure-DecoSOP-Sync.ps1` (§8.3), so a failed run stops and reports instead of
   resyncing. Changing the live task on DECO-HOST is a separate approval.
7. **Module moves (can follow go-live).** `Pages`, then `File`, then `Search` into `_Modules`, one
   PR each, no behaviour change.

### 8.2 Tests required before release

- Sop handler unit tests with fakes only (boundary test, §4.4).
- The four §6.3 acceptance tests (51+ saves; simultaneous saves; restore; failed official-version
  write on real SQLite).
- No screen can change or delete an SOP page without going through a Sop operation.
- **Review and publish (D17):**
  - Mark reviewed records the Word hash and the exact page version; staff still open the Word file.
  - A save in Review imports after review returns the SOP to Flagged.
  - A Word change after review blocks publish for that SOP; an unchanged one publishes.
  - Publish makes official version 1 exactly the reviewed page version (same title and HTML), even
    if the importer ran again in between with an unchanged source.
  - Publish re-imports nothing.
  - A failed publish (forced, real SQLite) leaves every SOP unpublished.
  - Section review skips Flagged SOPs and SOPs that fail the hash check.
- **Importer before go-live:** an unchanged source keeps its working copy and review; a changed
  source becomes a new page version (the earlier version still in history), with the review
  cleared and the reason recorded; an Official SOP's changed source is never re-converted; an
  SOP-area import after go-live is refused and writes nothing.
- **Re-importing a holdback after go-live:** a named holdback's changed Word file converts into the
  same SOP and page, clears its review and leaves Word official; it can then be reviewed and
  published on its own. An Official, retired, Not an SOP or unknown file is refused.
- **Not an SOP:** the form's Word file shows and opens as an ordinary Word file, and never appears
  on the migration list.
- Hash check: changed content blocks review, publish and archiving; a modified-time change alone
  does not; missing and unreadable files go to the exceptions list.
- **Archive batches:** a batch contains only published SOPs whose hash matches the
  reviewed (or reconciled) hash;
  forms and other files in the same folder are never in it; Confirm records the archive data only
  for verified files; Incorporate and Decline record the hash looked at.
- Redirect: while an Official SOP's Word file is in the catalog, the file, its search hit and a
  list entry pointing at it all lead to the page.
- **After archiving (documented behaviour, D14):** the sync removes the archived file's Favorite;
  an old To Review entry shows as missing; staff can remove it and add the Binder page, which then
  appears once. A file that stays in place keeps its Favorite.
- **Same path, different file:** after archiving, put an unrelated Word file at the old path. It
  gets a new catalog ID and opens normally. Catalog IDs are not reused.
- **Failed archive check after publish:** edit the Word file after its SOP is Official. The file
  is not moved, it goes on the exceptions list, and opening the Word file still leads to the
  Binder page throughout.
- A Binder-only SOP becomes Official on first save and appears in the report as "New in Binder".
- **Import Word document (§6.8):** the preview matches the saved page; Cancel keeps nothing; the
  uploaded file is not kept on disk; a non-Word file is refused; the result is Official and "New in
  Binder".
- **What opens where (§7.2):** the tests listed there.
- Imported, Flagged and Reviewed working copies open only from Review imports; browsing, search and
  lists open the Word original.
- `SavedBy` column upgrade on a copy of an existing Binder database.
- Importer run against an **existing** Binder database creates the new tables and columns.
- Importer by source (§6.7): two distinct sources with the same title both import; re-running an
  unchanged source creates no duplicate.
- Importing one department (§6.7): a department-folder import stores catalog-matching paths and
  keeps the department folder; importing from the SOP root afterwards creates no duplicates; a
  folder outside `--sop-root` is refused; an SOP import matching no catalog file is refused; an SOP
  import without `--sop-root` is refused even when a file name matches a root file; an SOP import
  of a folder with no Word files is refused and creates no database.
- All existing tests, including the 19 folder-sync regressions, still pass.

### 8.3 Rehearsal, before installing on DECO-HOST

Nothing here reads practice data or file names on office machines: counts and folder names only.
The rclone configuration is never opened.

1. **Rehearse the import** into a fresh database from a copy of the server's current SOP files.
   Check counts, skipped folders, which folders hold only forms (§6.7), and a sample of complex
   SOPs (tables, images, links). *(The 1,038-page Binder on Jennifer's PC is a trial; it is not
   carried over unless decided.)*
2. **Rehearse a second import into that same database** (and into a copy of an older Binder
   database), to prove the importer upgrades an existing database and keeps reviews of unchanged
   sources.
3. **Rehearse go-live** on that copy: review a sample, change one reviewed Word file and one
   reviewed page, run the go/no-go screen and Publish; confirm the two changed SOPs were held back
   and the rest became official with exactly the reviewed content.
4. **Upgrade test** on a copy of the v2.2.3 database: install the release candidate, confirm the
   catalog, favorites and sync still work and the new tables are created.
5. **Staff-PC editing.** Check the live Open-in-Office base on DECO-HOST (today it may still be
   "Local path (same machine only)", which does not work from staff PCs; the value is unverified).
   It must be the SharePoint/OneDrive URL or a UNC path. Then, from an ordinary staff PC: browse,
   search, open a page, edit it; open a test workbook with **Edit in Excel**, save a harmless
   change, and reopen it from a **second** staff PC to confirm the change arrived.
6. **Office preview on DECO-HOST.** Record "Office preview not yet verified on DECO-HOST" until a
   Word and an Excel preview are shown working there. Check whether LibreOffice is installed on
   DECO-HOST (count-only check of the install path). LibreOffice also extracts search text from
   legacy `.doc`, `.xls` and `.ppt` files; its absence is a possible cause of the 10 files that
   could not be read at the 2026-12-03 sync.
7. **rclone checks (D18).** On DECO-HOST, read the **actual** scheduled sync task and the script it
   runs (not `rclone.conf`), and confirm:
   - the script has **no automatic `--resync` fallback**. The script the installer writes today has
     one (`if ($LASTEXITCODE -ne 0) { ... --resync ... }`): a failed run would copy moved files back
     into the synced folders. It must be removed (PR 6) and the live task updated, with Jennifer's
     approval, before anything is moved;
   - the `--max-delete` limit (50 in the installer's flags): files moved out of the synced folders
     count as deletions, so **each archive batch stays below the limit** (at most 40 files);
   - the rclone version, and that two consecutive runs after a test move are quiet (nothing copied
     back, nothing deleted that should stay).
   Rehearse one move of a **test** file to the archive folder and back.
8. **New subfolder reaches OneDrive** (from PR #8): create a test subfolder on DECO-HOST and see it
   in OneDrive. Removing it afterwards is Jennifer's call.
9. **Area root at real size** (from PR #8): selecting the SOPs or Docs root with the real catalog is
   not slow.
10. **Binder backup restore test:** restore the automatic Binder backup and open an edited page
    with its history and official versions.
11. **Rollback rehearsal:** on the copy, restore the pre-publish Binder backup and confirm staff are
    back to reading Word, and move the rehearsal's test file back from the archive using the
    inventory.
12. **Fresh stopped-service backup** of `C:\DecoSOP` data (service name exactly `DecoSOP`), outside
    the synced folders. `C:\DecoSOP-backup-2026-12-03-070034` is kept until the Binder release passes
    acceptance.
13. Release, then install — each with Jennifer's separate approval.

### 8.4 Rollout: review, go-live, archive

**Phase A — Review, department by department (staff see no change)**

1. Install the release (with its own approval). Staff keep reading Word SOPs as now.
2. For each department in turn: import with the §6.7 command, review in Review imports, fix
   conversions, mark forms **Not an SOP**, **Mark reviewed** (by SOP or by section).
3. Re-run the importer whenever Word SOPs change or are added; only changed or new sources are
   converted again and need another review.
4. **Announce the go-live date** to staff once the end of review is in sight, with the maintenance
   window and a **Word SOP freeze** from the go/no-go to the end of the archive (no edits to Word
   SOPs; forms and workbooks are not frozen).

**Phase B — Go/no-go (the day before, and again at the start of the window)**

5. Run the importer once more and open the go/no-go screen: every SOP on the list is Reviewed and
   unchanged since review. Anything not ready is listed with its reason.
6. Jennifer decides: **go**, **hold the switch** (if something important is unresolved), or go
   with named SOPs left out (they stay Word-official and on the exceptions list until reviewed and
   published on their own, §6.1).

**Phase C — Go-live window**

7. Stopped-service backup of `C:\DecoSOP` (service exactly `DecoSOP`) and a verified Binder
   backup (integrity check) **before publishing**. This is the rollback point.
8. **Publish** (`PublishReviewedSops`). Check a sample of pages open as official, by browsing and
   search, from a staff PC.
9. Confirm the rclone checks in §8.3 item 7 still hold on the live task (no `--resync` fallback;
   batch size under `--max-delete`).
10. **Archive in batches.** For each batch (at most 40 files, one department or part of one):
    - `PrepareArchiveBatch` rechecks each file's hash against the reviewed (or reconciled) hash; a file that fails is
      left in place on the exceptions list (§6.6);
    - export the batch's file list; move exactly those files with OneDrive web "Move to" into the
      archive folder, same department structure. Forms and other files beside them stay put;
    - wait for the next sync and confirm: each file is in the archive, gone from the synced folder,
      and the sync is quiet (nothing copied back);
    - `ConfirmArchiveBatch` verifies **by hash only**: an entry is confirmed only when the original
      is demonstrably absent and the archive copy's hash matches the reviewed (or reconciled) hash.
      There is no manual override; the chosen profile is recorded for attribution, never as proof.
      It then records `ArchivedPath`, `ArchivedAt` and `ArchiveBatch`, and adds the entry to the
      **archive inventory** (SOP, original path, hash, archive path, batch, confirmed by and when).
      The inventory CSV is saved outside the synced folders, beside the Binder backups;
    - **uncertain file access** (a folder unreadable, an access error) is not a failure of the move:
      the entry stays pending and the **same batch is retried**. A **reconciled Word change**
      (Incorporate or Decline, §6.6) **supersedes** the stale entry; the SOP joins a later batch. In
      both cases staff keep reading the official Binder page.
    Stop at the first batch that does not verify; nothing further moves until it is understood.
11. End of window: lift the Word SOP freeze. Staff now read and edit SOPs in the Binder (D5).

**Rollback**

- **Before any batch has moved:** restore the pre-publish Binder backup; staff read Word again.
  Word files were never touched.
- **After some batches have moved:** move those files back from the archive using the inventory,
  wait for a quiet sync, then restore the pre-publish Binder backup.
- **After staff have edited published pages:** restoring the backup loses those edits; use the
  "Changes since switching to Binder" report and D4 instead. Jennifer decides on any rollback.

**Phase D — Archive complete**

12. Checks 5–7 in §1 pass: recover one archived original from the archive (this also proves the
    archive is covered by the server backups); open published pages through the Library, by
    browsing and search; restore a Binder backup and find the official history.
13. Work through the exceptions list (Incorporate / Decline, §6.6), archiving resolved files in a
    later batch.

## 9. Out of scope (planned or possible later)

| Item | Note |
|---|---|
| **Employee review / acknowledgment** | Planned SOP feature. Assignments point to an **official version**, which §6.3 already keeps. Needs real sign-in first, and likely draft-and-publish (Option B). |
| Sign-in / verified identity | Required before acknowledgments mean anything. |
| Docs business module | Only when a real document rule appears (issuing forms, replacing manuals, retention). |
| Keeping uploaded Word files (§6.8) | Not kept; only if Jennifer asks later. |
| Automatic file mover | Archive moves stay manual, by verified batch (§8.4). |
| Diff viewer | Word and page side by side instead (§6.6). |
| Dapper, SQL Server | Separate decisions; only `*.Infrastructure` changes. |
| PDF→HTML, Word exporter | Not planned (D2, D4). |
| Renaming service, repo, installer, paths | Not in the pilot (D9). |
| Copy-link subheader, Rename button, broken-link report | Optional extras. |

## 10. Open decisions for Jennifer

**Settled:** branch flow (D13) and Docs pages (D11), 2026-12-03; one go-live date, review separate
from live, archive in verified batches, future SOPs without file moving, what opens where
(D16–D20), 2026-12-07; archive confirmation by hash only, no manual override, retry the same batch
on uncertain access and supersede on a reconciled Word change (§8.4), 2026-12-08; anyone may press
Publish, with no profile check (§6.1), 2026-12-13.

**Before review starts**

1. **Reviewer** — the named person (or people) who owns Review imports and the exceptions list.
2. **Department order** for review (all departments go live together).

**Before go-live**

3. **Go-live date and maintenance window**, and when it is announced to staff.
4. **Archive folder** — exact OneDrive location (outside the synced SOP folder).
5. **How DECO-HOST reads the archive folder.** Confirm archive verifies by hash only (settled), so
   the `DecoSOP` service account must be able to read the archive copy. How it gets there (for
   example a read-only sync, an rclone change needing its own approval) is still open, and the same
   answer decides how an archived original is recovered (§8.4 step 12). Rehearse one sample under
   the service account with the chosen archive folder before any live move.

6. **Publishing everything at once, without checking each SOP first.** Jennifer is leaning towards
   this for the first go-live (2026-12-14), because reviewing every SOP would take a long time. Not
   decided. Until it is, §6.1 and §8.4 stand as written.
7. **A "Not yet checked" label,** only if item 6 goes ahead: should a page published without a check
   say so until someone checks it? Without a label, every SOP is recorded as Reviewed although
   nobody checked it. A label needs a small code change. Open; Jennifer is unsure (2026-12-14).

**Separate**

8. **GitHub runner on DECO-HOST** (`actions.runner.Susguine-decosop.DECO-HOST`) — stopped since
   2026-12-03, unused by releases; leave stopped or remove.

## Appendix A. Layer-by-layer use-case implementation tables

This is the implementation appendix for §8.1 items 4–7, based on DecoSOP development at `bdf67a1`. Sections 6–10 and D1–D20 govern behavior. Items 1–3 are the merged baseline. The tables specify planned changes, not approval to release, install, publish, or move files. New contract and storage names are proposed unless identified as existing.

Reference format: [ZO Files owning plan](https://github.com/zo-organized/ZO/blob/f0dd9f5/docs/modules/files/files-plan.md), [pattern catalog](https://github.com/zo-organized/ZO/blob/4e95122/docs/guides/create-use-case.md#pattern-catalog), and [cross-module handoff questions](https://github.com/zo-organized/ZO/blob/4e95122/docs/guides/create-use-case.md#plan-a-cross-module-handoff). **Reuse** retains an existing part, **Change** extends it, **Add** introduces it, and **None** means the operation has no such part. A marker describes the work at that layer. Test entries are proposed acceptance cases, not passing results.

### Shared contracts and ownership

- **Entry and access.** DecoSOP is server-side Blazor. An in-process contract below means no new REST API, no MediatR and no client-supplied grant. The host supplies the chosen profile and time. Review imports is a workflow boundary, not authentication. Each write resolves area, source identity, state, phase and expected evidence on the server. Do not import ZO tenant rules or present a profile selection as proof of identity.
- **References and payloads.** Host components/CLI/scheduler call Application commands or queries. Sop.Application depends inward on Sop.Domain and its own ports. Host adapters translate IDs, bounded content and projected facts for Pages/File; Sop.Infrastructure implements SQLite writes. Library consumes projected SOP standings through its adapter. No new reverse project reference, direct UI SQL or foreign module entity is needed.
- **Persistence.** Reuse SopRecords, SopOfficialVersions and the Pages/PageVersions store in decosop-online.db via one shared SQLite transaction; the file catalog in decosop.db is read through its port. Proposed durable additions include migration closure and membership, review/reconciliation evidence and archive batch/inventory rows. Apply schema changes in app and CLI, preserve immutable history, and upgrade a populated older database twice. SourceHash identifies the initial import, ConvertedHash the exact converted bytes, and review evidence the specific checked source/page pair. Keep historical evidence when superseded.
- **Existing Recheck handler.** `RecheckWordSource` (already in Sop.Application, used by the importer) stays. Reuse it where its behaviour fits; item 4 adds no separate reviewer Recheck action and no stored recheck results.
- **Concurrency and outside effects.** No database lock can freeze OneDrive. Respect the §8.4 operational edit freeze, hash the exact bytes under review, and compare stored state/version again in the write scope. On unexpected changes refuse and refresh; never silently reduce the approved manifest. Use stable request identities for batch operations. Do not send success notifications before commit. Do not repeat a manual move to recover from a database error.
- **Tests.** Unit-test handlers with fakes, test transactions, indexes and races on real SQLite, and exercise navigation and editor behavior from the UI. The refusal cases below vary the state, identity or evidence while keeping the allowed control otherwise the same. Run the existing CI test project plus installer/publish smoke checks. No production datasets are required for these tests.

### Proposed persistence changes (item 4)

All in `decosop-online.db`, added by the same idempotent upgrade in the app and the CLI. The names are proposed; the PR states the final ones.

- **SOP record fields** (named in §6): `ConvertedHash`, `ReviewedHash`, `ReviewedPageVersion`, `ReviewedAt`, `ReviewedBy`, `ArchivedPath`, `ArchivedAt`, `ArchiveBatch`; the Not an SOP outcome; Incorporate/Decline evidence (Word hash looked at, profile, reason, time).
- **Migration marker:** whether the migration is open or closed (go-live), when and by whom.
- **Go-live membership:** which SOPs were published at go-live and which were named holdbacks.
- **Archive batches and entries,** and the **archive inventory** (§8.4).
- **Request keys** for retry-safe publish and batch commands.
- **Index:** a unique source path for watched Word imports (upload provenance excluded).

### 4.00 · Preview the migration import

| Layer | Implementation and handoff |
|---|---|
| Query or Command | **Reuse** Query behaviour of the department importer dry run (§6.7). |
| View / ViewModel | **None** CLI only. |
| API, CLI or host contract | **Reuse** import-online with department path, --sop-root, --catalog-db, --db and --dry-run. Return intended scope and catalog match counts. |
| Application service and access order | **Change** Validate scope and phase, enumerate allowed candidates, resolve catalog matches, report skipped paths and unmatched files. Do not invoke registration, conversion writes or schema upgrades in dry-run mode. |
| Domain rule or aggregate | **Reuse** File inclusion and source identity rules read projected facts; aggregate: none. |
| Infrastructure port, adapter and tables | **Reuse** CLI enumeration and read-only catalog/record lookup. A fresh target can be treated as empty without creating it. |
| Tests | **Add** One selected department only; duplicate titles remain distinct paths; excluded archives omitted; dry run leaves input and output databases unchanged and does not create a new target. |

### 4.01 · Import or refresh a migration Word source

| Layer | Implementation and handoff |
|---|---|
| Query or Command | **Change** Command · ImportWordSop |
| View / ViewModel | **None** No screen. Reuse the department CLI and its per-file report. |
| API, CLI or host contract | **Change** import-online with the existing SOP root and catalog options. Input is one department or source beneath the configured root. Return imported, unchanged, refreshed, excluded, exception or refused per source. |
| Application service and access order | **Change** Validate root, migration phase and catalog scope; snapshot source bytes once for hashing and conversion; under the write scope recheck phase, normalized source identity and expected page version. Never overwrite a newer working edit silently. |
| Domain rule or aggregate | **Change** SopRecord retains original SourceHash. Same ConvertedHash preserves hand fixes and review. Changed unpublished source versions the same page, updates ConvertedHash, invalidates review and flags it. Official sources never overwrite HTML; forms stay excluded. |
| Infrastructure port, adapter and tables | **Change** CLI converter and sanitiser → ImportWordSop → source catalog and page store. Use a unique non-null source-path index filtered to watched Word imports (including excluded forms; exclude upload provenance), existing NOCASE convention and one transaction for Pages, PageVersions and SopRecords. Preflight duplicates on old databases; report them without choosing a winner. App and CLI use the same idempotent upgrade. |
| Tests | **Add** Two same-titled files with different paths both import; racing retries create one record and page; unchanged retry preserves edited HTML; changed source retains earlier version; duplicate upgrade stops without loss; fail after page creation leaves no orphan. |

### 4.02 · Open Review imports and its working copy

| Layer | Implementation and handoff |
|---|---|
| Query or Command | **Change** Query · GetReviewImports / working-copy detail |
| View / ViewModel | **Change** Review imports VM shows source, converted page, status, review evidence and reason. Keep Word and HTML available side by side. |
| API, CLI or host contract | **Change** In-process list/detail contracts keyed by section or SopId. No new HTTP endpoint. |
| Application service and access order | **Change** Resolve selected SOP area and current record; load projected source/page facts; return eligible actions for migration or held-back items. A selected profile identifies a reviewer by convention only. |
| Domain rule or aggregate | **Reuse** Shared state predicates read projected facts; aggregate: none. Reviewing a screen never marks a page reviewed. |
| Infrastructure port, adapter and tables | **Change** ISopReader projections; batch page and catalog lookups through host adapters. Read SopRecords and Pages; no exception writes. |
| Tests | **Add** Imported, Flagged and Reviewed show here; ordinary routes never open their working copy. Opening the screen twice changes neither review evidence nor versions. |

### 4.03 · Save a reviewer's working-page correction

| Layer | Implementation and handoff |
|---|---|
| Query or Command | **Change** Command · SaveSopPage |
| View / ViewModel | **Change** Existing page editor VM carries the opened page version and refreshes the review badge after save. |
| API, CLI or host contract | **Reuse** Existing LibraryPageWriter in-process save contract with expected version and content. |
| Application service and access order | **Change** Resolve stored SOP identity and review route, validate editable state and expected version, sanitize and save via page port; invalidate Reviewed evidence in the same write scope. Notify only after commit. |
| Domain rule or aggregate | **Change** Editing a Reviewed copy returns it to Flagged. Staff still read Word. Official edits continue to produce permanent history; retired and pre-pilot edits remain refused. |
| Infrastructure port, adapter and tables | **Reuse** ISopUnitOfWork and ISopPageStore span Pages, PageVersions and SopRecords; reuse existing official-save path for live pages. |
| Tests | **Add** Reviewed edit clears effective approval and preserves version history; stale editor cannot clear a newer review; forced failure preserves previous HTML and review state. |

### 4.04 · Mark one SOP reviewed

| Layer | Implementation and handoff |
|---|---|
| Query or Command | **Change** Command · MarkSopReviewed replaces pre-live Accept |
| View / ViewModel | **Change** Review imports VM submits the displayed page version and Word revision reviewed. |
| API, CLI or host contract | **Add** In-process (SopId, expectedPageVersion, expectedWordHash) → reviewed, stale, missing or source exception. |
| Application service and access order | **Change** Validate review workflow and migration eligibility. Hash source outside write lock; reload record and page under write scope and compare the hash, ConvertedHash and page version. Persist review or source problem. |
| Domain rule or aggregate | **Change** SopRecord sets ReviewedHash, ReviewedPageVersion, ReviewedAt and ReviewedBy. No official version is created; repeated matching review is idempotent. |
| Infrastructure port, adapter and tables | **Change** Source hash adapter plus Sop write scope; read Pages; write SopRecords only. Never rewrite Word or page HTML. |
| Tests | **Add** Matching evidence succeeds; change just Word or just HTML and review fails; same request twice creates no official version; staff still get Word. |

### 4.05 · Mark reviewed by section

| Layer | Implementation and handoff |
|---|---|
| Query or Command | **Change** Command · MarkSopsReviewedInSection |
| View / ViewModel | **Change** Section review VM displays precise full section and eligible/flagged counts plus per-item outcomes. |
| API, CLI or host contract | **Add** In-process (section identity, reviewed item/version manifest) → per-SOP results. |
| Application service and access order | **Change** Resolve the intended area and section membership server-side. Reuse single-review rule per eligible item. Document per-item commits and returned skips; do not bulk-overwrite individual decisions. |
| Domain rule or aggregate | **Reuse** Single-record review invariant. Skip Flagged SOPs and SOPs that fail the hash check; they are reviewed one by one (§6.1, §8.2). |
| Infrastructure port, adapter and tables | **Reuse** Reader, source catalog and single-review write scope. No cross-section transaction or direct UI SQL. |
| Tests | **Add** Identically named sections remain separate; changed source, stale page and flagged item are excluded; successful siblings stay reviewed; retry is safe. |

### 4.06 · Classify a form as Not an SOP

| Layer | Implementation and handoff |
|---|---|
| Query or Command | **Add** Command · MarkNotSop |
| View / ViewModel | **Add** Review imports action with confirmation naming the original file. |
| API, CLI or host contract | **Add** In-process (SopId, expected working version) → excluded or refusal. |
| Application service and access order | **Add** Resolve the SOP and source; verify unpublished migration state and expected version. Retain source identity, hide working copy, record classification atomically. |
| Domain rule or aggregate | **Change** SopRecord owns exclusion. File remains an ordinary editable Word file. A rerun never resurrects the import or puts the form in the archive. |
| Infrastructure port, adapter and tables | **Change** SopRecords plus Pages soft deletion via shared write scope. File catalog is read-only. |
| Tests | **Add** Form remains in browse/search and out of review, publication and archive; refusal for Official; failure after soft delete rolls back both changes. |


### 4.07 · Read the official item during migration

| Layer | Implementation and handoff |
|---|---|
| Query or Command | **Change** Query · Library destinations and section contents |
| View / ViewModel | **Change** Reuse three columns and reading pane; extend the re-review note to Reviewed Word originals. |
| API, CLI or host contract | **Reuse** Existing Library in-process section/destination queries and existing page/file URLs, including old bookmarks. |
| Application service and access order | **Change** Project current standing through the Sop reader before composing rows. Apply the same rule in tree, search, lists, and direct links; explicit Review imports remains separate. |
| Domain rule or aggregate | **Change** LibraryItemRules reads projected state. Reviewed still opens Word; Official opens HTML once; Not an SOP opens its file; Retired is hidden. Aggregate: none. |
| Infrastructure port, adapter and tables | **Change** Batch SOP standings projection. Reuse existing Pages/File adapters; no query writes or per-row hash checks. |
| Tests | **Add** Same SOP before review, after review and after publish opens Word, Word, HTML respectively from all entry points. Existing read-first, pre-pilot and retirement tests stay green. |

### 4.08 · Read go/no-go readiness

| Layer | Implementation and handoff |
|---|---|
| Query or Command | **Add** Query · GetMigrationReadiness |
| View / ViewModel | **Add** Go/no-go VM displays candidates, evidence, exclusions, reasons and named holdbacks. Reached from a link on Review imports, not from the sidebar. |
| API, CLI or host contract | **Add** In-process migration summary → versioned manifest and per-item projected findings. |
| Application service and access order | **Add** Read migration phase and candidates, compare current source evidence and reviewed page versions, classify discrepancies. A preview of readiness cannot authorize a later publish. |
| Domain rule or aggregate | **Reuse** Shared eligibility rules on projected facts; aggregate: none. Forms are excluded and missing files are visible blockers. |
| Infrastructure port, adapter and tables | **Add** Sop read projection and source-check adapter; bounded/cancellable reads; capture observation time. No writes to exceptions or migration marker. |
| Tests | **Add** Edited Word, edited HTML, form, missing file, eligible and retired controls produce expected categories; repeated query leaves all tables unchanged. |

### 4.09 · Publish the migration at go-live

| Layer | Implementation and handoff |
|---|---|
| Query or Command | **Add** Command · PublishReviewedSops |
| View / ViewModel | **Add** Confirmation VM shows exact publication and holdback lists and requires explicit go/no-go decision. |
| API, CLI or host contract | **Add** In-process (manifest identity, expected reviewed revisions, acknowledged holdback IDs, operation ID) → committed publication or changed readiness. |
| Application service and access order | **Add** Check designated workflow, open migration, observed source hashes during the Word edit freeze; then in one write scope recheck phase, membership, review evidence and page versions. If new mismatches were not approved as holdbacks, return revised readiness without publishing. |
| Domain rule or aggregate | **Change** Publish exact reviewed title/HTML as official version 1; preserve review and publish attribution separately. Close migration once. No reconversion. Named holdbacks remain Word-official. |
| Infrastructure port, adapter and tables | **Add** Durable migration marker and publication membership; reuse SopRecords, SopOfficialVersions and Pages via shared connection. Source filesystem cannot participate in SQLite transaction; freeze and rechecks per §8.4. Notify after commit. |
| Tests | **Add** Force failure after first snapshot: no official transitions or closed marker. Lost response/retry and concurrent publish yield one result; altered HTML or hash blocks unexpected partial switch. |

### 4.10 · Publish a named held-back SOP later

| Layer | Implementation and handoff |
|---|---|
| Query or Command | **Add** Command · PublishHeldBackSop; a separate Command re-imports one named holdback's changed Word file (§6.7) |
| View / ViewModel | **Add** Exceptions VM offers only the named item's re-import, review and publish actions. |
| API, CLI or host contract | **Add** In-process (held-back SopId, expected reviewed evidence) → official or refusal. |
| Application service and access order | **Add** Require closed migration, recorded holdback membership, individual review and fresh matching evidence. Reuse publication primitive without reopening global migration. |
| Domain rule or aggregate | **Reuse** Single-SOP review and exact snapshot invariants. A form or unrelated new file cannot enter this path. |
| Infrastructure port, adapter and tables | **Change** Existing review evidence, membership and Sop official-version writes in one write scope. |
| Tests | **Add** Held-back source remains Word until single publish; wrong ID, stale hash or page refused; retry adds no second version. A changed holdback re-imports into the same SOP and page, needs a new review and stays Word-official; any other SOP is refused. |

### 4.11 · Read exceptions

| Layer | Implementation and handoff |
|---|---|
| Query or Command | **Add** Query · GetSopExceptions |
| View / ViewModel | **Add** Exceptions VM groups pre-live review problems and post-publish archive problems; show which copy is official. |
| API, CLI or host contract | **Add** In-process filters and pagination → rows with reason, source, last check, status and available action. |
| Application service and access order | **Add** Read by SOP area, phase and state; apply action rules to projected facts. Never clear or refresh exceptions just by listing them. |
| Domain rule or aggregate | **Reuse** Sop state plus source-problem facts; aggregate: none. |
| Infrastructure port, adapter and tables | **Add** ISopReader exception projection over SopRecords, publication holdbacks and archive evidence; file labels through catalog port. |
| Tests | **Add** Unknown source, holdback and changed Official source appear distinctly; reading twice neither changes history nor reroutes Official to Word. |

### 4.12 · Incorporate a post-publication Word change

| Layer | Implementation and handoff |
|---|---|
| Query or Command | **Add** Command · IncorporateSourceChange |
| View / ViewModel | **Add** Exceptions VM shows the Word revision and official page side by side and submits the reviewer's edited HTML. |
| API, CLI or host contract | **Add** In-process (SopId, observed Word hash, expected official page version, edited content, operation ID). |
| Application service and access order | **Add** Require unresolved Official source exception; rehash and verify observed bytes, validate page concurrency. In one write scope save the sanitized edit, its official version and the resolution, and supersede any pending archive entry whose expected hash is no longer current. Reject stale source/page evidence. Notify after commit. |
| Domain rule or aggregate | **Change** Record a real official edit and the exact reviewed Word hash, chosen profile and outcome. Keep import provenance and original go-live review. A pending archive entry with an obsolete expected hash becomes Superseded; its evidence is kept. |
| Infrastructure port, adapter and tables | **Add** Resolution evidence owned by Sop; reuse page/version transaction and immutable SopOfficialVersions. Locate pending archive membership inside the same SQLite write scope. No write to Word. |
| Tests | **Add** New official version matches reviewer edit; archive check now matches reconciled bytes; a pending entry prepared before the change is superseded and a replacement can be prepared; later Word edit blocks again. Forced failure after the page write rolls back page, resolution and supersession together. |

### 4.13 · Decline a post-publication Word change

| Layer | Implementation and handoff |
|---|---|
| Query or Command | **Add** Command · DeclineSourceChange |
| View / ViewModel | **Add** Require a reason in the exceptions VM; display which revision was declined. |
| API, CLI or host contract | **Add** In-process (SopId, observed Word hash, expected page revision, reason, operation ID). |
| Application service and access order | **Add** Resolve Official exception, require reason, compare current source and page evidence. In one write scope commit the decision and reconciled hash, clear the resolved exception and supersede the obsolete pending archive entry. |
| Domain rule or aggregate | **Change** Record reviewed hash, profile, reason and time. Declining records the reason without creating a page version: HTML and official-version count unchanged. A pending archive entry with an obsolete expected hash becomes Superseded. |
| Infrastructure port, adapter and tables | **Add** Sop resolution evidence and pending-entry supersession in the same transaction as the exception update (same lookup as 4.12); no page write. |
| Tests | **Add** Empty reason and stale source refused; successful retry records one decision; a pending entry is superseded and a replacement can be prepared, with page and version count unchanged; injected persistence failure leaves the previous state; changed source after decline is caught at next prepare. |

### 4.14 · Read changes since switching; export Excel

| Layer | Implementation and handoff |
|---|---|
| Query or Command | **Add** Query · GetChangesSinceSwitch |
| View / ViewModel | **Add** Report VM with filters and export of the same selection. |
| API, CLI or host contract | **Add** In-process filter/sort → report DTOs; Excel download uses the same projection, stable order and literal cell values, written with the NPOI package already referenced (no new package). |
| Application service and access order | **Add** Scope to SOPs, join current/retired facts and official history; classify edited, new and retired including Binder-only version 1. Preserve unknown historical authors. |
| Domain rule or aggregate | **Reuse** Origin, retirement and official version facts; aggregate: none. |
| Infrastructure port, adapter and tables | **Add** Project SopRecords, SopOfficialVersions and archive inventory; read section metadata via Pages adapter, format XLSX in host/infrastructure. |
| Tests | **Add** Screen/export parity, edited/restored item, retired item, Binder-only v1, unknown author and formula-like title; no writes. |


### 4.15 · Prepare an archive batch

| Layer | Implementation and handoff |
|---|---|
| Query or Command | **Add** Command · PrepareArchiveBatch |
| View / ViewModel | **Add** Archive VM selects department and lists eligible, skipped and failed checks. |
| API, CLI or host contract | **Add** In-process (department identity, candidate IDs, request key) → durable batch ID, manifest and exceptions. |
| Application service and access order | **Add** Require published migration items, configured archive policy, eligible status and unarchived membership; hash again. Persist a bounded batch and exceptions in SQLite. No remote move. |
| Domain rule or aggregate | **Change** Batch contains at most 40 verified Word SOP originals; exclude forms, holdbacks, SOPs already in an active (pending) batch, archived SOPs and changed files. At most one pending entry per SOP; superseded entries are kept as history and do not block a replacement. SOP remains Binder-official if preparation fails. |
| Infrastructure port, adapter and tables | **Add** Batch and entry store, normalized relative paths and expected reviewed/reconciled hash. Check active (pending) membership, not all history; enforce one pending entry per SOP with a filtered unique index, plus the idempotency key. Upgrade preflights older rows and reports ambiguous duplicates without deleting evidence. Read File through its port. |
| Tests | **Add** 41 candidates produce at most 40 entries; same request reuses batch; stale bytes excluded and reported; a superseded entry permits one replacement, an archived SOP stays excluded, and two racing preparations cannot create two pending entries; upgrade runs on populated and fresh databases, twice; no filesystem mutations or partial batch after injected failure. |

### 4.16 · Read batch manifest, CSV and archive inventory

| Layer | Implementation and handoff |
|---|---|
| Query or Command | **Add** Query · GetArchiveBatch / inventory projection |
| View / ViewModel | **Add** Archive VM shows Pending, Superseded and Verified rows distinctly, with evidence; a superseded row stays visible with its reason but cannot be selected for confirmation. CSV exports only selected manifest; the move list excludes superseded rows. |
| API, CLI or host contract | **Add** In-process batch ID or inventory filter → manifest/inventory DTOs and safe CSV download. |
| Application service and access order | **Add** Validate selected batch, return stored paths, expected hash, entry status, outcome, confirming profile and time. Count only Verified entries as archived. Reading changes nothing: no filesystem scan, hashing, reconciliation, move, confirmation or database write. |
| Domain rule or aggregate | **Reuse** Batch/evidence projections; aggregate: none. |
| Infrastructure port, adapter and tables | **Add** Read-only projection over batch entries and archive inventory; CSV uses literal, escaped fields and same row order. |
| Tests | **Add** Export exactly prepared membership, never neighboring forms; partial confirmations reflected; a superseded entry and its verified replacement both appear in history while the inventory counts one; opening and exporting twice changes no state. |

### 4.17 · Confirm an archive batch after the manual move

| Layer | Implementation and handoff |
|---|---|
| Query or Command | **Add** Command · ConfirmArchiveBatch. Hash-only confirmation; no manual override. |
| View / ViewModel | **Add** Verification VM shows the outcome per item: original still present, source unreadable, destination missing or unreadable, hash mismatch, superseded, verified. Offer retry of the same batch for uncertain access. Show pending or failed rows on partial batches. |
| API, CLI or host contract | **Add** In-process (batch ID, item IDs, expected archive destination) → verified and outstanding items. A supplied path or chosen profile is not proof of a move. A retry is recognised by its entry and destination. |
| Application service and access order | **Add** Require pending membership; validate archive root and relative destination. Outside the SQLite lock, establish that the original is demonstrably absent (walk from the configured root; access denied, an unreadable folder or failed I/O counts as unreadable, never as absent) and hash the expected archive copy. Inside the write scope reload the active entry and SOP and require Official, unarchived, no unresolved change and a hash matching the reviewed or reconciled hash. Uncertain access leaves the entry pending for retry. Reject stale confirmations after supersession. |
| Domain rule or aggregate | **Change** Only Pending can become Verified; Superseded cannot; Verified is terminal. Set ArchivedAt (with ArchivedPath and ArchiveBatch) only when the original is demonstrably absent and the archive copy matches. Keep official page unchanged. Profile is attribution only. A repeat for the same entry and destination returns the prior outcome; a contradictory destination is refused. |
| Infrastructure port, adapter and tables | **Change** Keep the source-presence port and fix its adapter so a false exists check alone is never proof of absence. Read-only hashing under the archive root; no mutating filesystem calls. Commit the entry and the SOP's ArchivedPath, ArchivedAt and ArchiveBatch atomically. OneDrive web move is an operator action outside the transaction. |
| Tests | **Add** Real adapter: readable root with an inaccessible intermediate folder plus a matching archive copy stays pending with no ArchivedAt; positive control (source absent, copy matches) confirms once. Source still present, unreadable archive, wrong bytes, unexpected path and superseded entry never mark the item archived. Retry after DB failure records the verified move exactly once; confirmation racing supersession cannot verify a stale entry. |

### 4.18 · Create and verify a scheduled Binder backup

| Layer | Implementation and handoff |
|---|---|
| Query or Command | **Add** Command · RunVerifiedBinderBackup |
| View / ViewModel | **None** Scheduled host operation; expose outcome in operational logs without document contents. |
| API, CLI or host contract | **Add** Internal scheduled invocation with configured destination, retention and clock; no public API or staff-file action. |
| Application service and access order | **Add** Validate backup destination, available space and single active run; copy online SQLite database to staging, verify on isolated copy, finalize then prune only older verified backups. Report failure. |
| Domain rule or aggregate | **None** Operational capability; no SOP aggregate. Success requires a recoverable Binder snapshot. |
| Infrastructure port, adapter and tables | **Add** SQLite online backup adapter for decosop-online.db; integrity check plus page/history probes, safe cleanup of own staging file only; preserve last known good. Exclude watched roots and existing office backup folder per §8.1. |
| Tests | **Add** Live WAL data survives; overlap, full disk, corrupt copy and failed verification preserve last good backup. Restore isolated instance and open an edited SOP and retained history. |

### 5.01 · Convert an uploaded Word document for preview

| Layer | Implementation and handoff |
|---|---|
| Query or Command | **Add** Command · PreviewWordUpload (temporary conversion only) |
| View / ViewModel | **Add** SOP import form and VM choose section, title and .doc/.docx, then show sanitized conversion. |
| API, CLI or host contract | **Add** Browser upload → bounded server stream → temporary preview handle, fingerprint and warnings. No watched-root CLI import. |
| Application service and access order | **Add** Check go-live and SOP area first, validate bounded input and converter support, hash the bytes actually converted, sanitize output before display. Associate the handle with this editing session. |
| Domain rule or aggregate | **None** No official aggregate yet. Previewing an upload never publishes or creates a catalog file. |
| Infrastructure port, adapter and tables | **Reuse** Host Word converter and sanitizer; add short-lived staging and expiry/cleanup on cancellation or failure. No permanent Word bytes or synced-folder write. |
| Tests | **Add** Valid conversion previews recognizable text/table; malformed or oversized input fails cleanly; cancelling or closing leaves no official page and temporary bytes expire. |

### 5.02 · Save a previewed or edited upload as an official SOP

| Layer | Implementation and handoff |
|---|---|
| Query or Command | **Change** Command · CreateBinderSop with upload provenance |
| View / ViewModel | **Change** Preview/editor VM submits the exact displayed or explicitly edited title/HTML to chosen section. |
| API, CLI or host contract | **Change** In-process create request carries session-bound preview handle, target section and retry key. Return page ID and official version. |
| Application service and access order | **Change** Resolve preview and valid SOP section/phase; sanitize edited content, validate title, create via existing official write path. Consume temporary handle after commit; retries return original result. |
| Domain rule or aggregate | **Reuse** Binder-only creation is official from first save and appears as New in Binder. Store SourceHash and upload:<file name> in SourceRelativePath with no catalog ID, per §6.8. Exclude these rows from watched-source uniqueness and migration lookup: two authors can upload different documents with the same filename. |
| Infrastructure port, adapter and tables | **Change** Shared Sop/Pages write transaction for page, record, provenance and official version 1. No File row or archive move. |
| Tests | **Add** Preview→save and preview→edit→save preserve intended content; wrong-session and expired handles refused; double click and simulated failure cannot leave duplicate/orphan SOPs. |

### 6.01 · Run scheduled file sync without automatic resync

| Layer | Implementation and handoff |
|---|---|
| Query or Command | **Change** Command · generated scheduled rclone invocation |
| View / ViewModel | **None** Operator reads task log; no Library view. |
| API, CLI or host contract | **Change** Existing Configure-DecoSOP-Sync.ps1 generated task: keep configured roots and normal bisync; return nonzero and report failures. Never retry with --resync automatically. |
| Application service and access order | **None** No Application service or SOP access model. Installer owns generated script; deploying it to the running task is a separate approved operator action. |
| Domain rule or aggregate | **None** Operational command. Does not decide SOP classification, publishing or archive membership. |
| Infrastructure port, adapter and tables | **Change** Script generator and logging. Reuse OneDrive/rclone integration, preserve deletion protections. No database writes by this operation. |
| Tests | **Add** Stub executable fails: logs nonzero and exactly one normal invocation, no resync. Success control and existing-task rehearsal with safe sample data. Verify actual task before archive. |

### Delivery work without a product use case

- **Item 4 · ImageSharp advisory.** Dependency remediation has no View, command, domain aggregate or table. First trace which package brings ImageSharp in and which version the published app actually contains. The goal is that the affected version is no longer in the published output; choose the remedy (a newer NPOI or another fix) from that evidence. Test real image previews and Word imports with images, and record the before and after versions in the PR.
- **Item 4 · Recovery rehearsal.** Restore a verified Binder backup to a separate instance and open an edited page, its initial official snapshot and its history. Separately recover an archived Word original using the chosen archive backup. A OneDrive copy alone is not evidence of server backup coverage.
- **Item 7 · Module moves.** No new use cases. Move Pages, File and Search separately behind the existing ports. Preserve contracts, routes, IDs, schemas and no-carry-over behavior. Re-run module dependency tests, the §7.4 behavior baseline, installer/upgrade smoke tests and CI for each move.
- **Decisions before the live run.** Record the named reviewer, final go/no-go decision and any named holdbacks, archive root, how the service account reads it (verification itself is hash-only, §8.4) and backup coverage. The 40-item cap is a plan limit, not proof of rclone safety; confirm the deployed task, deletion threshold semantics and actual planned delta. No live task update or archive move belongs inside a handler.
