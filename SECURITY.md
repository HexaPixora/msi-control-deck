# Security policy

Control Deck for MSI runs a Windows service with LocalSystem rights and writes to laptop firmware. A flaw in it could let another program change hardware settings or gain those rights, so security reports are taken seriously.

## Supported versions

Only the latest release gets security fixes. Update through **Settings → Updates**, or download the newest setup file from [Releases](https://github.com/HexaPixora/msi-control-deck/releases).

## Reporting a vulnerability

**Please do not open a public issue.** Report it privately through GitHub instead:

1. Open the repository's [Security tab](https://github.com/HexaPixora/msi-control-deck/security).
2. Click **Report a vulnerability**.
3. Describe the problem, the steps to reproduce it, and what an attacker could do with it.

You should hear back within a week. Once a fix is released, the report is published as a GitHub security advisory, with credit to you if you want it.

## What counts

Examples of things worth reporting:

- A program other than the Control Deck tray app getting the service to change anything
- Any way to send a firmware address or value that is not on the allowlist
- Any way to get code to run as LocalSystem, or to replace files in the install folder without Administrator rights
- The updater installing a file that did not come from this repository's releases, or skipping the SHA-256 check

Not in scope: problems that need Administrator rights to begin with, since an administrator can already change everything Control Deck can.
