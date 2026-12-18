# Interface languages

Saved language IDs are stable: English (0), Simplified Chinese (1), Spanish (2), Brazilian Portuguese (3), French (4), German (5), Japanese (6), Czech (7), Traditional Chinese (8), Italian (9), Russian (10), and Korean (11).

Choose a language under Settings → Language. Preferences are saved on the device; the device language is used on first launch. Dates and numeric UI values use the selected locale. Stored identifiers, ISO dates, board names and client names are not translated.

`Assets/Resources/Localization/AdditionalLanguages.txt` and `Czech.txt` preserve the original translation tables. `ExtendedLanguages.txt` supplies additional keys, permission text, legacy bilingual labels and all four new language translations. It uses a key followed by the twelve language columns in persisted ID order. Blank cells inherit the established translation. Use literal `\n` for line breaks and preserve format placeholders such as `{0:F1}`.

All current English keys have localized entries or explicit neutral values. `Localization.Text` resolves legacy labels and formatted UI messages in the selected language. Entry, report, support and therapist profile resources include all twelve languages. Built-in object names use stable IDs in `CatalogObjects.txt`, with the original names still searchable. User-entered strings, server responses and existing report contents remain as written.

The reflection API currently accepts English and Chinese. Simplified and Traditional Chinese request Chinese reflections, and the other interface languages request English reflections.

The expanded translations were prepared using offline machine translation and reviewed for interface terminology, placeholders and high-visibility labels. Native-speaking therapists should review terminology and clinical copy before public release.

Japanese and Traditional Chinese use Noto Sans CJK JP and TC, from https://github.com/notofonts/noto-cjk, with UI glyph subsets and the full CJK fallback for user-entered text. Korean uses the full bundled CJK font. The SIL Open Font License is in `Assets/Resources/Fonts/NotoSansCJKjp-LICENSE.txt`.

Tests: `LocalizationLanguageTests` checks completeness, placeholders, persisted IDs, locale selection, font glyphs, report headings and searchable catalog names. `SettingsRowsTests` checks the language dropdown and settings entry points.
