// Each mod has its own copy of this file, built into its own DLL with its own lang/ tables: no mod depends on another.
// The copies start identical (only the namespace differs) so a fix is easy to repeat; they are not linked.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using UnityEngine;

namespace RouteOptimizer
{
    /// <summary>
    /// Text in the game's language. Every DSP language is covered: English and Simplified Chinese are written in the code
    /// (<c>L.T("English", "中文")</c>); French, German, Japanese, Korean, Spanish and Russian come from the embedded tables
    /// <c>lang/&lt;code&gt;.txt</c>, keyed by the English text. Anything missing falls back to English.
    ///
    /// Interpolated text (<c>L.T($"{n} ships", $"{n} 艘")</c>) is looked up by its template: the English holes become
    /// {0}, {1}... in order (with their format, e.g. {0:0.0}), and a translation uses the same numbers.
    ///
    /// Everything but English was written by an AI language model, best effort (<see cref="Note"/>).
    /// </summary>
    internal static class L
    {
        public enum Lang { English, Chinese, French, German, Japanese, Korean, Spanish, Russian }

        private static readonly Dictionary<int, Lang> ByLcid = new Dictionary<int, Lang>
        {
            { 1033, Lang.English }, { 2052, Lang.Chinese }, { 1036, Lang.French }, { 1031, Lang.German },
            { 1041, Lang.Japanese }, { 1042, Lang.Korean }, { 3082, Lang.Spanish }, { 1049, Lang.Russian },
        };

        private static readonly string[] Codes = { "en", "zh", "fr", "de", "ja", "ko", "es", "ru" };

        /// <summary>The game's language (English before the game's localization is loaded, or for any other language).</summary>
        public static Lang Current
        {
            get
            {
                try
                {
                    return ByLcid.TryGetValue(Localization.CurrentLanguageLCID, out Lang l) ? l : Lang.English;
                }
                catch
                {
                    return Lang.English;
                }
            }
        }

        public static bool Zh => Current == Lang.Chinese;

        /// <summary>Plain text.</summary>
        public static string T(string en, string zh)
        {
            Lang l = Current;
            if (l == Lang.English) return en;
            if (l == Lang.Chinese) return zh;
            return Table(l).TryGetValue(Key(en), out string t) ? t : en;
        }

        /// <summary>Interpolated text: looked up by the English template.</summary>
        public static string T(Template en, Template zh)
        {
            Lang l = Current;
            if (l == Lang.English) return en.Text();
            if (l == Lang.Chinese) return zh.Text();
            if (Table(l).TryGetValue(Key(en.Format), out string t))
            {
                try
                {
                    return string.Format(CultureInfo.CurrentCulture, t, en.Args);
                }
                catch (FormatException)
                {
                    // a broken translation: English rather than nothing
                }
            }
            return en.Text();
        }

        /// <summary>The "written by an AI language model, best effort" note for the current language ("" in English).
        /// Short: for the foot of a window or the end of a tooltip.</summary>
        public static string Note
        {
            get
            {
                switch (Current)
                {
                    case Lang.Chinese: return "中文由 AI 语言模型生成，尽力而为。";
                    case Lang.French: return "Traduction française générée par un modèle de langage IA, au mieux.";
                    case Lang.German: return "Deutsche Übersetzung von einem KI-Sprachmodell erstellt, nach bestem Bemühen.";
                    case Lang.Japanese: return "日本語は AI 言語モデルによる翻訳です（ベストエフォート）。";
                    case Lang.Korean: return "한국어는 AI 언어 모델이 번역했습니다(최선을 다한 번역).";
                    case Lang.Spanish: return "Traducción al español generada por un modelo de lenguaje de IA, lo mejor posible.";
                    case Lang.Russian: return "Русский перевод сделан языковой моделью ИИ, насколько это возможно.";
                    default: return "";
                }
            }
        }

        private static GUIStyle noteStyle;
        private static int noteFor = -1;

        /// <summary>The note as a small, dim line (for the foot of a window). Draws nothing in English.</summary>
        public static void DrawNote()
        {
            string n = Note;
            if (n.Length == 0) return;
            int size = Mathf.Max(9, GUI.skin.label.fontSize - 3);
            if (noteStyle == null || noteFor != size)
            {
                noteStyle = new GUIStyle(GUI.skin.label) { fontSize = size, wordWrap = true, fontStyle = FontStyle.Italic };
                noteStyle.normal.textColor = new Color(0.72f, 0.72f, 0.72f, 0.85f);
                noteFor = size;
            }
            GUILayout.Label(n, noteStyle);
        }

