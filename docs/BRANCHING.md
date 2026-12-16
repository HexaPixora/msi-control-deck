# Branching and releases

| Branch | Purpose | Branches from | Merges into |
|---|---|---|---|
| `main` | Released code only | | |
| `develop` | Integration branch | `main` | `main` (release) |
| `feature/<name>` | New work | `develop` | `develop` |
| `fix/<name>` | Bug fix for unreleased work | `develop` | `develop` |
| `chore/<name>` | Tooling, CI, docs | `develop` | `develop` |
| `hotfix/<name>` | Urgent fix for a release | `main` | `main`, then back into `develop` |

Rules:

- Every change reaches `develop` through a pull request with CI green.
- Pull requests into `develop` are squash-merged; the pull request title becomes the commit.
- A release is a pull request from `develop` into `main`, merged with a merge commit.

## Commit and pull request titles

Conventional Commits, because they decide the next version:

- `feat: ...` raises the minor version (`0.1.0` to `0.2.0`).
- `fix: ...` raises the patch version.
- `feat!: ...` or a `BREAKING CHANGE:` footer raises the major version.
- `chore:`, `docs:`, `test:`, `refactor:`, `ci:` do not need a release.

## Releasing

1. Write the changes of the new version in plain words in
   `src/ControlDeck.Core/Updates/whats-new.json`, without a date.
2. Run `scripts\new-version.ps1 1.7.0` with the new version. It sets the version,
   adds the date and copies the changes to `CHANGELOG.md`. Commit that with the
   last change of the release and merge it into `develop`.
3. Open a pull request from `develop` into `main` and merge it.

The Release workflow then tests the code, builds the setup file and publishes the
version with its tag. Nothing has to go back into `develop`. A merge that does not
change the version publishes nothing. If the workflow fails, run it again from the
Actions page: people only see a release once its setup file is there.
