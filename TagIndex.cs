using System;
using System.Collections.Generic;

using KeePassLib;

namespace KeePassTagTree
{
    // Тэг "a/b" это путь: b вложен в a. Правила описаны в AGENTS.md.
    internal sealed class TagChild
    {
        public string Path; // путь, который узел добавляет к фильтру
        public int Count;   // сколько записей будет внутри узла
    }

    /// <summary>Результат фильтрации: содержимое одного уровня дерева.</summary>
    internal sealed class TagView
    {
        // Подтэги раскрытого узла ("/ имя").
        public readonly SortedDictionary<string, TagChild> SubTags =
            new SortedDictionary<string, TagChild>(StringComparer.CurrentCultureIgnoreCase);

        // Тэги верхнего уровня ("# имя").
        public readonly SortedDictionary<string, TagChild> Tags =
            new SortedDictionary<string, TagChild>(StringComparer.CurrentCultureIgnoreCase);

        // Записи, подходящие под все элементы фильтра.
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
                string path = string.Join("/", Segments(part));
                if(path.Length > 0 && seen.Add(path)) result.Add(path);
            }
            return result;
        }

        private static string[] Segments(string tag)
        {
            List<string> result = new List<string>();
            foreach(string part in tag.Split('/'))
            {
                string segment = part.Trim();
                if(segment.Length > 0) result.Add(segment);
            }
            return result.ToArray();
        }

        private static List<string[]> Paths(IEnumerable<string> tags)
        {
            List<string[]> result = new List<string[]>();
            foreach(string tag in tags)
            {
                string[] path = Segments(tag);
                if(path.Length > 0) result.Add(path);
            }
            return result;
        }

        // Позиция needle внутри path (подряд идущие части) не раньше from, иначе -1.
        private static int IndexOf(string[] path, string[] needle, int from)
        {
            for(int i = from; i + needle.Length <= path.Length; ++i)
            {
                int j = 0;
                while(j < needle.Length && TagComparer.Equals(path[i + j], needle[j])) ++j;
                if(j == needle.Length) return i;
            }
            return -1;
        }

        private static bool AnyContains(List<string[]> paths, string[] needle)
        {
            foreach(string[] path in paths)
            {
                if(IndexOf(path, needle, 0) >= 0) return true;
            }
            return false;
        }

        private static bool ContainsAny(string[] path, List<string[]> needles)
        {
            foreach(string[] needle in needles)
            {
                if(IndexOf(path, needle, 0) >= 0) return true;
            }
            return false;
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

        /// <param name="node">Путь раскрытого узла, null для корня дерева.</param>
        public static TagView Build(List<PwEntry> entries, List<string> filter, string node)
        {
            TagView view = new TagView();
            List<string[]> wanted = Paths(filter);
            List<List<string[]>> matched = new List<List<string[]>>();

            foreach(PwEntry pe in entries)
            {
                List<string[]> paths = Paths(pe.Tags);
                if(!wanted.TrueForAll(delegate(string[] f) { return AnyContains(paths, f); }))
                    continue;

                view.Entries.Add(pe);
                matched.Add(paths);
            }

            string[] parent = (node != null) ? Segments(node) : null;
            // Тэги фильтра, под которыми есть подтэги: в корне они всё равно видны.
            HashSet<string> withSubTags = new HashSet<string>(TagComparer);

            foreach(List<string[]> paths in matched)
            {
                foreach(string[] path in paths)
                {
                    if(path.Length > 1) withSubTags.Add(path[0]);

                    // Внутри узла тэг, уже попавший под фильтр, не даёт "# тэг".
                    if(parent == null || !ContainsAny(path, wanted))
                        Add(view.Tags, path[0], path[0]);

                    if(parent == null) continue;

                    for(int i = IndexOf(path, parent, 0); i >= 0;
                        i = IndexOf(path, parent, i + 1))
                    {
                        int next = i + parent.Length;
                        if(next < path.Length)
                            Add(view.SubTags, path[next], node + "/" + path[next]);
                    }
                }
            }

            if(parent == null)
            {
                foreach(string tag in filter)
                {
                    if(!withSubTags.Contains(tag)) view.Tags.Remove(tag);
                }
            }

            Count(view.Tags, matched);
            Count(view.SubTags, matched);
            return view;
        }

        private static void Add(SortedDictionary<string, TagChild> children,
            string name, string path)
        {
            if(children.ContainsKey(name)) return;

            TagChild child = new TagChild();
            child.Path = path;
            children.Add(name, child);
        }

        private static void Count(SortedDictionary<string, TagChild> children,
            List<List<string[]>> matched)
        {
            foreach(TagChild child in children.Values)
            {
                string[] needle = Segments(child.Path);
                foreach(List<string[]> paths in matched)
                {
                    if(AnyContains(paths, needle)) ++child.Count;
                }
            }
        }

        public static List<PwEntry> Untagged(List<PwEntry> entries)
        {
            return entries.FindAll(delegate(PwEntry pe) { return !HasTags(pe); });
        }

        public static bool HasTags(PwEntry pe)
        {
            return Paths(pe.Tags).Count > 0;
        }

        /// <summary>У записи нет частей тэгов сверх названных в фильтре.
        /// Вызывать только для записей, уже прошедших фильтр.</summary>
        public static bool IsExactMatch(PwEntry pe, List<string> filter)
        {
            if(filter.Count == 0) return false;

            HashSet<string> named = new HashSet<string>(TagComparer);
            foreach(string[] path in Paths(filter)) named.UnionWith(path);

            foreach(string[] path in Paths(pe.Tags))
            {
                foreach(string segment in path)
                {
                    if(!named.Contains(segment)) return false;
                }
            }
            return true;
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
