using System.Collections.Generic;
using UnityEngine;
namespace Sandplay.Core
{
    public static partial class Localization
    {
        private static Dictionary<string,string[]> _reportTranslations;
        private static bool TryGetReportTranslation(string key,out string value)
        {
            if(_reportTranslations==null)
            {
                _reportTranslations=new Dictionary<string,string[]>();
                var asset=Resources.Load<TextAsset>("Localization/ReportWorkspace");
                if(asset!=null)foreach(var row in asset.text.Split('\n'))
                {var columns=row.TrimEnd('\r').Split('|');if(columns.Length==SupportedLanguages.Length+1)_reportTranslations[columns[0]]=columns;}
            }
            value=null;if(!_reportTranslations.TryGetValue(key,out var text))return false;
            value=text[(int)_current+1];return true;
        }

        internal static string[] ReportTranslations(string key)
        {
            if(!TryGetReportTranslation(key,out _))return System.Array.Empty<string>();
            var row=_reportTranslations[key];
            var translations=new string[row.Length-1];
            System.Array.Copy(row,1,translations,0,translations.Length);
            return translations;
        }
    }
}
