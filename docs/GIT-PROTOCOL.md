# Git Protocol

How changes move from your machine to DECO-HOST, and why each step exists. Same process as
OpenDentalAutomation (`docs/GIT-PROTOCOL.md` there), adapted where DecoSOP differs.

```
feature branch  →  development  →  testing  →  main  →  tag vX.Y.Z  →  install on DECO-HOST
  (your work)      (integration)   (release      (production)  (builds the     (separate approval)
                                    candidate)                  installer)
```

Every arrow is a **pull request**. Nobody commits directly to `development`, `testing`, or `main`.

> **DecoSOP today:** there is no `testing` branch yet, so promote `development` → `main` by pull
> request. When `testing` is created, use the full flow above. Every pull request into
> `development`, `testing` or `main` is built and tested automatically by
> [`ci.yml`](../.github/workflows/ci.yml).

---

## The branches

| Branch | What it holds | Who writes to it |
|---|---|---|
| feature branch (e.g. `feature/sop-module`, `fix/…`, `docs/…`) | One piece of work in progress | You, directly |
| `development` | Finished features, combined | Pull requests from feature branches only |
| `testing` *(not created yet)* | A release candidate being validated. Changes go here **only for testing** | Pull requests from `development` only |
| `main` | What is released for DECO-HOST. Changes go here **only for a release** | Pull requests from `testing` (or `development` until `testing` exists) |
| `release/vX.Y.Z` | A fix-only release cut from the previous tag (see Hotfixes) | You, for that release only |

**Why separate branches:** each level is a little more trusted than the one below it. A half-finished
feature can't break anyone else's work, and nothing reaches DECO-HOST without being tried first.

**`main`, `development` and `testing` are never deleted**, on GitHub or on any PC. Feature branches
are the opposite: each one is deleted as soon as it is merged into `development` (Step 5).

## We work on `development`

During development, **the main folder (`zo-organized\decosop`) is always on `development`**. You
still never commit to `development` itself: each change is made on a feature branch from
`development`, in a folder of its own (Step 1), so the main folder never leaves `development`. After
a merge, the feature branch and its folder are deleted and only `development` is left.

`testing` is used only to test a release candidate, and `main` only to release. Nothing else is
pushed to either.

---

## Step 1 — Start a feature branch **from `development`**

```bash
git checkout development
git pull
git worktree add -b feature/my-feature ../decosop-my-feature development
cd ../decosop-my-feature
git push -u origin feature/my-feature
```

The feature branch gets its own folder (`../decosop-my-feature`), so the main folder stays on
`development`.

**Always branch from `development`, freshly pulled — never from `main` or another feature branch.**
Your work then starts from the latest combined code, and the pull request into `development` shows
only your change.

## Step 2 — Work and commit

```bash
git add <files>
git commit -m "Short summary of what changed and why"
git push
```

Before committing:

- Build with 0 errors and run the tests:
  `dotnet test tests/DecoSOP.Tests/DecoSOP.Tests.csproj`
- Never commit secrets, `appsettings.Production.json`, database files (`*.db`), or anything from
  the practice's SOP/document folders.

## Step 3 — Catch up with `development` (if it moved)

```bash
git fetch
git merge origin/development
```

Resolve conflicts on your branch, where it's safe.

## Step 4 — Open a pull request into `development`

Base `development`, compare your branch:
`https://github.com/zo-organized/decosop/compare/development...feature/my-feature`

Describe *what* changed and *why* — that description is the permanent record.

**CI runs automatically** ([`ci.yml`](../.github/workflows/ci.yml)): it builds the solution, runs the
test suite, and checks the installer scripts are ASCII-only and parse under PowerShell 5.1. A red ✗
means don't merge.

## Step 5 — Merge the pull request

**Only with Jennifer's word.** A merge is not a release, and a release is not an installation; each
needs its own approval.

**Then delete the branch, every time.** Whoever merges does this straight away, as part of the
merge, so merged branches never pile up:

```bash
git push origin --delete feature/my-feature     # GitHub
git worktree remove ../decosop-my-feature        # only if the branch has a folder of its own
git checkout development
git pull
git branch -d feature/my-feature                 # this PC
```

(`-d` refuses to delete unmerged work, so it's a safe check.) A pull request merged on GitHub keeps
its commits and its record after the branch is gone, and GitHub offers *Restore branch* on the pull
request page. If another session or person still has the branch open in a folder, delete the GitHub
branch anyway and tell them, so they remove their folder and local branch. Never delete `development`,
`testing`, `main`, or a `release/…` branch that is not yet tagged.

## Step 6 — Promote to `testing` (once it exists)

Pull request: base `testing`, compare `development`. Build a test installer from `testing` and try it
on a test machine — including an **upgrade over a copy of the current DECO-HOST database**.

## Step 7 — Promote to `main` and release

Pull request into `main` (from `testing`, or from `development` until `testing` exists). Then, with
Jennifer's approval to release:

```bash
git checkout main
git pull
git tag v2.3.0
git push origin v2.3.0
```

Pushing the tag runs [`release.yml`](../.github/workflows/release.yml): tests, publish, installer,
GitHub Release. The in-app updater on DECO-HOST looks at this repository's latest release.

Version numbers: last number for fixes (2.2.2 → 2.2.3), middle number for features (2.2.3 → 2.3.0).

## Step 8 — Install on DECO-HOST (separate approval)

1. Take a stopped-service backup of the data folder, outside the synced folders.
   Target the service by its **exact name `DecoSOP`** — never a wildcard (`*DecoSOP*` also matches
   the GitHub runner service).
2. Install the release.
3. Run the agreed acceptance check for that release, and keep the backup until it passes.

---

## Hotfixes (fix-only release while `main` holds unreleased features)

Used for v2.2.3: `main` held the unreleased Online Binder, but the sync fix had to ship alone.

1. Branch `release/vX.Y.Z` from the **previous release tag**, not from `main`.
2. Cherry-pick only the fix commits (already merged to `main` through a normal pull request).
3. Check the full diff against the previous tag contains only the fix; run the tests on that exact commit.
4. Tag that tested commit. The tag keeps the commits, so the `release/…` branch can be deleted afterwards.

---

## Quick reference

| I want to… | Do this |
|---|---|
| Start new work | Branch from freshly pulled `development`, in its own folder; the main folder stays on `development` |
| Save and back up work | Commit, push |
| Get my feature into `development` | Run tests → pull request → green CI → Jennifer's OK → merge → delete the branch |
| Ship a release | Pull request into `main` → Jennifer's OK → tag `vX.Y.Z` |
| Ship one urgent fix alone | Hotfix route above |
| Install on DECO-HOST | Separate approval; exact service name `DecoSOP` |

## Things to never do

- Commit directly to `development`, `testing`, or `main`.
- Delete `main`, `development`, or `testing`, on GitHub or on any PC.
- Switch the main folder off `development` during development.
- Push to `testing` for anything but testing, or to `main` for anything but a release.
- Merge a pull request with failing CI.
- Branch new work from `main` or from another feature branch.
- Merge, tag, or install without Jennifer's explicit word for that step.
- Force-push to a shared branch.
- Leave a merged branch behind, on GitHub or on this PC.
- Delete a branch with unmerged work (`git branch -D`) without checking nothing unique is on it.
- Use a wildcard to stop or start Windows services on DECO-HOST.
