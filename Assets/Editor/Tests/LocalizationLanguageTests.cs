using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using Sandplay.Core;

namespace Sandplay.Tests
{
    public class LocalizationLanguageTests
    {
        private const BindingFlags Static = BindingFlags.Static | BindingFlags.NonPublic;
        private int saved;
        private bool hadSaved, initialized;
        private Language previous;
        [SetUp]
        public void SetUp()
        {
            hadSaved=PlayerPrefs.HasKey("sandplay_lang");saved=PlayerPrefs.GetInt("sandplay_lang");
            previous=(Language)typeof(Localization).GetField("_current",Static).GetValue(null);
            initialized=(bool)typeof(Localization).GetField("_initialized",Static).GetValue(null);
        }
        [TearDown]
        public void TearDown()
        {
            if(hadSaved)PlayerPrefs.SetInt("sandplay_lang",saved);else PlayerPrefs.DeleteKey("sandplay_lang");
            PlayerPrefs.Save();
            typeof(Localization).GetField("_current",Static).SetValue(null,previous);
            typeof(Localization).GetField("_initialized",Static).SetValue(null,initialized);
        }
        private static string Placeholders(string s) => string.Join(",",Regex.Matches(s,@"\{\d+(?::[^}]+)?\}").Cast<Match>().Select(m=>m.Value).OrderBy(v=>v));

        [Test]
        public void SessionRecoveryStringsUseTheSelectedLanguage()
        {
            var translations = Resources.Load<TextAsset>("Localization/EntryWorkspace").text.Split('\n')
                .Where(line => line.StartsWith("recovery.", StringComparison.Ordinal))
                .Select(line => line.TrimEnd('\r').Split('|')).ToArray();
            Assert.That(translations.Select(row => row[0]), Does.Contain("recovery.end"));
            foreach (var language in Localization.SupportedLanguages)
            {
                Localization.SetLanguage(language);
                foreach (var row in translations)
                    Assert.That(Localization.Get(row[0]), Is.EqualTo(row[(int)language + 1]), $"{language}: {row[0]}");
            }
        }

