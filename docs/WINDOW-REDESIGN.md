# Study window redesign

December 2026. The study window looked generated: a box around everything, a grey sentence under every title, icon tiles on cards, a busy sidebar and brown-orange buttons. This pass makes it calmer and more like a Mac app people already trust. Nothing about what Thambi sends, stores or costs changed.

## What changed

| Area | Before | After |
|---|---|---|
| Window | One flat background with a hairline after the sidebar | The page is a white sheet (near-black in dark mode), inset 8 points from the window on the sidebar material, so sidebar and chrome frame it |
| Page header | 24-point bold title with a grey sentence underneath | A 52-point toolbar: 15-point title with a short quiet note beside it, actions on the right |
| Primary button | Amber fill, brown in light mode | Ink (graphite in light, near-white in dark). Amber is kept for signals: a focused field, a due count, the step waiting for you |
| Secondary button | Grey fill | The page colour with a hairline and a one-pixel shadow, like a Mac push button |
| Sidebar | Nine pages in one list, Admin among them, a 4-button focus grid, the study mode explained in a sentence, Privacy and Terms links | Today, Ask, Library and Notes on top; a Study group (Practice, Plan, Skills, Friends); Subjects. Footer: one Focus row (a menu of lengths, the time left while running), the study mode picker, and one More menu with Usage, the data folder, Privacy Policy and Terms. A new-question button sits by the name |
| Counts | Monospaced, all grey | Plain digits; due cards and unread messages are amber, because they want the student |
| Today | "Today" header, a "Three steps" card, cards for Do next and This week | A greeting, the date, and a question box that asks and moves to Ask. Get started, Do next and This week are plain rows on hairlines |
| Practice | Five cards with icon tiles in a grid | Five rows on hairlines, the first one primary |
| Usage (was Admin) | Grey filled boxes | Hairline groups, reached from More |
| Cards in general | `dsCard` filled grey with a border | `dsCard` is a hairline with no fill; prefer rows |

## Motion

All of it uses `DS.Motion` and fades instead under Reduce Motion.

- Sidebar rows fade their hover in; the highlight still slides between pages.
- The study mode thumb slides to the chosen mode.
- The focus row cross-fades between at rest and running; the minutes count down with a numeric transition.
- Counts in the sidebar roll when they change.
- Today's greeting, question box and lists arrive one after another.
- On Ask, each new message rises in; the "Looking through your materials" line breathes gently while Thambi works; sources open and close smoothly; the question box's border and shadow ease in on focus.
- Practice rows arrive with a short lift.

## References

Mobbin was used for patterns only. Nothing was copied: no layout, art or text.

- **A greeting with the question box first on the home page**: Attio ([screen](https://mobbin.com/screens/4adb35f8-087c-4123-90f1-da4620dbe159?utm_source=claude&utm_medium=ai-assistant&utm_source_platform=mcp)).
- **A dense sidebar with small grey group headings**: Superlist ([screen](https://mobbin.com/screens/dac73c81-3946-4efa-83f6-c15ca204c7ff?utm_source=claude&utm_medium=ai-assistant&utm_source_platform=mcp)) and Todoist ([screen](https://mobbin.com/screens/a2aac87b-a8a7-40c7-8592-2a8f1357c5b9?utm_source=claude&utm_medium=ai-assistant&utm_source_platform=mcp)).
- **Content on an inset sheet over the sidebar colour, settings out of the main list**: Dropbox Dash ([screen](https://mobbin.com/screens/f4ca9d48-c17a-40e5-98a2-f3a293483967?utm_source=claude&utm_medium=ai-assistant&utm_source_platform=mcp)) and Sana ([screen](https://mobbin.com/screens/55c17b8e-0354-4fb0-81f2-bd2b829afd50?utm_source=claude&utm_medium=ai-assistant&utm_source_platform=mcp)).
- **Plain lists with hairlines instead of cards**: Rox ([screen](https://mobbin.com/screens/62b4d10c-498e-49eb-bf78-3b944290f407?utm_source=claude&utm_medium=ai-assistant&utm_source_platform=mcp)) and Fireflies ([screen](https://mobbin.com/screens/6d457725-4850-44d2-b100-060adc93fab9?utm_source=claude&utm_medium=ai-assistant&utm_source_platform=mcp)).
- **Sources listed under the answer, compact and numbered**: ChatGPT ([screen](https://mobbin.com/screens/73833b79-1dd5-4354-8fc4-a2e99c33a75e?utm_source=claude&utm_medium=ai-assistant&utm_source_platform=mcp)) and Cohere ([screen](https://mobbin.com/screens/b438f172-95b4-4b67-a851-4f02f3ada1e9?utm_source=claude&utm_medium=ai-assistant&utm_source_platform=mcp)).
- **A quiet note-taking surface**: Evernote ([screen](https://mobbin.com/screens/7490b881-151e-4aed-abb8-718c04986d1c?utm_source=claude&utm_medium=ai-assistant&utm_source_platform=mcp)).

Everything is drawn with Thambi's own system in `DesignSystem.swift`: graphite, amber for you, blue for Thambi, SF Pro, and the mascot drawn in code.

## Pictures

`docs/media/window-redesign/before` and `after`: every page in light and dark, from the gallery (`GALLERY_ONLY=window- zsh scripts/capture-gallery.sh <Debug Thambi.app> <folder>`). The Admin page is `window-admin` before and `window-usage` after.

## Not checked

- The pictures are off-screen renders, where the sidebar material draws as flat grey. In the app it is translucent.
- Motion was built to the rules above but only seen in still pictures, not watched in the running app.
- No VoiceOver pass on the new sidebar menus.
