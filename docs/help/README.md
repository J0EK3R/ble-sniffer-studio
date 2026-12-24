# Help topics (authoring rules)

The in-app help is made of the Markdown files below this folder. They are embedded into `BleSnifferStudio.UI.dll`, so the help works
offline in the browser UI and in the Windows app, and they read fine on GitHub as well.

```
docs/help/<language>/<topic>/README.md      language: en, de; topic: one or more folders, for example pages/live
```

The topic path is also the address in the app (`/help/pages/live`).

## Rules

- **Both languages.** Every topic exists in `en` and `de` with the same path. German addresses the reader with "du", with real umlauts.
  The UI exists in English and German, so the German pages name pages, buttons and settings as they appear in the German UI
  (the German pages written before the language setting still quote some English labels; correct them when you touch a page).
- **Template.** `# Title`, two to four sentences on what the page or topic is for, then steps ("What you can do"), "Good to know"
  and "Related". Short and concrete. Write only what the program does; check labels and keys against the code.
- **Links between topics** are relative links to the `README.md` of the other topic, as GitHub resolves them: from `settings/token`
  to MQTT is `../mqtt/README.md`. Anchors (`#...`), queries and absolute paths are not allowed.
- **External links** only `http` / `https` and only the addresses on the list in `HelpResourceTests` (they open in a new tab).
- **No images, no raw HTML** (HTML is shown as text), no vendor material, no private host names or addresses, no tokens.
- A page needs a topic named in `HelpContext` (`pages/...`), a Settings topic needs one under `settings/...`.

## Adding a topic

1. Add the file in both languages.
2. Link it from the right overview topic (`index`, `pages/settings` or `troubleshooting/index`) and from related topics.
3. If it belongs to a page or topic, add it to `HelpContext`.
4. Add the path to the list in `HelpResourceTests`. `dotnet test` then checks that both languages have the same topics, that every
   link resolves, that everything is reachable from `index` and that the text has nothing forbidden in it.
