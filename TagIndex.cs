using System;
using System.Collections.Generic;

using KeePassLib;

namespace KeePassTagTree
{
    /// <summary>Результат фильтрации: содержимое одного уровня дерева.</summary>
    internal sealed class TagView
    {
        // Тэг -> сколько найденных записей его содержат. Тэги фильтра сюда не входят.
        public readonly SortedDictionary<string, int> Tags =
            new SortedDictionary<string, int>(StringComparer.CurrentCultureIgnoreCase);

        // Записи, содержащие все тэги фильтра.
        public readonly List<PwEntry> Entries = new List<PwEntry>();
    }

    internal static class TagIndex
    {
        private static readonly StringComparer TagComparer =
            StringComparer.CurrentCultureIgnoreCase;

        public static List<string> ParseFilter(string text)
        {
            List<string> result = new List<string>();
            HashSet<string> seen = new HashSet<string>(TagComparer);

            foreach(string part in (text ?? string.Empty).Split(',', ';'))
            {
                string tag = part.Trim();
                if(tag.Length > 0 && seen.Add(tag)) result.Add(tag);
            }
            return result;
        }

        /// <summary>Все записи базы, кроме лежащих в корзине.</summary>
        public static List<PwEntry> LoadEntries(PwDatabase db)
        {
            List<PwEntry> result = new List<PwEntry>();
            foreach(PwEntry pe in db.RootGroup.GetEntries(true))
            {
                if(!IsInRecycleBin(db, pe)) result.Add(pe);
            }

            result.Sort(delegate(PwEntry a, PwEntry b)
            {
                return string.Compare(Title(a), Title(b),
                    StringComparison.CurrentCultureIgnoreCase);
            });
            return result;
        }

        public static TagView Build(List<PwEntry> entries, List<string> filter)
        {
            TagView view = new TagView();
            HashSet<string> wanted = new HashSet<string>(filter, TagComparer);

            foreach(PwEntry pe in entries)
            {
                HashSet<string> own = new HashSet<string>(pe.Tags, TagComparer);
                if(!wanted.IsSubsetOf(own)) continue;

                view.Entries.Add(pe);

                foreach(string tag in own)
                {
                    if(wanted.Contains(tag)) continue;

                    int count;
                    view.Tags.TryGetValue(tag, out count);
                    view.Tags[tag] = count + 1;
                }
            }
            return view;
        }

        public static List<PwEntry> Untagged(List<PwEntry> entries)
        {
            return entries.FindAll(delegate(PwEntry pe) { return pe.Tags.Count == 0; });
        }

        /// <summary>Набор тэгов записи в точности равен фильтру.</summary>
        public static bool IsExactMatch(PwEntry pe, List<string> filter)
        {
            if(filter.Count == 0) return false;
            return new HashSet<string>(pe.Tags, TagComparer).SetEquals(filter);
        }

        public static string Title(PwEntry pe)
        {
            string title = pe.Strings.ReadSafe(PwDefs.TitleField);
            return (title.Length > 0) ? title : "(без названия)";
        }

        private static bool IsInRecycleBin(PwDatabase db, PwEntry pe)
        {
            if(!db.RecycleBinEnabled) return false;

            for(PwGroup g = pe.ParentGroup; g != null; g = g.ParentGroup)
            {
                if(g.Uuid.Equals(db.RecycleBinUuid)) return true;
            }
            return false;
        }
    }
}
