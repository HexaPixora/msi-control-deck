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
- A release is a pull request from `develop` into `main`, merged with a merge commit so the individual commits stay visible to Release Please.

## Commit and pull request titles

Conventional Commits, because Release Please reads them to pick the version:

- `feat: ...` raises the minor version (`0.1.0` to `0.2.0`).
- `fix: ...` raises the patch version.
- `feat!: ...` or a `BREAKING CHANGE:` footer raises the major version.
- `chore:`, `docs:`, `test:`, `refactor:`, `ci:` do not trigger a release.

## Release Please

On every push to `main`, the Release Please workflow opens or updates a release
pull request with the next version and `CHANGELOG.md`. Merging that pull request
creates the tag and the GitHub release.

One-time repository setting it needs: Settings, Actions, General, "Allow GitHub
Actions to create and approve pull requests".
