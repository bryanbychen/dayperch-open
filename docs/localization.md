# Adding text to Dayperch

English is the source language. Dayperch currently includes English, Simplified Chinese, Japanese, Korean, French, German, Italian, Russian, Spanish (Spain), and Brazilian Portuguese.

1. Give each distinct meaning a stable key such as `Sync.LeadHelp`. Reuse a key only when meaning and context match. Add English and every supported locale; avoid joining translated fragments in code.
2. Text lives in `src/Dayperch.Core/Strings`. Shared modules start with a language-code map. Locale overlays in `Strings/Locales` are flat, and must not repeat keys already defined for that language in a shared module.
3. Use `DynamicResource` in WPF or `L.T` in code. Refresh generated text after a language change. Do not translate the user's data, filenames, links or calendar and task titles.
4. Preserve each composite argument's index and meaning, allow word order to change, and use regional date and number formats. Interface language does not change calendar time zones or the saved week start.
5. Embed a matching `docs/manual.<culture>.md` for each regional language. Keep ten plain-text Help sections with `##` headings; app Help is not a full Markdown renderer. An absent translation falls back to English at runtime, not to an empty control.

Run `tools/verify.ps1`. Check narrow main and widget windows, the wrong state as well as the success state, both themes, keyboard access, longer strings, and changes of language while the app is running. The catalog tests check coverage and composite arguments; native editorial review is still needed to judge phrasing.