        [Test]
        public void AllLanguages_CoverEveryEnglishKeyAndPreserveFormats()
        {
            var english=(Dictionary<string,string>)typeof(Localization).GetField("_en",Static).GetValue(null);
            foreach(var language in Localization.SupportedLanguages)
            {
                var table=(Dictionary<string,string>)typeof(Localization).GetMethod("Table",Static).Invoke(null,new object[]{language});
                foreach(var pair in english)
                {
                    Assert.IsTrue(table.ContainsKey(pair.Key),language+" missing "+pair.Key);
                    Assert.AreEqual(Placeholders(pair.Value),Placeholders(table[pair.Key]),language+" "+pair.Key);
                    Assert.DoesNotThrow(()=>string.Format(table[pair.Key],12.5,2,3),language+" "+pair.Key);
                }
            }
        }
        [Test]
        public void ReportTemplateUsesTheSelectedLanguage()
        {
            var reportWords = new[]
            {
                "Observed events", "观察记录", "Hechos observados", "Eventos observados",
                "Faits observés", "Beobachtungen", "観察した出来事", "Pozorované události",
                "觀察記錄", "Eventi osservati", "Наблюдаемые события", "관찰된 사건",
            };
            foreach (var language in Localization.SupportedLanguages)
            {
                Localization.SetLanguage(language);
                var headings = Sandplay.Data.RichReportDocument.LocalizedTemplateHeadings();
                Assert.That(headings.Select(heading => heading.key),
                    Is.EqualTo(new[] { "report.observations", "report.client_voice", "report.next_steps" }));
                Assert.AreEqual(reportWords[(int)language], headings[0].title);
                var html = System.Net.WebUtility.HtmlDecode(Sandplay.Data.RichReportDocument.PublicHtml(null));
                foreach (var heading in headings)
                {
                    Assert.That(heading.translations, Does.Contain(heading.title));
                    StringAssert.Contains($"<h2 data-report-section=\"{heading.key}\">{heading.title}</h2>", html);
                }
                Assert.AreNotEqual("report.snip", Localization.Get("report.snip"));
            }
            Assert.IsNotNull(Resources.Load<Texture2D>("UI/report-snip"));
        }
        [Test]
        public void TranslationResource_HasValidColumnsAndUniqueKeys()
        {
            var resource=Resources.Load<TextAsset>("Localization/AdditionalLanguages");Assert.NotNull(resource);
            var keys=new HashSet<string>();
            foreach(var line in resource.text.Split('\n').Where(l=>!string.IsNullOrWhiteSpace(l)&&!l.StartsWith("#")))
            {
                var parts=line.TrimEnd('\r').Split('|');Assert.AreEqual(6,parts.Length,line);
                Assert.IsTrue(keys.Add(parts[0]),"Duplicate "+parts[0]);
                if(parts[0]!="net.viewers_s") foreach(var value in parts.Skip(1))Assert.IsNotEmpty(value,parts[0]);
            }
        }
        [Test]
        public void EveryLanguage_PersistsAndReloadsWithoutChangingExistingIds()
        {
            Assert.AreEqual(0,(int)Language.English);Assert.AreEqual(1,(int)Language.Chinese);
            foreach(var language in Localization.SupportedLanguages)
            {
                typeof(Localization).GetField("_current",Static).SetValue(null,(Language)(-1));
                Localization.SetLanguage(language);
                typeof(Localization).GetField("_initialized",Static).SetValue(null,false);
                Localization.AutoDetect();Assert.AreEqual(language,Localization.Current);
                Assert.IsNotEmpty(Localization.Culture.Name);
            }
        }
        [Test]
        public void AutoDetectionAndBrazilianCulture_MapCorrectly()
        {
            Assert.AreEqual(Language.PortugueseBrazil,Localization.FromSystemLanguage(SystemLanguage.Portuguese));
            Assert.AreEqual(Language.Japanese,Localization.FromSystemLanguage(SystemLanguage.Japanese));
            Assert.AreEqual(Language.TraditionalChinese,Localization.FromSystemLanguage(SystemLanguage.ChineseTraditional));
            Assert.AreEqual(Language.Italian,Localization.FromSystemLanguage(SystemLanguage.Italian));
            Assert.AreEqual(Language.Russian,Localization.FromSystemLanguage(SystemLanguage.Russian));
            Assert.AreEqual(Language.Korean,Localization.FromSystemLanguage(SystemLanguage.Korean));
            Assert.AreEqual(Language.English,Localization.FromSystemLanguage(SystemLanguage.Unknown));
            Localization.SetLanguage(Language.PortugueseBrazil);
            Assert.AreEqual("pt-BR",Localization.Culture.Name);
            StringAssert.Contains(",",Localization.Get("hud.radius",1.5));
        }
        [Test]
        public void Czech_DetectsFormatsAndSurvivesOtherLanguageLoads()
        {
            Assert.AreEqual(6, (int)Language.Japanese);
            Assert.AreEqual(7, (int)Language.Czech);
            Assert.AreEqual(Language.Czech, Localization.FromSystemLanguage(SystemLanguage.Czech));
            Assert.AreEqual("Čeština", Localization.NativeLanguageNames[Array.IndexOf(Localization.SupportedLanguages, Language.Czech)]);
            Localization.SetLanguage(Language.Czech);
            Assert.AreEqual("cs", Localization.LanguageCode);
            Assert.AreEqual("cs-CZ", Localization.Culture.Name);
            Assert.AreEqual("Poloměr: 1,5", Localization.Get("hud.radius", 1.5));
            Assert.AreEqual("Knihovna objektů", Localization.Text("Object library", "对象库"));
            foreach (var language in Localization.SupportedLanguages)
                typeof(Localization).GetMethod("Table", Static).Invoke(null, new object[] { language });
            Assert.AreEqual("Nastavení", Localization.Get("settings.title"));
            Assert.AreEqual("Vše", SceneBootstrapper.CatalogCategoryLabel(null));
            Assert.AreEqual("Zvířata", SceneBootstrapper.CatalogCategoryLabel("animals"));
            Assert.IsTrue(SceneBootstrapper.CatalogMatchesSearch(new Sandplay.Objects.NetworkCatalogItem
                { display_name = "Tree", category = "nature" }, "příroda"));
        }
        [Test]
        public void ChineseCatalogLocalizesEveryBundledObjectAndKeepsOriginalNamesSearchable()
        {
            var items = Sandplay.Objects.SmartLinearCatalog.WithDefaults(Sandplay.Objects.BundledCatalog.Items);
            Localization.SetLanguage(Language.Chinese);
            foreach (var item in items)
            {
                string localized = Localization.CatalogObjectName(item.id, item.display_name);
                Assert.That(localized, Does.Match(@"[\u3400-\u9fff]"), item.display_name);
                Assert.IsTrue(SceneBootstrapper.CatalogMatchesSearch(item, localized), item.display_name);
                Assert.IsTrue(SceneBootstrapper.CatalogMatchesSearch(item, item.display_name), item.display_name);
            }
            foreach (var category in items.Select(item => item.category).Distinct().Concat(new[] { "custom", "general" }))
                Assert.That(SceneBootstrapper.CatalogCategoryLabel(category), Does.Match(@"[\u3400-\u9fff]"), category);

            Assert.AreEqual("My uploaded object", Localization.CatalogObjectName("custom-id", "My uploaded object"));
            Localization.SetLanguage(Language.English);
            foreach (var item in items)
                Assert.AreEqual(item.display_name, Localization.CatalogObjectName(item.id, item.display_name));
        }