        // ---- tables ----

        private static readonly Dictionary<Lang, Dictionary<string, string>> tables = new Dictionary<Lang, Dictionary<string, string>>();

        /// <summary>Keys ignore the difference between "\r\n" and "\n".</summary>
        private static string Key(string en) => en.Replace("\r\n", "\n");

        private static Dictionary<string, string> Table(Lang l)
        {
            lock (tables)
            {
                if (tables.TryGetValue(l, out Dictionary<string, string> t)) return t;
                t = new Dictionary<string, string>();
                tables[l] = t;
                try
                {
                    Assembly asm = typeof(L).Assembly;
                    string suffix = ".lang." + Codes[(int)l] + ".txt";
                    foreach (string name in asm.GetManifestResourceNames())
                    {
                        if (!name.EndsWith(suffix, StringComparison.Ordinal)) continue;
                        using (Stream s = asm.GetManifestResourceStream(name))
                        using (var r = new StreamReader(s, Encoding.UTF8))
                        {
                            Parse(r.ReadToEnd(), t);
                        }
                    }
                }
                catch
                {
                    // no table: English
                }
                return t;
            }
        }

        /// <summary>The table format: blocks of "en: English" then "tr: translation"; \n inside a line is a line break,
        /// \\ a backslash. Lines starting with # are comments.</summary>
        internal static void Parse(string text, Dictionary<string, string> into)
        {
            string en = null;
            foreach (string raw in text.Split('\n'))
            {
                string line = raw.TrimEnd('\r');
                if (line.StartsWith("en: ", StringComparison.Ordinal)) en = Unescape(line.Substring(4));
                else if (line.StartsWith("tr: ", StringComparison.Ordinal) && en != null)
                {
                    string tr = Unescape(line.Substring(4));
                    if (tr.Length > 0) into[en] = tr;
                    en = null;
                }
            }
        }

        private static string Unescape(string s)
        {
            if (s.IndexOf('\\') < 0) return s;
            var sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] == '\\' && i + 1 < s.Length)
                {
                    char c = s[++i];
                    sb.Append(c == 'n' ? '\n' : c == 't' ? '\t' : c);
                }
                else sb.Append(s[i]);
            }
            return sb.ToString();
        }

        /// <summary>An interpolated string kept as its template ("{0} ships") and values, so it can be looked up.</summary>
        [InterpolatedStringHandler]
        public struct Template
        {
            private readonly StringBuilder format;
            private readonly List<object> args;

            public Template(int literalLength, int formattedCount)
            {
                format = new StringBuilder(literalLength + formattedCount * 4);
                args = new List<object>(formattedCount);
            }

            public void AppendLiteral(string s) => format.Append(s.Replace("{", "{{").Replace("}", "}}"));

            public void AppendFormatted<T>(T value) => AppendFormatted(value, 0, null);

            public void AppendFormatted<T>(T value, string format) => AppendFormatted(value, 0, format);

            public void AppendFormatted<T>(T value, int alignment) => AppendFormatted(value, alignment, null);

            public void AppendFormatted<T>(T value, int alignment, string format)
            {
                this.format.Append('{').Append(args.Count.ToString(CultureInfo.InvariantCulture));
                if (alignment != 0) this.format.Append(',').Append(alignment.ToString(CultureInfo.InvariantCulture));
                if (format != null) this.format.Append(':').Append(format);
                this.format.Append('}');
                args.Add(value);
            }

            public string Format => format?.ToString() ?? "";
            public object[] Args => args?.ToArray() ?? new object[0];
            public string Text() => string.Format(CultureInfo.CurrentCulture, Format, Args);
        }
    }
}

namespace System.Runtime.CompilerServices
{
    /// <summary>Lets the compiler (C# 10+) build <see cref="RouteOptimizer.L.Template"/> on .NET Framework.</summary>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, AllowMultiple = false, Inherited = false)]
    internal sealed class InterpolatedStringHandlerAttribute : Attribute
    {
    }
}
