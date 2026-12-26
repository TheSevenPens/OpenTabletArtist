# Button-gated pen — hold a pen button to draw (#471)

> Status: **experimental, shipped in v0.90.0** (PR #1149). Off by default, set per tablet on **Pen → Buttons**,
> with an in-app feedback link pointing to [#471](https://github.com/TheSevenPens/OpenTabletArtist/issues/471).
> May change or be removed based on user feedback.

## What the feature does

Normally, a drawing tablet moves the pointer while the pen hovers and starts clicking or drawing as soon as the
nib touches the surface. With **Hold a button to draw** enabled for a tablet:

- Touching the tablet with the pen **only moves the pointer** (behaves like hovering — no click, no ink, no pressure).
- While the user **holds the chosen pen barrel button**, touching the tablet clicks and draws normally with full
  pressure sensitivity.
- The chosen button's own binding (typically right-click / barrel switch or a shortcut) is suppressed while it
  acts as the gate, and returns automatically when the feature is turned off.
- Works across Windows Ink (VMulti), Windows Pen Pointer, and mouse output modes.

---

## Where this request came from

The initial prompt came from [#471](https://github.com/TheSevenPens/OpenTabletArtist/issues/471) (from a viewer
question in a SevenPens livestream), and the same request surfaces repeatedly across drawing-tablet communities
(`r/wacom`, `r/XPpen`, `r/drawingtablet`, `r/huion`) — usually in the context of whatever tablet brand the user
owns rather than OpenTabletDriver specifically.

### Direct requests on Reddit

1. **`r/XPpen` (Nov 2025) — [Is there a way to disable drawing being tip pressure activated?](https://www.reddit.com/r/XPpen/comments/1p3o9pz/is_there_a_way_to_disable_drawing_being_tip/)**
   - **Tablet:** XP-Pen Deco 01 V3
   - **What they asked:** *"I wanted to use it like drawing with a mouse where you can move the cursor around and then click and hold a button to actually draw (ie- one of the 2 buttons on the pen itself). But it seems to always draw on tip contact with the tablet with seemingly no option to turn that off in the software."*

2. **`r/wacom` & `r/drawingtablet` (Oct 2026) — [Question about Wacom tablets and pen/button behavior](https://www.reddit.com/r/wacom/comments/1wz6fqc/question_about_wacom_tablets_and_penbutton/)** (cross-posted to [`r/drawingtablet`](https://www.reddit.com/r/drawingtablet/comments/1wz6gni/question_about_wacom_tablets_and_penbutton/))
   - **Tablet:** Considering a Wacom Intuos S/M after giving up on another brand's tablet
   - **What they asked:** *"When the pen touches the tablet, it immediately starts drawing. If I want to move the cursor without drawing, I have to lift the pen slightly away from the tablet. ... In other words, I want one of the tablet's physical buttons to act as a left mouse button, so that I can hold that button while touching the pen to the tablet and draw."*
   - **Notable thread detail:** A commenter describes Wacom's partial workaround (disable the pen tip and bind a side button or ExpressKey to Click) and notes two caveats: Photoshop requires WinTab rather than Windows Ink, and you must release the Click button before lifting the pen (otherwise lifting first leaves a 0-pressure click active).

3. **`r/wacom` (Oct 2022) — [How to switch on/off pen's tip click functionality with a button](https://www.reddit.com/r/wacom/comments/y3q9g9/how_to_switch_onoff_pens_tip_click_functionality/)**
   - **Tablet:** Wacom Intuos BT S (CTL-4100WL)
   - **What they asked:** *"I'm actually looking for a way to move the mouse by dragging (with contact, not hovering) the pen onto the tablet but without sending the click signal as well. In addition I would want to enable/disable the click input with a button press."*
   - **Outcome:** OP later settled on a partial workaround: setting the tip to Disabled, the lower button to Click, and Pen Button Mode to Click & Tap.

4. **`r/wacom` (Feb 2023) — [(Intuos Pro M) Can you set up the pen to navigate touching the tablet...](https://www.reddit.com/r/wacom/comments/10z2aa5/intuos_pro_m_can_you_set_up_the_pen_to_navigate/)**
   - **Tablet:** Wacom Intuos Pro M (OP subsequently tried OpenTabletDriver)
   - **What they asked:** Wanted to touch the tablet to move the cursor without clicking and bind a pen button to click instead. After being pointed to OpenTabletDriver, OP ran into OTD's limitation trying to bind a pen button to click while suppressing tip clicks.

5. **`r/XPpen` (Nov 2023) — [Use pen as mouse instead of like touch screen?](https://www.reddit.com/r/XPpen/comments/17ussh2/use_pen_as_mouse_instead_of_like_touch_screen/)**
   - **Tablet:** XP-Pen Deco 01 V3 (used for writing math on Windows)
   - **What they asked:** *"As soon as you are making contact it is registering as a 'click' so I never really know exactly where it will start to draw. Is there anyways to make it operate like a mouse? Ie move the cursor and then press a button to click? Hold the button to draw?"*

### Closely related posts (same underlying pain point)

6. **`r/wacom` (Oct 2024) — [Using pen instead of mouse for everything - how to prevent accidental clicks/drags](https://www.reddit.com/r/wacom/comments/1fv9qun/using_pen_instead_of_mouse_for_everything_how_to/)**
   - Using a Wacom pen as a daily mouse replacement; accidentally touching the surface triggers unwanted drags, and OP considers moving left-click from the pen tip to a button.

7. **`r/huion` (Nov 2019) — [Huion 420](https://www.reddit.com/r/huion/comments/dve6qt/huion_420/)**
   - After being told you don't have to press a pen button to draw, OP replies: *"Also, you said i don't have to press the pen upper button to draw, but that's kinda how i wish it worked :("*

8. **`r/drawingtablet` (Nov 2026) — [I struggle to hold the nib in the air without touching the tablet](https://www.reddit.com/r/drawingtablet/comments/1xrtevo/i_struggle_to_hold_the_nib_in_the_air_without/)**
   - Same physical difficulty hovering without touching the surface; replies suggest raising initial activation force (IAF) via the pressure curve as the closest standard workaround.

### Analysis: common patterns in user demand

- **Who asks for it:** Predominantly screenless-tablet users — beginners adjusting to hand-eye dissociation, math/note-taking users, people using a pen as a mouse replacement, and anyone with unsteady hover who wants tactile feedback from resting the nib on the surface before committing to a click or stroke.
- **Why existing drivers and workarounds fall short:**
  - Vendor drivers (XP-Pen, Huion) generally have no setting for button-gated pressure; raising IAF on the pressure curve helps with light resting contact but cannot fully separate aiming from drawing.
  - Wacom's "disable tip + bind button to Click" workaround breaks under Windows Ink in some apps and keeps clicking if you lift the pen before releasing the button.
  - Standard OTD bindings cannot solve it either: unbinding the tip and binding a pen button to Tip does not work on Windows Pen Pointer (which derives contact from pressure alone), presses while hovering on Windows Ink/mouse output, and with OTD's drag bindings stays pressed after the pen lifts until the button is released.
- **Variants users ask for:** Most ask for holding a **pen barrel button** (#1, #3, #4, #5, #6, #7), while a few specifically ask for a **tablet ExpressKey** for the non-drawing hand (#2) or a **toggle** instead of hold (#3).

---

## How OTA implements it

Because a daemon filter sees both pressure and pen buttons in the same `ITabletReport`, gating pressure in a
`PreTransform` filter solves the problem uniformly across every output backend with no changes to OTD:

| Output backend | What makes the pen press | With `Pressure = 0` |
| --- | --- | --- |
| OTD bindings (including mouse output) | Tip binding presses when pressure > 0 | Hover (cursor moves, no click) |
| Windows Pen Pointer | Contact comes from pressure alone | Hover |
| Windows Ink (VMulti) | Tip binding + pressure | Hover |

Key pieces in the codebase:

- **Daemon filter** — `plugins/OpenTabletArtist.Dynamics/ButtonGateFilter.cs` (`OpenTabletArtist.Dynamics.ButtonGateFilter`, `PreTransform`):
  - When the chosen button (`PenButton`, 1-based; `0` = off) is up, sets `report.Pressure = 0`.
  - When held, lets pressure through and replaces `report.PenButtons` with a cloned array with that button cleared so its own binding never fires. Cloning (rather than mutating in place) is required because Wacom IntuosV1 / CintiqV1 / Intuos3 parsers reuse the `PenButtons` array across subsequent rotation reports.
- **Profile storage, ordering, and repair** — `OpenTabletArtist/Services/ButtonGateProfile.cs` and `OtaSettingsPolicy.Prepare`:
  - Stored per tablet profile only while enabled; always placed **before** `DynamicsFilter` so position smoothing never smooths hover-intended movement.
  - `ButtonGateProfile.Repair` fixes out-of-order entries (e.g. edited in OTD's own UI) and removes an enabled gate that has no usable button.
- **Plugin availability** — `OpenTabletArtist/Services/ButtonGatePlugin.cs` and `IDeviceData.HasButtonGate`:
  - Checks the installed `OpenTabletArtist.Dynamics.dll` metadata so OTA does not pretend the gate is running (or gate local previews) when connected to a foreign daemon or an older plugin build.
- **Previews & visibility** — `PenDetailView`, `PenButtonCard`, `DynamicsView`, `SmoothingView`, `TestView`, and `Health` (`experimental.buttonGate:<tablet>`):
  - Because the daemon's debug stream fires before filters run, the Pen page previews and Scribble canvas apply the same rule via `PenSample.PassesGate`.
  - Because a gated pen looks broken if forgotten, the Tip, Pressure, Anti-jitter, and Scribble pages all indicate when the gate is active, the taken-over barrel button card is greyed out with an explanation, and the Health page shows an informational card (or `Misconfigured` if the pen lacks the saved button) with a one-click **Turn off** action.
- **Clean removal path** — `OpenTabletArtist/Services/ProfileFilterMaintenance.cs`:
  - `ButtonGateFilter` is registered in both `CurrentPaths` and `OurClassNames`. If the experiment is later removed, deleting it from `CurrentPaths` while keeping `"ButtonGateFilter"` in `OurClassNames` causes `CleanLegacyFilters` to strip it from saved settings and presets automatically, and OTD safely skips missing plugin types even before cleanup runs.

---

## Open questions for future iteration

- **Hold vs. toggle:** Holding a barrel button through long strokes can be tiring; a toggle option was raised in [#471](https://github.com/TheSevenPens/OpenTabletArtist/issues/471) and on `r/wacom`.
- **Eraser end:** Currently the eraser end also requires holding the gate button; flipping the pen makes barrel buttons awkward to reach, so bypassing the gate when `IEraserReport.Eraser` is true is a likely follow-up.
- **Tablet ExpressKeys as the gate:** Requested by users who prefer triggering contact with their non-drawing hand (`r/wacom` #2 above). Because aux buttons arrive in separate `IAuxReport`s rather than `ITabletReport`s, supporting this would require the filter to track aux button state across reports.
