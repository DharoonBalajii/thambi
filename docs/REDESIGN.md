# Thambi redesign

Branch `redesign`, cut from `study-next`. Visual and layout changes only. No change to behaviour, data, prompts, costs or privacy.

## What changed

**The system** (`leanring-buddy/DesignSystem.swift`). Every colour and font lives here, not in views.

- Graphite surfaces in light and dark, with a high-contrast variant of each surface, border and text colour for Increase Contrast.
- Amber means you: the one primary button on a screen, your choice in a picker, the step waiting for your go-ahead. Cool blue means Thambi: its face, its pointer, what it is doing right now.
- SF Pro for text and SF Mono for anything read off the machine (costs, counts, shortcuts, step numbers). The bundled Plus Jakarta Sans files are gone.
- One type scale (`DS.Text`), one spacing scale, four corner radii (6, 8, 10, 12) and fixed control heights.
- Shared pieces: `WindowButtonStyle` (primary, secondary, plain), `.dsCard`, `.dsSectionTitle`, `DSEmptyState`, `DSMaterial`, a raised-thumb segmented control and `controlThumb`.

**Surfaces**

- *Main window.* Native material sidebar with a search field and neutral selection. Toolbar-style page headers. Readable content width. Empty states that say what to do next. Ask's composer is one box with the answer options in a row. Plan gets a summary with days left and progress.
- *Menu bar panel and setup.* The same buttons as the window. Permissions form a grouped list where only the next permission to grant is amber. Start is one full-width primary button.
- *Overlay and cursor bubble.* A calmer glow that settles to a drop shadow, a light edge so the bubble reads on any page, and a stronger edge with Increase Contrast. With Reduce Motion the pointer arrow appears finished, with no drawing on and no nudge.
- *Captions.* A graphite bar with a hairline edge, fully opaque with Increase Contrast.
- *Drawing box.* A toolbar header, quieter boxes, and line labels drawn as tags over the boxes so a label never hides behind one.
- *Computer-control card.* The edge carries the state (amber waits for you, red asks you to check), with a warning icon on risky steps and quieter key hints. "Do it for me" is not shipped in the first release (`ThambiFeatures`), so the card is redesigned for when it comes back.
- *Command palette.* One-line rows with the shortcut or kind at the trailing edge.
- *Notes box.* A toolbar header with hover states and the shared corner radius. It keeps choosing white or black text from what is behind it.
- *Onboarding and sheets.* (The first run later moved to its own welcome window, with app-wide motion rules: see [ONBOARDING.md](ONBOARDING.md). The study window had a second pass in December 2026, with an inset sheet, a grouped sidebar and ink buttons: see [WINDOW-REDESIGN.md](WINDOW-REDESIGN.md).) The consent sheet, legal sheets, Add materials, the skill editor and the other sheets already used `WindowButton`, so they pick up the new system with no code of their own.

## References

The brief asked for 3 to 5 Awwwards sites as inspiration. **None were used.** The Awwwards MCP refused every request during this work: one call was blocked by the session's safety check, and every other call (including a final retry) returned HTTP 403, "Awwwards is blocking requests". No site layout, art or text was looked at, so none was copied.

The direction came from Apple's Human Interface Guidelines for macOS instead: sidebars, toolbars, segmented controls, system fonts, and support for Reduce Motion and Increase Contrast. If Awwwards opens up again, references can be added here without changing the design.

## How the pictures are made

`scripts/capture-gallery.sh <Thambi.app> <folder>` runs a Debug build with `-ThambiDebugGallery`. `DesignGalleryDebug.swift` (Debug only) draws every surface off-screen in light and dark from a throwaway test library. It makes no AI or network calls, keeps Friends off, never touches the Keychain, and puts the app's settings back exactly as they were. Before pictures were made from the groundwork commit, before any style change. Files are JPEG, at most 1600 pixels wide.

## What was not checked live

- The app was not installed or launched as a normal app. Every picture is an off-screen render.
- No real AI answer, voice session, screen capture or computer-control run: the panel, overlay, card and drawing were fed made-up data.
- Hover and pressed states, focus rings and keyboard navigation were checked in code, not by hand.
- Increase Contrast was rendered through a debug flag. Reduce Motion was checked in code only.
- Real menu bar placement, multiple displays, the overlay over real apps, and the panel's resize animation.
- The app icon was not regenerated, though the mascot's blue changed slightly.
- `windows/` was not touched.

## Before and after

### Main window: Today (light)

| Before | After |
|---|---|
| ![before](media/redesign/before/window-today-light.jpg) | ![after](media/redesign/after/window-today-light.jpg) |

