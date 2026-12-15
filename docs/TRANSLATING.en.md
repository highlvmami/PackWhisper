# Translating

The interface is available in Turkish, English, German and Spanish. German and Spanish are AI-assisted machine translations in this first version and have not been reviewed by people; some sentences may be wrong or sound odd. Anyone who wants to fix them has our thanks.

## How to contribute
1. The texts are in `content/i18n/de.json` and `content/i18n/es.json`. The keys are the same as in `content/i18n/en.json`.
2. To fix a sentence, change its value. Leave placeholders in curly braces, such as `{name}`, exactly as they are.
3. If a key is missing from the file, the app shows the English text. Adding the missing sentence is enough.
4. `npm test` (in the frontend folder) checks the keys and placeholders of every language.
5. Send the change as a pull request; a short description is enough.

To add a new language, copy `en.json` and translate it, then add the language to `AppSettings.SupportedLanguages`, to the `LANGUAGES` and `LOCALES` tables in `frontend/src/i18n.ts` and to the language list in the settings dialog.

## Scope
Translated: menus, buttons, error messages, analysis and lab texts, tools, the report. Not translated yet (shown in English while German or Spanish is selected): the "What does this mean?" explanations, lessons, quiz questions, the glossary and the setup wizard.