        [Test]
        public void CzechResource_CoversLegacyKeysAndHasUniqueValidRows()
        {
            var resource = Resources.Load<TextAsset>("Localization/Czech");
            Assert.NotNull(resource);
            var keys = new HashSet<string>();
            foreach (var line in resource.text.Split('\n').Where(l => !string.IsNullOrWhiteSpace(l) && !l.StartsWith("#")))
            {
                var parts = line.TrimEnd('\r').Split('|');
                Assert.AreEqual(2, parts.Length, line);
                Assert.IsTrue(keys.Add(parts[0]), "Duplicate " + parts[0]);
                if (parts[0] != "net.viewers_s") Assert.IsNotEmpty(parts[1], parts[0]);
                if (parts[0].StartsWith("text:"))
                    Assert.AreEqual(Placeholders(parts[0].Substring(5)), Placeholders(parts[1]), parts[0]);
            }
            foreach (var line in Resources.Load<TextAsset>("Localization/AdditionalLanguages").text.Split('\n'))
                if (line.StartsWith("text:")) Assert.IsTrue(keys.Contains(line.Split('|')[0]), line);
        }
        [Test]
        public void CzechFont_CoversAccentsThroughTheActualUiFallback()
        {
            Localization.SetLanguage(Language.Czech);
            var font = (TMPro.TMP_FontAsset)typeof(SceneBootstrapper).GetMethod("GetUIFont", Static).Invoke(null, null);
            Assert.NotNull(font);
            var source = Resources.Load<Font>("Fonts/LiberationSans");
            Assert.NotNull(source);
            foreach (var character in "áčďéěíňóřšťúůýžÁČĎÉĚÍŇÓŘŠŤÚŮÝŽ")
            {
                Assert.IsTrue(source.HasCharacter(character), "Missing source glyph " + character);
                Assert.IsTrue(font.HasCharacter(character, true, true), "Missing UI glyph " + character);
            }
        }
        [Test]
        public void JapaneseFont_IsBundledAndCoversInterfaceGlyphs()
        {
            var source=Resources.Load<Font>("Fonts/NotoSansCJKjp-Regular");Assert.NotNull(source);
            var table=(Dictionary<string,string>)typeof(Localization).GetMethod("Table",Static).Invoke(null,new object[]{Language.Japanese});
            foreach(var character in string.Concat(table.Values).Distinct().Where(c=>c>=0x3000&&!char.IsSurrogate(c)))
                Assert.IsTrue(source.HasCharacter(character),"Missing Japanese glyph "+character);
        }

        [TestCase(Language.TraditionalChinese, "zh-Hant", "繁體中文", "靜謐花園", "重新傳送")]
        [TestCase(Language.Italian, "it", "Italiano", "Giardino tranquillo", "Invia di nuovo il codice")]
        [TestCase(Language.Russian, "ru", "Русский", "Тихий сад", "Отправить код повторно")]
        [TestCase(Language.Korean, "ko", "한국어", "고요한 정원", "코드 다시 보내기")]
        public void NewLanguageLocalizesLegacyLabelsAndEnvironmentChoices(Language language,
            string code, string nativeName, string garden, string resend)
        {
            Localization.SetLanguage(language);
            Assert.AreEqual(code, Localization.LanguageCode);
            Assert.AreEqual(nativeName, Localization.NativeLanguageNames[(int)language]);
            Assert.AreEqual(garden, Localization.Get("environment.garden"));
            Assert.AreEqual(resend, FriendsClient.Text("Resend code", "重新发送"));
            var font = (TMPro.TMP_FontAsset)typeof(SceneBootstrapper).GetMethod("GetUIFont", Static).Invoke(null, null);
            foreach (var character in nativeName + garden + resend)
                Assert.IsTrue(font.HasCharacter(character, true, true), $"{language}: missing glyph {character}");
        }

        [Test]
        public void CatalogNamesAreAvailableInEveryLanguage()
        {
            var items = Sandplay.Objects.SmartLinearCatalog.WithDefaults(Sandplay.Objects.BundledCatalog.Items);
            foreach (var language in Localization.SupportedLanguages)
            {
                Localization.SetLanguage(language);
                foreach (var item in items)
                {
                    var name = Localization.CatalogObjectName(item.id, item.display_name);
                    Assert.IsNotEmpty(name, $"{language}: {item.display_name}");
                    Assert.IsTrue(SceneBootstrapper.CatalogMatchesSearch(item, name), $"{language}: {item.display_name}");
                }
            }
        }
    }
}
