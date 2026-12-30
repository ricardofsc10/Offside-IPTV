# Contributing

Bug reports and ideas are welcome: see [Reporting a problem](README.md#reporting-a-problem).

## Translating the app

The app's texts live in `app/src/main/res/values/strings.xml` (English). Each other language has a
copy in its own folder, named after the language code:

| Folder | Language |
| --- | --- |
| `values` | English |
| `values-pt` | Portuguese (Portugal) |
| `values-ar` | Arabic |

To add a language:

1. Copy `app/src/main/res/values/strings.xml` into a new folder `values-xx`, where `xx` is the
   [ISO 639-1 code](https://en.wikipedia.org/wiki/List_of_ISO_639_language_codes) of the language,
   for example `values-es` for Spanish. For a regional variant, add the region: `values-pt-rBR`.
2. Translate the text between the tags. Keep the `name="…"` attributes as they are.
3. Delete the lines marked `translatable="false"`: they stay the same in every language.
4. Keep the placeholders such as `%1$s`, `%1$d` and `%d`. They are replaced by numbers or names.
5. For `<plurals>`, use the quantities your language needs (`zero`, `one`, `two`, `few`, `many`,
   `other`). The [CLDR plural rules](https://www.unicode.org/cldr/charts/latest/supplemental/language_plural_rules.html)
   list them for each language.

The language appears in **Settings → Language** by itself, under its own name. No code changes
are needed. Right-to-left languages such as Arabic or Hebrew get a mirrored layout automatically.

The Windows version (`windows/`) uses the same files. For it to show a new language, add two lines
to `windows/src/Offside.Core/Offside.Core.csproj`, next to the ones for `pt` and `ar`. The second
one points to `windows/strings/values-xx/strings.xml`, a copy of `windows/strings/values/strings.xml`
translated the same way: it only has the texts that change on a PC, like the keys.

The Samsung TV version (`tizen/`) has its own short list of texts, in `tizen/src/strings.js`.

Open a pull request with the new file. If you don't use Git, email the translated file to
[offsideiptv@gmail.com](mailto:offsideiptv@gmail.com).

### Reviewing a translation

The Arabic translation is a first version and needs review by a native speaker. Corrections to any
language are welcome in the same way.
