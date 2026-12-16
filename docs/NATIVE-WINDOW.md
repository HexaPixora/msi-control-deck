# The native window

Status on 13 December 2026: all six pages are built and native is the default.
The earlier window, drawn by WebView2, opens with the start option `--web` until
the native one has been used for about a week. Step 8 is still to do.

## Goal

Replace the WebView2 window with one drawn by Windows itself. Every page, setting
and feature stays. The background service, its fixed command list and everything
that touches the firmware stay exactly as they are.

## Result

On the target laptop, 13 December 2026, live readings, no game running, two rounds
each. Both windows ran without the tray services, beside the installed app.

| | Web window | Native window |
|---|---|---|
| Processes | 7 | 1 |
| Memory, open | 329 to 417 MB | 50 MB |
| Memory, minimised | 257 to 296 MB | 44 MB |
| CPU, open on Home | 15% of one core | 4 to 5% of one core |
| CPU, minimised | 1.1 to 1.4% | 0 to 0.1% |
| CPU used in the first 25 s | 6.2 to 7.5 s | 3.7 to 4.1 s |

After opening every page the native window used 55 MB. It opens in about 0.8 s
while the processor holds its clock (six starts, 0.77 to 0.81 s), and in 3 to 6 s
while the laptop is throttling. Compiling the app ahead of time gained only
0.08 s, so it is not used.

Two settings matter here: the window is drawn by the CPU, which keeps the graphics
driver out of the process, and tiered compilation is off.

## What was measured before the work

On the target laptop, version 1.1.3, private memory:

| Process | Memory |
|---|---|
| Background service | 45 MB |
| Tray app | 118 MB |
| WebView2 (6 processes) | 333 MB |

A throwaway WPF window with 8 cards, 8 live line charts and a 150-row list:

| Moment | Result |
|---|---|
| Open, every chart redrawn each second | 144 MB |
| Closed again | 134 MB: most of it is not given back |
| First opening, cold and on a hot CPU | 3.2 s |
| Opening again | 0.25 s |

So a native tray app should land somewhere around 150 to 200 MB in place of
about 450 MB. This is an estimate from a small test, not a promise. The test used
more CPU time than expected (about 8 s in 24 s, start-up included), and its window
was off-screen, so step 1 measures drawing cost properly before the rest is built.

## Technology: WPF

| | WPF | WinUI 3 |
|---|---|---|
| In the app today | Yes: the window, the key popup and the dialogs | No |
| New runtime to ship | None | Windows App SDK |
| Fits the tray app | Same process, same project | A separate project |
| Windows 11 look | Our own styles | Built in |

WPF is the choice. .NET 10's built-in Fluent theme for WPF is not used: Microsoft
still calls it unfinished, and setting it from code is marked experimental. We
write our own styles for the few controls we need.

The current layout, colours and dark/light themes stay. Icons come from Segoe
Fluent Icons, which is part of Windows 11. Menus, scrollbars, tooltips, keyboard
and text drawing become Windows' own.

## What has to be rebuilt

| Part | Today | Native |
|---|---|---|
| Pages | Home, Performance, Battery, Games, Apps, Settings | Six WPF views |
| Shared controls | `components/ui.tsx` | One style file: card, badge, button, switch, segmented choice, tabs, progress, folding section, sidebar button |
| History graphs | SVG | One drawn element |
| Fan curve | SVG over sliders | One drawn element, with mouse and arrow keys |
| Messages in the corner | `notify.tsx` | One overlay |
| Page logic | `ui/src/lib/*.ts` | C# in `ControlDeck.Core`, with unit tests |
| Sample data | `mock.ts`, `device-mock.ts` | A `--sample` start option |

Three things the web page gets from the browser today need a new home:

- **Battery level and time left:** Windows' own power status call. Read-only.
- **The last update check:** `localStorage` becomes a small file in `%LOCALAPPDATA%\ControlDeck`.
- **`panel.log`:** it lives in `webview-data`, which goes away. It moves to the same folder.

## What gets better besides memory

- About 250 lines that only restart a crashed or black web view are deleted.
- Choosing a profile is written twice today, in TypeScript and in C#
  (`GameModePlanner`). It becomes one tested version.
- No folder under Program Files needs to be writable by the signed-in user any more.
- Building needs only .NET, not Node.js and pnpm.

## Rules

1. No new firmware call, and no change to what any existing call writes.
2. `settings.json` keeps its exact format, so going back to an older version works.
3. The old window stays the default until every page is native and checked.
4. No release until the user asks for one.

## Steps

Steps 1 to 7 were built together on one branch, so the user could try the whole
window before anything was merged.

1. **Frame and measurement.** Window, sidebar, themes, shared controls, Home with
   live readings, one graph, `--sample`.
   *Go or stop:* compare memory, CPU use and opening time with the web window on
   the laptop. If it is not clearly lighter, stop here; only this step is lost.
2. **Page logic to C#.** Profiles, settings, charge limit, CPU speed, formatting,
   with tests. No visible change.
3. **Performance.** Modes, cooling, CPU speed, fan curve, history graphs.
4. **Lag detective and cooling check.**
5. **Battery and Games.** Power source, graphics switch, screen colour, Game Mode.
6. **Apps and Settings.** Lists, stopping apps, profiles editor, Fn keys, updates, About.
7. **Switch over.** Full comparison of both windows, keyboard and screen reader
   check, 100/125/150% scaling, then native becomes the default. Other scalings
   and a full screen reader pass are still to be checked. The web window
   stays available with `--web`.
8. **Clean up**, after the user has used the native window for about a week:
   remove `ui`, WebView2, `webview-data` and the Node.js build steps; update the
   setup file, README and CONTRIBUTING. The setup file should
   then also delete `wwwroot`: updates leave the old pages' files behind today.

## Start options

| Option | What it opens |
|---|---|
| none | The app: tray icon and native window |
| `--web` | The same app with the earlier web window |
| `--page <name>` | The app at `performance`, `battery`, `games` or `apps`. A copy that already runs opens it |
| `--profile <id>` | Sets a profile, without opening the window. A copy that already runs does it |
| `--sample` | The native window with made-up data that remembers changes, with a tray icon and shortcuts of its own |
| `--look` | Only the native window, with the laptop's readings; it cannot change anything. With `--web`, the web window |
| `--pictures <folder>` | Saves a picture of every page in three sizes and both themes, then closes |

## Checks for every page

- The same buttons send the same commands with the same arguments, proven by tests
  against a recorded list from the web version.
- Pictures of each page from sample data at 1124 × 741 and 1040 × 561, dark and light.
- First real click on anything that writes to the firmware is made by the user.
- Nothing is read or redrawn while the window is hidden, minimised or completely covered by other windows, such as a full-screen game. `Sight` looks once a second.

## Risks

| Risk | What we do about it |
|---|---|
| Drawing costs more CPU than expected, on a laptop that already runs hot | Measured in step 1, before the rest |
| A button sends something slightly different | Command tests; the service still refuses anything outside its list |
| It looks worse than today for a while | The old window stays the default until step 7 |
| Months of small differences to chase | One page per pull request, no new features mixed in |

## The smaller alternative

Keep the web window, but unload WebView2 when the window is closed to the tray.
That frees about 330 MB while playing, which is close to what the native window
saves at that moment. It is one small pull request. It does not give the native
feel, and an open window would still use WebView2.