### Main window: Today (dark)

| Before | After |
|---|---|
| ![before](media/redesign/before/window-today-dark.jpg) | ![after](media/redesign/after/window-today-dark.jpg) |

### Main window: Ask, empty (light)

| Before | After |
|---|---|
| ![before](media/redesign/before/window-ask-light.jpg) | ![after](media/redesign/after/window-ask-light.jpg) |

### Main window: Ask, empty (dark)

| Before | After |
|---|---|
| ![before](media/redesign/before/window-ask-dark.jpg) | ![after](media/redesign/after/window-ask-dark.jpg) |

### Main window: Ask, with an answer (light)

| Before | After |
|---|---|
| ![before](media/redesign/before/window-ask-conversation-light.jpg) | ![after](media/redesign/after/window-ask-conversation-light.jpg) |

### Main window: Ask, with an answer (dark)

| Before | After |
|---|---|
| ![before](media/redesign/before/window-ask-conversation-dark.jpg) | ![after](media/redesign/after/window-ask-conversation-dark.jpg) |

### Main window: Library (light)

| Before | After |
|---|---|
| ![before](media/redesign/before/window-library-light.jpg) | ![after](media/redesign/after/window-library-light.jpg) |

### Main window: Library (dark)

| Before | After |
|---|---|
| ![before](media/redesign/before/window-library-dark.jpg) | ![after](media/redesign/after/window-library-dark.jpg) |

### Main window: Notes (light)

| Before | After |
|---|---|
| ![before](media/redesign/before/window-notes-light.jpg) | ![after](media/redesign/after/window-notes-light.jpg) |

### Main window: Notes (dark)

| Before | After |
|---|---|
| ![before](media/redesign/before/window-notes-dark.jpg) | ![after](media/redesign/after/window-notes-dark.jpg) |

### Main window: Practice (light)

| Before | After |
|---|---|
| ![before](media/redesign/before/window-practice-light.jpg) | ![after](media/redesign/after/window-practice-light.jpg) |

### Main window: Practice (dark)

| Before | After |
|---|---|
| ![before](media/redesign/before/window-practice-dark.jpg) | ![after](media/redesign/after/window-practice-dark.jpg) |

### Main window: Plan (light)

| Before | After |
|---|---|
| ![before](media/redesign/before/window-plan-light.jpg) | ![after](media/redesign/after/window-plan-light.jpg) |

### Main window: Plan (dark)

| Before | After |
|---|---|
| ![before](media/redesign/before/window-plan-dark.jpg) | ![after](media/redesign/after/window-plan-dark.jpg) |

### Main window: Skills (light)

| Before | After |
|---|---|
| ![before](media/redesign/before/window-skills-light.jpg) | ![after](media/redesign/after/window-skills-light.jpg) |

### Main window: Skills (dark)

| Before | After |
|---|---|
| ![before](media/redesign/before/window-skills-dark.jpg) | ![after](media/redesign/after/window-skills-dark.jpg) |

### Main window: Friends (light)

| Before | After |
|---|---|
| ![before](media/redesign/before/window-friends-light.jpg) | ![after](media/redesign/after/window-friends-light.jpg) |

### Main window: Friends (dark)

| Before | After |
|---|---|
| ![before](media/redesign/before/window-friends-dark.jpg) | ![after](media/redesign/after/window-friends-dark.jpg) |

### Main window: Admin (light)

| Before | After |
|---|---|
| ![before](media/redesign/before/window-admin-light.jpg) | ![after](media/redesign/after/window-admin-light.jpg) |

### Main window: Admin (dark)

| Before | After |
|---|---|
| ![before](media/redesign/before/window-admin-dark.jpg) | ![after](media/redesign/after/window-admin-dark.jpg) |

### Menu bar panel: first run, permissions (light)

| Before | After |
|---|---|
| ![before](media/redesign/before/panel-permissions-light.jpg) | ![after](media/redesign/after/panel-permissions-light.jpg) |

### Menu bar panel: first run, permissions (dark)

| Before | After |
|---|---|
| ![before](media/redesign/before/panel-permissions-dark.jpg) | ![after](media/redesign/after/panel-permissions-dark.jpg) |

### Menu bar panel: ready to start (light)

| Before | After |
|---|---|
| ![before](media/redesign/before/panel-start-light.jpg) | ![after](media/redesign/after/panel-start-light.jpg) |

### Menu bar panel: ready to start (dark)

| Before | After |
|---|---|
| ![before](media/redesign/before/panel-start-dark.jpg) | ![after](media/redesign/after/panel-start-dark.jpg) |

### Menu bar panel: everyday (light)

