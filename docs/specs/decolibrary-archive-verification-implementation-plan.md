# DecoLibrary archive verification and stale batches
Implementation design for [documentation PR #12](https://github.com/zo-organized/decosop/pull/12) and [code PR #13](https://github.com/zo-organized/decosop/pull/13). Companion to the [pilot spec](decolibrary-pilot-spec.md), §§8.4 and 10 and Appendix A. Table numbers below were checked against docs revision `001f8e4`; the code baseline is `5407227`. This file describes proposed work. It does not authorize a merge or a live archive move.

## Staff-visible outcomes

| Situation | What staff read | What the archive workflow does |
|---|---|---|
| A synced or archive folder is unreadable | Official Binder page | Keep the same entry pending. Show the reason, allow retry, and leave ArchivedAt unset. |
| The original is still present, or the destination bytes do not match | Official Binder page | Refuse confirmation. Do not record a successful move. |
| The Word file changed and the reviewer reconciles a new hash | Official Binder page | Incorporate the change or decline it with a reason. Supersede a pending entry keyed to the old hash. A new batch can claim the SOP. |
| Source absence is established and the expected destination has the current reviewed or reconciled hash | Official Binder page | Verify the active entry and record the archive destination, time and batch together. A repeat does not count twice. |

The file move is manual. No command below moves or deletes a Word file. A selected profile records attribution; it cannot override failed verification. Archive location and service-account readability remain deployment decisions.

## Implementation tables

**Reuse** keeps a current part; **Change** modifies its behavior; **Add** introduces a part; **None** means the operation needs no part at that layer. The contracts below are in-process Blazor calls. No new HTTP endpoint, CLI, framework or package is required.

### 4.12 · Incorporate a post-publication Word change

| Layer | Implementation |
|---|---|
| Query or Command | **Change** IncorporateSourceChange command. The pending entry tied to an obsolete hash must be superseded as part of reconciliation. |
| View / ViewModel | **Reuse** Exceptions review and existing page editor. Show which Word revision was reviewed and report a stale-revision refusal without discarding the working edit. |
| API or CLI contract | **Reuse** Existing in-process call with SOP identity, reviewed Word hash, expected page version, edited content and profile context. |
| Application service and access order | **Change** Resolve the Official SOP and unresolved change. Observe the current source revision. Inside the write scope recheck identity, version and evidence; save the edited page, its official snapshot and resolution, then supersede any pending entry with the obsolete hash. Notify after commit. |
| Domain rule or aggregate | **Change** An actual content edit creates an official version. A pending archive entry whose expected hash is no longer current becomes Superseded. Preserve its original evidence. |
| Infrastructure port, adapter and tables | **Change** Extend the SOP repository to locate pending membership inside the existing SQLite write scope. Page, official version, SOP resolution and archive-entry changes commit together. |
| Tests | **Add** Reconcile a changed source after preparation. Verify edited HTML and new official version, superseded entry and eligibility for replacement. Inject failure after the page write and assert all prior state survives. |

### 4.13 · Decline a post-publication Word change

| Layer | Implementation |
|---|---|
| Query or Command | **Change** DeclineSourceChange command. |
| View / ViewModel | **Reuse** Existing decline action and reason input. Display the Word revision being declined. |
| API or CLI contract | **Reuse** In-process decline request with expected revision, observed hash, reason and profile context. |
| Application service and access order | **Change** Require an Official SOP, unresolved change and nonblank reason. Recheck observed evidence. In one write scope save the decision and reconciled hash, clear the resolved exception and supersede the obsolete pending entry. |
| Domain rule or aggregate | **Change** Declining acknowledges the Word revision for archive purposes. It does not modify Binder HTML or create an official page version. |
| Infrastructure port, adapter and tables | **Reuse** Same transaction and pending-entry lookup as 4.12. No Pages write. |
| Tests | **Add** Same lifecycle as Incorporate, with unchanged page and version count. Stale hash, blank reason or injected persistence failure leaves the previous state intact. |

### 4.15 · Prepare a replacement archive batch

| Layer | Implementation |
|---|---|
| Query or Command | **Change** PrepareArchiveBatch command. |
| View / ViewModel | **Reuse** Prepare action and per-item outcomes. The operator does not delete old entries to retry. |
| API or CLI contract | **Reuse** Existing batch request and stable request key. The same request returns its original batch; preparing a replacement is a new request. |
| Application service and access order | **Change** Recheck publication, department, archive status, unresolved exceptions and current source hash. In the transaction check only active pending membership, then reserve eligible items. |
| Domain rule or aggregate | **Change** At most one pending archive entry per SOP. Superseded history does not block preparation. A verified/archived SOP cannot be admitted again. Keep the 40-file cap. |
| Infrastructure port, adapter and tables | **Change** Replace the all-history membership query in SopRepository with a pending-membership query. Enforce uniqueness on pending SOP IDs with a filtered SQLite unique index using the actual persisted status representation. Align the EF mapping and the existing schema upgrader. Preflight legacy rows; surface ambiguous duplicates without deleting evidence. |
| Tests | **Add** On populated and fresh SQLite databases, verify migration and a second upgrade. Two preparations racing for the same SOP cannot create two active entries. A superseded one permits a replacement; a verified SOP remains excluded. |

### 4.16 · Read the manifest, inventory and CSV

| Layer | Implementation |
|---|---|
| Query or Command | **Change** Existing read-only batch and archive projections. |
| View / ViewModel | **Change** Distinguish Pending, Superseded and Verified. A superseded row remains visible in batch history, with a reason, but cannot be selected for confirmation. |
| API or CLI contract | **Change** Include entry status in the batch read model and corresponding export where appropriate. The actionable move list excludes superseded rows. |
| Application service and access order | **Change** Read scoped stored facts and project them. Count only Verified entries as archived. Opening the screen or exporting must not trigger reconciliation, hashing or a database write. |
| Domain rule or aggregate | **None** No aggregate load. Reuse shared status meanings on projected facts. |
| Infrastructure port, adapter and tables | **Change** Extend existing projections over batches, entries and SOP archive metadata. No change to source files. |
| Tests | **Add** Given a superseded entry and its verified replacement, batch history shows both and verified inventory counts one. Opening the screen and exporting twice changes no state. |

### 4.17 · Confirm an archive batch after the manual move

| Layer | Implementation |
|---|---|
| Query or Command | **Change** ConfirmArchiveBatch command. Hash-only confirmation; no manual override. |
| View / ViewModel | **Change** Distinguish original present, source unreadable, destination missing/unreadable, hash mismatch, and superseded entry. Offer retry for transient uncertainty. |
| API or CLI contract | **Reuse** In-process batch and entry identities plus expected archive location. A supplied path or chosen profile is not proof of a move. |
| Application service and access order | **Change** Resolve prepared entry, validate expected destination, establish source absence and hash destination outside the SQLite lock. Inside the transaction reload active entry and SOP; require Official, unarchived, no unresolved change and matching current archive evidence. Persist verification and SOP metadata together. Reject stale confirmations after reconciliation. |
| Domain rule or aggregate | **Change** Only Pending can become Verified. Superseded cannot be verified. Verified is terminal. A retry for the same verified entry/destination returns the prior outcome; a contradictory destination is refused. |
| Infrastructure port, adapter and tables | **Change** Keep the source-presence port and fix ArchiveFolder.Presence. Walk from the configured root through each path component. Establish a missing component only through a readable parent that permits reliable enumeration. Access denied, inaccessible ancestor, incomplete or failed I/O is Unreadable. Never use a false File.Exists/Directory.Exists alone as proof. Hash the expected file under the archive root; no mutating filesystem calls. Commit entry and ArchivedPath/ArchivedAt/ArchiveBatch atomically. |
| Tests | **Add** Real adapter with readable root and inaccessible intermediate folder plus matching archive copy: still pending, no ArchivedAt. Positive control: demonstrably absent source and matching destination confirms once. Cover present source, inaccessible archive, wrong bytes, repeat, and confirmation racing with supersession. |

## Delivery and verification order

1. **Docs PR #12.** Align §§8.4 and 10 and tables 4.12, 4.13, 4.15–4.17 with the hash-only decision and lifecycle. **4.18 is backup and is unchanged.**
2. **Code PR #13, commit 1.** Fix source absence detection and add the real filesystem regression. Use an isolated directory and a test identity that genuinely lacks access; verify the access-denied precondition and restore permissions during teardown. A mocked port can test handler behavior but cannot establish that the adapter works. If the primary CI runner cannot exercise Windows permissions, identify the Windows integration run that did.
3. **Code PR #13, commit 2.** Add supersession, schema upgrade, repository changes and read projections. Run both full sequences on real SQLite: prepare → source changes → Incorporate or Decline → prepare replacement → confirm once. Include rollback and concurrency tests. Check that a transient access failure retries the same batch without creating another.
4. **Review and rehearsal.** Review #12 first, then both code commits and CI on the final head. Before a live move, rehearse one sample under the actual DecoSOP service account with the chosen archive root. Verify source disappearance, destination hash, retry and inventory. No NPOI change, rclone change, release, install or production operation is part of this plan.
