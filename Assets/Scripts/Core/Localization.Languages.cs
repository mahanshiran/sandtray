using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Sandplay.Core
{
    public static partial class Localization
    {
        public static readonly Language[] SupportedLanguages = { Language.English, Language.Chinese, Language.Spanish,
            Language.PortugueseBrazil, Language.French, Language.German, Language.Japanese, Language.Czech,
            Language.TraditionalChinese, Language.Italian, Language.Russian, Language.Korean };
        public static readonly string[] NativeLanguageNames = { "English", "简体中文", "Español", "Português (Brasil)",
            "Français", "Deutsch", "日本語", "Čeština", "繁體中文", "Italiano", "Русский", "한국어" };
        private static readonly string[] Codes = { "en", "zh", "es", "pt-BR", "fr", "de", "ja", "cs", "zh-Hant", "it", "ru", "ko" };
        private static readonly string[] Cultures = { "en-US", "zh-CN", "es-ES", "pt-BR", "fr-FR", "de-DE",
            "ja-JP", "cs-CZ", "zh-TW", "it-IT", "ru-RU", "ko-KR" };
        public static string LanguageCode => Codes[(int)Current];
        public static CultureInfo Culture => CultureInfo.GetCultureInfo(Cultures[(int)Current]);
        public static bool UsesChinese => Current == Language.Chinese || Current == Language.TraditionalChinese;
        private static readonly Dictionary<Language, Dictionary<string,string>> Translations = new Dictionary<Language, Dictionary<string,string>>();
        private static Dictionary<string, string[]> _entryTranslations;

        private static bool TryGetEntryTranslation(string key, out string value)
        {
            if (_entryTranslations == null)
            {
                _entryTranslations = new Dictionary<string, string[]>(StringComparer.Ordinal);
                var source = Resources.Load<TextAsset>("Localization/EntryWorkspace");
                if (source != null)
                {
                    foreach (string row in source.text.Split('\n'))
                    {
                        string[] columns = row.TrimEnd('\r').Split('|');
                        if (columns.Length == SupportedLanguages.Length + 1)
                            _entryTranslations[columns[0]] = columns;
                    }
                }
            }
            value = _entryTranslations.TryGetValue(key, out var texts) ? texts[(int)_current + 1] : null;
            return value != null;
        }

        public static Language FromSystemLanguage(SystemLanguage language)
        {
            switch (language)
            {
                case SystemLanguage.Chinese:
                case SystemLanguage.ChineseSimplified: return Language.Chinese;
                case SystemLanguage.ChineseTraditional: return Language.TraditionalChinese;
                case SystemLanguage.Spanish: return Language.Spanish;
                case SystemLanguage.Portuguese: return Language.PortugueseBrazil;
                case SystemLanguage.French: return Language.French;
                case SystemLanguage.German: return Language.German;
                case SystemLanguage.Japanese: return Language.Japanese;
                case SystemLanguage.Czech: return Language.Czech;
                case SystemLanguage.Italian: return Language.Italian;
                case SystemLanguage.Russian: return Language.Russian;
                case SystemLanguage.Korean: return Language.Korean;
                default: return Language.English;
            }
        }

        private static Dictionary<string,string> Table(Language language)
        {
            if (language == Language.English) return _en;
            if (language == Language.Chinese) return _zh;
            if (Translations.TryGetValue(language, out var table)) return table;
            if ((int)language >= (int)Language.TraditionalChinese)
            {
                table = new Dictionary<string, string>();
                AddExtendedTranslations(language, table);
                Translations[language] = table;
                return table;
            }
            if (language == Language.Czech)
            {
                table = new Dictionary<string, string>();
                var czech = Resources.Load<TextAsset>("Localization/Czech");
                if (czech != null)
                    foreach (var raw in czech.text.Split('\n'))
                    {
                        var line = raw.TrimEnd('\r');
                        if (string.IsNullOrWhiteSpace(line) || line.StartsWith("#")) continue;
                        var cells = line.Split('|');
                        if (cells.Length != 2) { Debug.LogError("Invalid Czech localization row: " + cells[0]); continue; }
                        table[cells[0]] = cells[1].Replace("\\n", "\n");
                    }
                AddExtendedTranslations(language, table);
                Translations[language] = table;
                return table;
            }
            // UTF-8, pipe-separated columns: key | es | pt-BR | fr | de | ja.
            // Newlines inside a value are escaped; placeholders retain their C# format.
            var resource = Resources.Load<TextAsset>("Localization/AdditionalLanguages");
            for (int i=2;i<=6;i++) Translations[SupportedLanguages[i]] = new Dictionary<string,string>();
            if (resource != null)
                foreach (var raw in resource.text.Split('\n'))
                {
                    string line=raw.TrimEnd('\r');
                    if (string.IsNullOrWhiteSpace(line) || line.StartsWith("#")) continue;
                    var cells=line.Split('|');
                    if (cells.Length != 6) { Debug.LogError("Invalid localization row: " + cells[0]); continue; }
                    for(int i=1;i<6;i++) Translations[SupportedLanguages[i+1]][cells[0]]=cells[i].Replace("\\n", "\n");
                }
            // Language-neutral product names, symbols and example values.
            foreach (var target in new[] { Language.Spanish, Language.PortugueseBrazil, Language.French, Language.German, Language.Japanese })
            {
                var values = Translations[target];
                foreach (var key in new[] { "sub.pro_badge", "sub.subscribed_badge", "sub.paywall_title", "menu.title", "replays.vip_locked",
                    "action.vertical", "action.rotate", "action.resize", "action.delete", "settings.close", "credits.source", "credits.license",
                    "reports.pdf", "size.standard_desc", "size.medium_desc", "join.placeholder_code", "join.placeholder_ip" }) values[key]=_en[key];
                AddExtendedTranslations(target, values);
            }
            return Translations[language];
        }

        private static Dictionary<string, string[]> _extendedTranslations;

        // Supplemental rows cover legacy bilingual labels, permissions and newer interface keys.
        // Empty cells retain the existing translation for an established locale.
        private static void AddExtendedTranslations(Language language, Dictionary<string, string> table)
        {
            if (_extendedTranslations == null)
            {
                _extendedTranslations = new Dictionary<string, string[]>(StringComparer.Ordinal);
                var resource = Resources.Load<TextAsset>("Localization/ExtendedLanguages");
                if (resource != null)
                {
                    foreach (var raw in resource.text.Split('\n'))
                    {
                        if (string.IsNullOrWhiteSpace(raw) || raw.StartsWith("#")) continue;
                        var cells = raw.TrimEnd('\r').Split('|');
                        if (cells.Length == SupportedLanguages.Length + 1)
                            _extendedTranslations[cells[0].Replace("\\n", "\n")] = cells;
                    }
                    Resources.UnloadAsset(resource);
                }
            }
            foreach (var pair in _extendedTranslations)
            {
                var value = pair.Value[(int)language + 1];
                if (!string.IsNullOrEmpty(value) || pair.Key == "net.viewers_s")
                    table[pair.Key] = value.Replace("\\n", "\n");
            }
        }

        // Transitional support for older UI components using inline English/Chinese pairs.
        public static string Text(string english, string chinese)
        {
            if (!_initialized) AutoDetect();
            if (Current == Language.Chinese) return chinese;
            if (Current == Language.English) return english;
            if (Table(Current).TryGetValue("text:" + english, out var translated)) return translated;
            foreach(var pair in _en) if(pair.Value == english) return Get(pair.Key);
            return english;
        }

        public static string Text(string english, string chinese, params object[] args)
        {
            return string.Format(Culture, Text(english, chinese), args);
        }
    }
}