| Before | After |
|---|---|
| ![before](media/redesign/before/panel-everyday-light.jpg) | ![after](media/redesign/after/panel-everyday-light.jpg) |

### Menu bar panel: everyday (dark)

| Before | After |
|---|---|
| ![before](media/redesign/before/panel-everyday-dark.jpg) | ![after](media/redesign/after/panel-everyday-dark.jpg) |

### Menu bar panel: all settings open (light)

| Before | After |
|---|---|
| ![before](media/redesign/before/panel-settings-light.jpg) | ![after](media/redesign/after/panel-settings-light.jpg) |

### Menu bar panel: all settings open (dark)

| Before | After |
|---|---|
| ![before](media/redesign/before/panel-settings-dark.jpg) | ![after](media/redesign/after/panel-settings-dark.jpg) |

### Computer-control card: asking (light)

| Before | After |
|---|---|
| ![before](media/redesign/before/card-ask-light.jpg) | ![after](media/redesign/after/card-ask-light.jpg) |

### Computer-control card: asking (dark)

| Before | After |
|---|---|
| ![before](media/redesign/before/card-ask-dark.jpg) | ![after](media/redesign/after/card-ask-dark.jpg) |

### Computer-control card: a step to check (light)

| Before | After |
|---|---|
| ![before](media/redesign/before/card-risky-light.jpg) | ![after](media/redesign/after/card-risky-light.jpg) |

### Computer-control card: a step to check (dark)

| Before | After |
|---|---|
| ![before](media/redesign/before/card-risky-dark.jpg) | ![after](media/redesign/after/card-risky-dark.jpg) |

### Computer-control card: done (light)

| Before | After |
|---|---|
| ![before](media/redesign/before/card-done-light.jpg) | ![after](media/redesign/after/card-done-light.jpg) |

### Computer-control card: done (dark)

| Before | After |
|---|---|
| ![before](media/redesign/before/card-done-dark.jpg) | ![after](media/redesign/after/card-done-dark.jpg) |

### Drawing box (light)

| Before | After |
|---|---|
| ![before](media/redesign/before/drawing-box-light.jpg) | ![after](media/redesign/after/drawing-box-light.jpg) |

### Drawing box (dark)

| Before | After |
|---|---|
| ![before](media/redesign/before/drawing-box-dark.jpg) | ![after](media/redesign/after/drawing-box-dark.jpg) |

### Notes box (light)

| Before | After |
|---|---|
| ![before](media/redesign/before/notes-box-light.jpg) | ![after](media/redesign/after/notes-box-light.jpg) |

### Notes box (dark)

| Before | After |
|---|---|
| ![before](media/redesign/before/notes-box-dark.jpg) | ![after](media/redesign/after/notes-box-dark.jpg) |

### Onboarding: consent (light)

| Before | After |
|---|---|
| ![before](media/redesign/before/consent-light.jpg) | ![after](media/redesign/after/consent-light.jpg) |

### Onboarding: consent (dark)

| Before | After |
|---|---|
| ![before](media/redesign/before/consent-dark.jpg) | ![after](media/redesign/after/consent-dark.jpg) |

### Command palette (light)

| Before | After |
|---|---|
| ![before](media/redesign/before/palette-light.jpg) | ![after](media/redesign/after/palette-light.jpg) |

### Command palette (dark)

| Before | After |
|---|---|
| ![before](media/redesign/before/palette-dark.jpg) | ![after](media/redesign/after/palette-dark.jpg) |

### Overlay on a light page

| Before | After |
|---|---|
| ![before](media/redesign/before/overlay-lightpage.jpg) | ![after](media/redesign/after/overlay-lightpage.jpg) |

### Overlay on a dark page

| Before | After |
|---|---|
| ![before](media/redesign/before/overlay-darkpage.jpg) | ![after](media/redesign/after/overlay-darkpage.jpg) |

### Captions

| Before | After |
|---|---|
| ![before](media/redesign/before/captions.jpg) | ![after](media/redesign/after/captions.jpg) |

### Mascot moods

| Before | After |
|---|---|
| ![before](media/redesign/before/mascot-dark.jpg) | ![after](media/redesign/after/mascot-dark.jpg) |

### 3D drawing

| Before | After |
|---|---|
| ![before](media/redesign/before/drawing-3d.jpg) | ![after](media/redesign/after/drawing-3d.jpg) |

### Today with Increase Contrast (new)

No before picture: the old colours had no high-contrast variants.

| Light | Dark |
|---|---|
| ![light](media/redesign/after/window-today-contrast-light.jpg) | ![dark](media/redesign/after/window-today-contrast-dark.jpg) |
