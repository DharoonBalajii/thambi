# First-run onboarding and motion

A welcome window replaces the old first run, where everything happened inside the small menu bar panel. The app also gets one set of motion rules, used everywhere.

No change to what Thambi sends, stores or costs. The access token is only saved to the Keychain here, never tried against the server.

## The welcome window

`leanring-buddy/OnboardingWindow.swift`. It opens on first launch, before the study window. It is also in the app menu as "Welcome to Thambi", for anyone who wants to see it again.

| Step | What it does |
|---|---|
| 1. Welcome | One line on what Thambi is. The mascot sits on a soft blue halo. |
| 2. How it works | Hold Control + Option, Thambi looks and points, the study window cites pages. The stage plays the keys going down, the mascot listening, thinking and answering. |
| 3. Privacy | What stays on this Mac and what leaves, with the Privacy Policy and Terms. "Agree and continue" records consent (the same `ThambiPrivacy` version check as before). Skipped once the current version is agreed. |
| 4. Permissions | Microphone, Accessibility, Screen Recording and Screen Content, each with one line on why. Rows tick off live as macOS grants them; only the next one has an amber button. A ring on the stage fills as they are granted. Continue waits for all four. |
| 5. Thambi Cloud | Server (while the app has none built in) and access token. "Set up later" is allowed. |
| 6. Ready | The keys to hold, and Start Thambi, which starts the buddy and its first-time greeting. |

Layout: text on the left, a quiet stage on the right that shows what the step means. A progress bar of short segments sits at the top, with the current step long and amber. Back, a quiet secondary action and one amber primary sit at the bottom. Return presses the primary, except on Privacy and Ready, where agreeing and starting need a click.

Behaviour:

- "Finish later" on the permissions step, or closing the window, opens the study window. Setup is offered again on the next launch.
- macOS asks for a restart after Screen Recording. On the next launch, setup carries on at the permissions step.
- The menu bar panel keeps its own permission list and Start button, so a later revoke is still fixed from there. Both now use the same `ThambiPermission` type, and the same `ThambiCloud.saveSetup` for the token.
- Debug test runs (`-ThambiDebug…`) still go straight to the study window.

## Motion

`DS.Motion` in `DesignSystem.swift`. Movement explains a change and never decorates. Springs are damped so nothing bounces.

- `snappy` for presses and toggles, `settle` for a selection or ring moving, `page` for pages and steps, `reveal` for things arriving, and `fade` for all of them under Reduce Motion.
- `.dsArrival(order:)` fades and lifts a view in the first time it appears, rows one after another.
- Every button made with `WindowButtonStyle` sinks a little when pressed.
- The sidebar highlight slides to the chosen page.
- Pages fade in with a short lift when you switch.
- Onboarding steps slide in the direction you are going.

With Reduce Motion, everything fades instead and nothing travels or loops. The stage scenes hold still.

## References

Mobbin was used for ideas only. Nothing was copied: no layout, art or text. What was taken is a pattern, named here with the screens it came from.

- **Text on the left, a preview of the product on the right**, and a short segmented progress bar: Sana's onboarding ([flow](https://mobbin.com/flows/25b7b891-4e05-48de-8f71-5ef8fdc6b737?tab=screens&utm_source=claude&utm_medium=ai-assistant&utm_source_platform=mcp)).
- **A sample conversation that shows what the finished setup gives you**: Gorgias, setting up an AI agent ([flow](https://mobbin.com/flows/9e4f738f-d37b-4cb6-8334-0d34084fbd7f?tab=screens&utm_source=claude&utm_medium=ai-assistant&utm_source_platform=mcp)).
- **A calm, typographic hello with the mark beside it**: Claude's onboarding ([flow](https://mobbin.com/flows/0b72f658-84df-4d18-88e3-4255d758194f?tab=screens&utm_source=claude&utm_medium=ai-assistant&utm_source_platform=mcp)).
- **Each permission with one line on why it is needed**: Motion ([screen](https://mobbin.com/screens/0c8f5852-5996-4614-ad84-59b20aed9fcf?utm_source=claude&utm_medium=ai-assistant&utm_source_platform=mcp)) and Maze ([screen](https://mobbin.com/screens/8cf9682a-28ba-4659-9c3c-3424ed51af2e?utm_source=claude&utm_medium=ai-assistant&utm_source_platform=mcp)).

Everything is drawn with Thambi's own system: graphite, amber for you, blue for Thambi, SF Pro, and the mascot drawn in code.

## Pictures

`docs/media/onboarding/before`: the first run as it was, in the menu bar panel, and the consent sheet.
`docs/media/onboarding/after`: every step of the welcome window, light and dark.

Made with `GALLERY_ONLY=onboarding zsh scripts/capture-gallery.sh <Debug Thambi.app> <folder>`. The gallery draws everything at rest (`DS.Motion.picturesAreStill`), with two of the four permissions granted so both row looks show.

## Not checked

- The pictures are off-screen renders. The window was checked in the installed app only as far as noted in the commit.
- No real permission prompts were clicked through on a fresh macOS account.
