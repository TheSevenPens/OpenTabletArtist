# UX & navigation terminology

> Status: **canonical.** This is the agreed vocabulary for the app's navigation and page structure.
> Use these terms in code, comments, and docs. The [user guides](../README.md#using-the-app) describe
> the shipped app's behavior.

## The shape

Three levels, all horizontal-first: **page → tab → subtab**. Navigation runs across the top of the
window rather than down a left pane, and the third level exists only where a tab had to divide again.

```
Window
├─ Page menu ─────────────── across the top, FLAT
│    home · tablet · pen · scribble · settings · advanced
│    (a tablet switcher + Refresh sit at its right, on tablet and pen)
│
├─ Tab menu ──────────────── under the page menu, in larger type, FLAT
│    that page's tabs; pages with nothing to divide have none
│
└─ Content
     └─ Subtabs ─────────── a vertical rail down the LEFT of the content, FLAT
          only where a tab divides again
```

## Glossary

| Term | Meaning |
|---|---|
| **Page** | A top-level destination. There are eight, and each one has a single scope. |
| **Page menu** | The row of page names across the top of the window. **Flat** — no grouping, no children. |
| **Tab** | A division of one page. |
| **Tab menu** | The row of tab names under the page menu, set in larger type than the page menu. **Flat.** A page with nothing to divide has no tab menu at all. |
| **Subtab** | A division of one tab — the third and last level. |
| **Subtab rail** | The vertical list of subtabs down the left of the content area. **Flat.** Width is the `SubtabRailWidth` token. |
| **Scope** | What a page's settings apply to: one tablet, all tablets, this PC, or this app. |
| **Scope slot** | The right end of the page menu, where the page says its scope: "applies to" and the switcher, or the scope's name. Empty on home and health, which have no one scope. |
| **Switcher** | The tablet dropdown in the scope slot, on the pages about one tablet. |
| **Section** | A titled or untitled grouping of related settings *within* a tab or subtab. Not navigation — it selects nothing. |
| **Entity** | One THING in a list (a preset, a plugin, a config, a tablet). A row, not a card. |

## What has what

| Page | Applies to | Tabs | Subtabs |
|---|---|---|---|
| **home** | — | — | — |
| **tablet** | the tablet in the switcher | basics · mapping · display toggle · calibration · buttons · wheels *(+ filters · diagnostics · json when enabled)* | — |
| **pen** | the tablet in the switcher | tip & buttons · pressure & smoothing · orientation | — |
| **scribble** | the tablet in the switcher | — | — |
| **presets** | all tablets | — | — |
| **driver** | this PC | daemon · plugins · conflicts · configs · console | — |
| **app** | this app | theme · units · hotkeys · startup · dev | **theme** → theme · backdrop · colors; **dev** → warnings · config errors · tablets · interface · screenshots |
| **health** | — | — | — |

Entries that don't apply are left out: **conflicts** off Windows, **startup** on macOS, **mapping**,
**display toggle** and **calibration** for a tablet whose settings hold no area mapping, **wheels** on a
tablet without any, and **filters** / **diagnostics** / **json** unless turned on under app → dev.

## Invariants

Hold these when adding or renaming UI:

1. **Three levels, and the third is rare.** A subtab is always a leaf. If something seems to need a
   fourth level, the tab is doing too much — split the tab, don't nest.
2. **Every navigator is flat.** None of the three levels groups, nests, or has children. A "section
   label" inside a list is a heading, not a nav level.
3. **The type ramp encodes the level.** Page menu at `TypeNavSize`, tab menu at `TypePivotSize` (larger
   — it names where you are within the page you already chose), section headings inside a tab at
   `TypeSectionSize`. A heading must never out-type the menu that contains it.
4. **Selection is colour and weight, never an underline.** Accent plus a heavier weight in both menus; a
   selected subtab takes an accent bar down its left edge instead.
5. **A page earns a tab menu by having something to divide.** Home and Scribble have none, and that is
   the normal case for a page with one job — not an omission to fix.
6. **One scope per page** (#1127). A setting goes on the page whose scope it has, not beside the feature
   it is related to. Where another page depends on it, that page states the value and links to it. Adding
   something that applies to a different thing than the rest of its page means it is on the wrong page.
7. **Save is for tablets.** It writes every tablet's settings, so it shows on the pages that change those.
   Everything else is saved as it is changed, and those pages say there is nothing to save.

## Historical

The app used to be **two levels deep, and no deeper**: a hierarchical **page navigation bar** down a
**left pane**, with *leaf* / *group* / *parent* **nodes**, opening a **simple page** or a **tabbed page**
with its own **complex header** and **subpage navigation**. The Zune redesign replaced that whole model —
the left pane became the page menu across the top, the node hierarchy flattened, and the third level
(subtabs) arrived for Theme and Dev, which the old "two levels, no recursion" invariant explicitly
forbade.

Those terms — *left pane*, *right pane*, *node*, *group node*, *parent node*, *simple page*, *tabbed
page*, *subpage*, *subpage navigation*, *complex header* — are **historical**. They survive in some code
identifiers and comments (`NavNode`, `ComplexHeader`), which is why they are recorded
here; do not use them in new code, comments, or docs.

Until #1127 there were two more pages, **settings** (presets · hotkeys · theme · system) and **advanced**
(daemon · console · drivers · configs · diagnostics · filters · plugins · dev), which mixed scopes. Older
design notes use those names:

| Was | Is |
|---|---|
| settings → presets | presets |
| settings → hotkeys, theme, system | app → hotkeys, theme, startup |
| settings → theme → units | app → units |
| advanced → daemon, console, configs, plugins | driver, same tabs |
| advanced → drivers | driver → conflicts; VMulti is in driver → plugins |
| advanced → diagnostics, filters | tablet, same tabs |
| advanced → dev | app → dev |
| pen → basics: movement, pressing | tablet → basics |
| pen → basics: tip, eraser; pen → buttons | pen → tip & buttons |
| pen → basics: position smoothing; pen → pressure | pen → pressure & smoothing |
| tablet → about, with its pen output | tablet → basics |
