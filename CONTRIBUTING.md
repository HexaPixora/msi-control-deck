# Contributing to Control Deck

Thanks for helping. This app writes to laptop firmware, so the bar for changes that touch hardware is higher than usual. Everything else works like most GitHub projects.

## Reporting a bug

Open an issue with the **Bug report** form. Please include:

- Your laptop model
- The controller firmware and Control Deck versions, both under **Settings → About** ("Firmware" and "Background service")
- What you did, what you expected, and what happened instead

Security problems go through [SECURITY.md](SECURITY.md), not a public issue.

## Setting up

The [README](README.md#build-from-source) lists what to install. Then:

```powershell
dotnet test -c Release    # all tests must pass
```

`scripts\dev.ps1` runs the whole app locally. For work on the window, start `ControlDeck.App.exe --sample`: it shows made-up data, so you don't need the laptop. `--pictures <folder>` saves a picture of every page in three sizes, dark and light. Check your change at the window's usual size, 1124 × 741, and its smallest, 1040 × 561.

## Branches, commits and pull requests

- Branch from `develop`: `feature/<name>`, `fix/<name>` or `chore/<name>`. The full flow is in [docs/BRANCHING.md](docs/BRANCHING.md).
- Open the pull request into `develop`. CI (`build-test`) must pass, and pull requests are squash-merged.
- Titles follow [Conventional Commits](https://www.conventionalcommits.org/), because release notes and version numbers are made from them:
  - `feat:` a new feature (minor version)
  - `fix:` a bug fix (patch version)
  - `docs:`, `chore:`, `ci:`, `test:`, `refactor:` no release
- When users will notice the change, add a line in plain words to the next version in `src/ControlDeck.Core/Updates/whats-new.json`. The app shows it before and after the update. A test fails when the version being built has no entry there.
- Add or update tests in `tests/ControlDeck.Core.Tests` for any logic you change.

## Rules for anything that touches hardware

These rules keep the firmware safe. A pull request that breaks one will not be merged.

1. **No new firmware write without evidence.** A new address or value needs a source: a reading taken on the target laptop while MSI's own software set it, or the value MSI's software uses for that model. Put the source in the pull request and in a comment next to the value in `FirmwareMap`.
2. **Every write goes through `FirmwareWritePolicy` and `FirmwareWriter`.** Read first, write one byte, read back, and report a failure if the value did not change. Never call `Set_` methods from anywhere else.
3. **Reads come first.** Ship a new feature read-only before the write is added, so its readings can be checked on real hardware.
4. **No raw access over the pipe.** Agent commands take named choices such as `on` or `80`, never an address or a byte value.
5. **Keep the firmware version lock.** Writes stay limited to the controller firmware versions listed in `FirmwareMap`. Adding a new model or version needs that model's own readings.
6. **Leave Discrete GPU mode alone.** The BIOS on the supported laptop reports it unsupported.
7. **Respect the firmware's pace.** Keep at least 500 ms between firmware calls, and keep calls behind the agent's single firmware lock.

## Adding another laptop model

Start read-only. Run the scripts in `audit/` from an Administrator PowerShell; they call only `Get_` methods. Then open an issue with the readings for each mode, taken while MSI Center switches between them. With those, the model's values can be added to the allowlist.

## Code style

- C#: nullable reference types on, no compiler warnings, short comments that say *why*.
- Window: WPF, with the shared styles in `src/ControlDeck.App/Native/Styles.xaml`. Anything that decides or words something belongs in `ControlDeck.Core`, with a test.
- Write UI text in plain, short sentences, and say what will happen before it happens.

## License

By contributing, you agree that your contribution is licensed under the [MIT License](LICENSE).
