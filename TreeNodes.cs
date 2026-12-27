using System.Collections.Generic;

using KeePassLib;

namespace KeePassTagTree
{
    internal enum NodeKind
    {
        Tag, NoTag, Entry, Folder,
        UserName, Password, Uuid, Field, Attachment
    }

    // Что делает щелчок по части строки.
    internal enum PartAction
    {
        None, Main, Toggle, CopyUserName, CopyPassword
    }

    internal sealed class Part
    {
        public readonly string Text;
        public readonly PartAction Action;

        public Part(string text, PartAction action)
        {
            Text = text;
            Action = action;
        }
    }

    internal sealed class NodeData
    {
        public NodeKind Kind;
        public string Key;          // для восстановления раскрытых узлов
        public readonly List<Part> Parts = new List<Part>();
        public bool Underline;      // подчеркнуть название записи
        public bool Loaded;

        public List<string> Filter; // только Tag
        public string Path;         // только Tag
        public PwEntry Entry;       // Entry и всё внутри него
        public string Name;         // имя поля или вложения
    }
}
