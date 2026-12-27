using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text;
using System.Windows.Forms;

using KeePass;
using KeePass.Forms;
using KeePass.Plugins;
using KeePass.UI;
using KeePass.Util;

using KeePassLib;
using KeePassLib.Security;
using KeePassLib.Utility;

namespace KeePassTagTree
{
    internal sealed class TagTreePanel : UserControl
    {
        // Возвращаем false без вызова base: клавиша достаётся самому контролу,
        // а не горячим клавишам главного меню KeePass.
        private sealed class FilterBox : TextBox
        {
            protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
            {
                switch(keyData)
                {
                    case Keys.Control | Keys.A:
                    case Keys.Control | Keys.C:
                    case Keys.Control | Keys.V:
                    case Keys.Control | Keys.X:
                    case Keys.Control | Keys.Z:
                    case Keys.Delete:
                    case Keys.Shift | Keys.Delete:
                        return false;
                }
                return base.ProcessCmdKey(ref msg, keyData);
            }
        }

        private readonly IPluginHost m_host;
        private readonly FilterBox m_filterBox = new FilterBox();
        private readonly TagTreeView m_tree;
        private readonly Timer m_delay = new Timer();

        private PwDatabase m_db;
        private List<PwEntry> m_entries = new List<PwEntry>();
        private string m_signature = string.Empty;
        private bool m_listShown; // в списке записей сейчас наш фильтр

        public TagTreePanel(IPluginHost host)
        {
            m_host = host;
            m_tree = new TagTreeView(host.MainWindow);

            Label label = new Label();
            label.Text = "Фильтр (через запятую):";
            label.Dock = DockStyle.Top;
            label.AutoSize = true;
            label.Padding = new Padding(0, 4, 0, 4);

            m_filterBox.Dock = DockStyle.Top;

            m_tree.Dock = DockStyle.Fill;

            // Порядок важен для Dock: добавленный последним оказывается выше.
            LinkLabel about = new LinkLabel();
            about.Text = "О плагине";
            about.Dock = DockStyle.Bottom;
            about.AutoSize = true;
            about.Padding = new Padding(0, 3, 0, 3);
            about.LinkClicked += delegate { AboutForm.Open(); };

            Controls.Add(m_tree);
            Controls.Add(about);
            Controls.Add(m_filterBox);
            Controls.Add(label);

            // Небольшая задержка, чтобы не перестраивать дерево на каждую букву.
            m_delay.Interval = 250;
            m_delay.Tick += delegate { RebuildTree(); };
            m_filterBox.TextChanged += delegate { m_delay.Stop(); m_delay.Start(); };
            m_filterBox.KeyDown += OnFilterKeyDown;

            m_tree.BeforeExpand += OnBeforeExpand;
            m_tree.NodeMouseClick += OnNodeClick;
            m_tree.KeyDown += OnTreeKeyDown;
        }

        protected override void Dispose(bool disposing)
        {
            if(disposing)
            {
                m_delay.Dispose();
            }
            base.Dispose(disposing);
        }

        public void FocusFilter()
        {
            m_filterBox.Focus();
        }

        public void Clear()
        {
            m_delay.Stop();
            m_db = null;
            m_entries = new List<PwEntry>();
            m_signature = string.Empty;
            m_listShown = false;
            m_tree.Nodes.Clear();
        }

        // KeePass сообщает об изменениях состояния часто (например, при каждом
        // выделении), поэтому дерево перестраивается, только если данные другие.
        public void RefreshIfChanged()
        {
            PwDatabase db = m_host.Database;
            if(db == null || !db.IsOpen) { Clear(); return; }

            List<PwEntry> entries = TagIndex.LoadEntries(db);
            StringBuilder sb = new StringBuilder();
            foreach(PwEntry pe in entries)
            {
                sb.Append(pe.Uuid.ToHexString()).Append('\n');
                sb.Append(TagIndex.Title(pe)).Append('\n');
                sb.Append(pe.Strings.ReadSafe(PwDefs.UserNameField)).Append('\n');
                sb.Append(string.Join(",", pe.Tags.ToArray())).Append('\n');
                sb.Append(Expiry(pe)).Append('\n');
                sb.Append(IconIndex(db, pe)).Append('\n');
                sb.Append(string.Join("\n", FieldNames(pe).ToArray())).Append('\n');
                sb.Append(string.Join("\n", AttachmentNames(pe).ToArray())).Append('\n');
            }
            string signature = sb.ToString();

            if(db == m_db && signature == m_signature) return;

            if(db != m_db) m_listShown = false;
            m_db = db;
            m_entries = entries;
            m_signature = signature;
            RebuildTree();
        }

        public void RestoreGroupList()
        {
            if(!m_listShown) return;
            m_listShown = false;

            if(m_db != null && m_db.IsOpen)
                m_host.MainWindow.UpdateUI(false, null, false, null, true, null, false);
        }

        private void RebuildTree()
        {
            m_delay.Stop();

            HashSet<string> expanded = new HashSet<string>();
            SaveExpanded(m_tree.Nodes, expanded);

            m_tree.BeginUpdate();
            m_tree.Nodes.Clear();
            if(m_db != null)
            {
                Fill(m_tree.Nodes, string.Empty, CurrentFilter(), null);
                if(m_tree.Nodes.Count == 0) m_tree.Nodes.Add("(ничего не найдено)");
                else
                {
                    RestoreExpanded(m_tree.Nodes, expanded);
                    m_tree.Nodes[0].EnsureVisible();
                }
            }
            m_tree.EndUpdate();
        }

        private List<string> CurrentFilter()
        {
            return TagIndex.ParseFilter(m_filterBox.Text);
        }

        private static void SaveExpanded(TreeNodeCollection nodes, HashSet<string> expanded)
        {
            foreach(TreeNode node in nodes)
            {
                NodeData data = node.Tag as NodeData;
                if(data == null || !node.IsExpanded) continue;

                expanded.Add(data.Key);
                SaveExpanded(node.Nodes, expanded);
            }
        }

        private static void RestoreExpanded(TreeNodeCollection nodes, HashSet<string> expanded)
        {
            foreach(TreeNode node in nodes)
            {
                NodeData data = node.Tag as NodeData;
                if(data == null || !expanded.Contains(data.Key)) continue;

                node.Expand(); // BeforeExpand заполнит дочерние узлы
                RestoreExpanded(node.Nodes, expanded);
            }
        }

        private void Fill(TreeNodeCollection nodes, string parentKey,
            List<string> filter, string path)
        {
            TagView view = TagIndex.Build(m_entries, filter, path);

            AddTagNodes(nodes, parentKey, "/ ", view.SubTags, filter);
            AddTagNodes(nodes, parentKey, "# ", view.Tags, filter);

            // Только в корне без фильтра: записи без тэгов уходят в свою папку.
            bool root = (path == null && filter.Count == 0);
            if(root)
            {
                int untagged = TagIndex.Untagged(m_entries).Count;
                if(untagged > 0)
                {
                    AddBranch(nodes, parentKey, NodeKind.NoTag,
                        "NO TAG (" + untagged + ")", "notag");
                }
            }

            foreach(PwEntry pe in view.Entries)
            {
                if(root && !TagIndex.HasTags(pe)) continue;
                AddEntryNode(nodes, parentKey, pe, TagIndex.IsExactMatch(pe, filter));
            }
        }

        private static void AddTagNodes(TreeNodeCollection nodes, string parentKey,
            string prefix, SortedDictionary<string, TagChild> children, List<string> filter)
        {
            foreach(KeyValuePair<string, TagChild> pair in children)
            {
                TreeNode node = AddBranch(nodes, parentKey, NodeKind.Tag,
                    prefix + pair.Key + " (" + pair.Value.Count + ")",
                    prefix + pair.Value.Path);

                NodeData data = (NodeData)node.Tag;
                data.Path = pair.Value.Path;
                data.Filter = new List<string>(filter);
                if(!data.Filter.Contains(data.Path)) data.Filter.Add(data.Path);
            }
        }

        // Узел с треугольником, содержимое которого строится при раскрытии.
        private static TreeNode AddBranch(TreeNodeCollection nodes, string parentKey,
            NodeKind kind, string text, string key)
        {
            NodeData data = new NodeData();
            data.Kind = kind;
            data.Key = parentKey + "\n" + key;
            data.Parts.Add(new Part(string.Empty, PartAction.Toggle));
            data.Parts.Add(new Part(text, PartAction.Main));

            TreeNode node = AddNode(nodes, data);
            node.Nodes.Add(new TreeNode()); // заглушка
            return node;
        }

        private static TreeNode AddNode(TreeNodeCollection nodes, NodeData data)
        {
            // Text нужен дереву только для ширины строки; запас на треугольник и значки.
            StringBuilder text = new StringBuilder();
            foreach(Part part in data.Parts)
                text.Append((part.Icon >= 0) ? "      " : part.Text);

            TreeNode node = new TreeNode(text + "      ");
            node.Tag = data;
            nodes.Add(node);
            return node;
        }

        // ▷ значок Название - имя - 🔑 - срок действия
        private void AddEntryNode(TreeNodeCollection nodes, string parentKey,
            PwEntry pe, bool exact)
        {
            NodeData data = new NodeData();
            data.Kind = NodeKind.Entry;
            data.Key = parentKey + "\n" + pe.Uuid.ToHexString();
            data.Entry = pe;
            data.Underline = exact;

            data.Parts.Add(new Part(string.Empty, PartAction.Toggle));
            data.Parts.Add(new Part(IconIndex(m_db, pe), PartAction.Main));
            data.Parts.Add(new Part(TagIndex.Title(pe), PartAction.Main));

            string user = pe.Strings.ReadSafe(PwDefs.UserNameField);
            if(user.Length > 0)
            {
                data.Parts.Add(new Part(" - ", PartAction.None));
                data.Parts.Add(new Part(user, PartAction.CopyUserName));
            }

            data.Parts.Add(new Part(" - ", PartAction.None));
            data.Parts.Add(new Part("\uD83D\uDD11", PartAction.CopyPassword));

            string expiry = Expiry(pe);
            if(expiry.Length > 0)
            {
                data.Parts.Add(new Part(" - ", PartAction.None));
                data.Parts.Add(new Part(expiry, PartAction.Main));
            }

            AddNode(nodes, data).Nodes.Add(new TreeNode());
        }

        // Тот же выбор, что в списке записей KeePass.
        private static int IconIndex(PwDatabase db, PwEntry pe)
        {
            if(pe.Expires && pe.ExpiryTime <= DateTime.UtcNow) return (int)PwIcon.Expired;
            if(pe.CustomIconUuid.Equals(PwUuid.Zero)) return (int)pe.IconId;

            return (int)PwIcon.Count + db.GetCustomIconIndex(pe.CustomIconUuid);
        }

        private static string Expiry(PwEntry pe)
        {
            return pe.Expires ? TimeUtil.ToDisplayString(pe.ExpiryTime) : string.Empty;
        }

        // Поля для папки "String fields": без названия, имени и пароля.
        private static List<string> FieldNames(PwEntry pe)
        {
            List<string> names = new List<string>();
            foreach(KeyValuePair<string, ProtectedString> pair in pe.Strings)
            {
                if(pair.Key == PwDefs.TitleField || pair.Key == PwDefs.UserNameField ||
                    pair.Key == PwDefs.PasswordField) continue;

                // Пустые стандартные поля (URL, Notes) не показываем.
                if(PwDefs.IsStandardField(pair.Key) && pair.Value.IsEmpty) continue;

                names.Add(pair.Key);
            }
            names.Sort(StringComparer.CurrentCultureIgnoreCase);
            return names;
        }

        private static List<string> AttachmentNames(PwEntry pe)
        {
            List<string> names = new List<string>();
            foreach(KeyValuePair<string, ProtectedBinary> pair in pe.Binaries)
                names.Add(pair.Key);
            names.Sort(StringComparer.CurrentCultureIgnoreCase);
            return names;
        }

        private static TreeNode AddLeaf(TreeNodeCollection nodes, NodeData parent,
            NodeKind kind, string text, string name)
        {
            NodeData data = new NodeData();
            data.Kind = kind;
            data.Key = parent.Key + "\n" + kind + "\n" + name;
            data.Entry = parent.Entry;
            data.Name = name;
            data.Parts.Add(new Part(text, PartAction.Main));
            return AddNode(nodes, data);
        }

        // Значения полей в дереве не показываются: щелчок копирует их в буфер.
        private static void FillEntry(TreeNode node, NodeData data)
        {
            AddLeaf(node.Nodes, data, NodeKind.UserName, "User name", null);
            AddLeaf(node.Nodes, data, NodeKind.Password, "Password", null);
            AddLeaf(node.Nodes, data, NodeKind.Uuid, "UUID", null);

            AddFolder(node, data, "String fields", NodeKind.Field, FieldNames(data.Entry));
            AddFolder(node, data, "Attachments", NodeKind.Attachment,
                AttachmentNames(data.Entry));
        }

        private static void AddFolder(TreeNode entryNode, NodeData entry, string title,
            NodeKind kind, List<string> names)
        {
            if(names.Count == 0) return;

            TreeNode folder = AddBranch(entryNode.Nodes, entry.Key, NodeKind.Folder,
                title, title);
            NodeData data = (NodeData)folder.Tag;
            data.Entry = entry.Entry;

            folder.Nodes.Clear();
            foreach(string name in names) AddLeaf(folder.Nodes, data, kind, name, name);
            data.Loaded = true;
        }

        // Содержимое узла строится только при первом раскрытии.
        private void OnBeforeExpand(object sender, TreeViewCancelEventArgs e)
        {
            NodeData data = e.Node.Tag as NodeData;
            if(data == null || data.Loaded || data.Kind == NodeKind.Folder) return;

            e.Node.Nodes.Clear();
            data.Loaded = true;

            if(data.Kind == NodeKind.Tag)
                Fill(e.Node.Nodes, data.Key, data.Filter, data.Path);
            else if(data.Kind == NodeKind.Entry)
                FillEntry(e.Node, data);
            else
            {
                foreach(PwEntry pe in TagIndex.Untagged(m_entries))
                    AddEntryNode(e.Node.Nodes, data.Key, pe, false);
            }
        }

        private void OnNodeClick(object sender, TreeNodeMouseClickEventArgs e)
        {
            if(e.Button != MouseButtons.Left) return;

            PartAction action = m_tree.ActionAt(e.Node, e.X);
            if(action == PartAction.Toggle) e.Node.Toggle();
            else if(action != PartAction.None) ActivateLater(e.Node, action);
        }

        private void OnTreeKeyDown(object sender, KeyEventArgs e)
        {
            if(e.KeyCode != Keys.Enter || m_tree.SelectedNode == null) return;

            e.SuppressKeyPress = true;
            ActivateLater(m_tree.SelectedNode, PartAction.Main);
        }

        private void OnFilterKeyDown(object sender, KeyEventArgs e)
        {
            if(e.KeyCode != Keys.Enter) return;

            e.SuppressKeyPress = true;
            RebuildTree();
            if(m_db != null) ShowEntries(CurrentFilter());
        }

        // Действие выполняется после завершения события дерева: оно может
        // перестроить узлы.
        private void ActivateLater(TreeNode node, PartAction action)
        {
            NodeData data = node.Tag as NodeData;
            if(data == null) return;

            List<string> filter = FilterOf(node);
            BeginInvoke((MethodInvoker)delegate
            {
                if(m_db == null || !m_db.IsOpen) return;
                Activate(node, data, action, filter);
            });
        }

        // Фильтр уровня, на котором лежит узел. null означает NO TAG.
        private List<string> FilterOf(TreeNode node)
        {
            for(TreeNode n = node; n != null; n = n.Parent)
            {
                NodeData data = n.Tag as NodeData;
                if(data == null) continue;

                if(data.Kind == NodeKind.Tag) return data.Filter;
                if(data.Kind == NodeKind.NoTag) return null;
            }
            return CurrentFilter();
        }

        private void Activate(TreeNode node, NodeData data, PartAction action,
            List<string> filter)
        {
            if(data.Kind == NodeKind.Tag || data.Kind == NodeKind.NoTag)
            {
                ShowEntries(filter);
                return;
            }
            if(data.Kind == NodeKind.Folder) { node.Toggle(); return; }

            PwEntry pe = data.Entry;
            if(m_db.RootGroup.FindEntry(pe.Uuid, true) != pe) { RefreshIfChanged(); return; }

            if(action == PartAction.CopyUserName) CopyField(pe, PwDefs.UserNameField);
            else if(action == PartAction.CopyPassword) CopyField(pe, PwDefs.PasswordField);
            else if(data.Kind == NodeKind.UserName) CopyField(pe, PwDefs.UserNameField);
            else if(data.Kind == NodeKind.Password) CopyField(pe, PwDefs.PasswordField);
            else if(data.Kind == NodeKind.Field) CopyField(pe, data.Name);
            else if(data.Kind == NodeKind.Uuid)
                Copy(pe, new ProtectedString(false, pe.Uuid.ToHexString()));
            else if(data.Kind == NodeKind.Attachment) OpenAttachment(pe, data.Name);
            else
            {
                ShowEntries(filter);
                EditEntry(pe, filter);
            }
        }

        private void CopyField(PwEntry pe, string name)
        {
            Copy(pe, pe.Strings.GetSafe(name));
        }

        // Копирование средствами KeePass: ссылки {REF:...}, политики и
        // автоочистка буфера по таймеру работают как в главном окне.
        private void Copy(PwEntry pe, ProtectedString value)
        {
            MainForm main = m_host.MainWindow;
            if(ClipboardUtil.CopyAndMinimize(value, true, main, pe, m_db))
                main.StartClipboardCountdown();
        }

        // Повторяет то, что делает KeePass при открытии вложения.
        private void OpenAttachment(PwEntry pe, string name)
        {
            ProtectedBinary binary = pe.Binaries.Get(name);
            if(binary == null) return;

            PwDatabase db = m_db;
            ProtectedBinary modified = BinaryDataUtil.Open(name, binary, null);
            if(modified == null || !db.IsOpen || m_host.Database != db) return;

            pe.CreateBackup(db);
            pe.Binaries.Set(name, modified);
            pe.Touch(true, false);

            m_host.MainWindow.RefreshEntriesList();
            m_host.MainWindow.UpdateUI(false, null, false, null, false, null, true);
        }

        // Виртуальная группа: так же KeePass показывает результаты поиска.
        private void ShowEntries(List<string> filter)
        {
            // filter == null: записи без тэгов.
            string name = (filter == null) ? "NO TAG" : ((filter.Count > 0) ?
                "Тэги: " + string.Join(", ", filter.ToArray()) : "Все записи");

            PwGroup results = new PwGroup(true, true, name, PwIcon.EMailSearch);
            results.IsVirtual = true;
            List<PwEntry> found = (filter == null) ?
                TagIndex.Untagged(m_entries) : TagIndex.Build(m_entries, filter, null).Entries;
            foreach(PwEntry pe in found)
                results.AddEntry(pe, false);

            m_listShown = true;
            m_host.MainWindow.UpdateUI(false, null, false, null, true, results, false);
        }

        // Повторяет то, что делает KeePass по команде "изменить запись".
        private void EditEntry(PwEntry pe, List<string> filter)
        {
            MainForm main = m_host.MainWindow;
            PwDatabase db = m_db;

            PwEntryForm dialog = new PwEntryForm();
            dialog.InitEx(pe, PwEditMode.EditExistingEntry, db, main.ClientIcons,
                false, false);

            bool ok = (UIUtil.ShowDialogAndDestroy(dialog) == DialogResult.OK);
            bool modified = (ok && dialog.HasModifiedEntry);

            // Пока диалог был открыт, базу могли заблокировать.
            if(!db.IsOpen || m_host.Database != db) return;

            bool updateIcons = db.UINeedsIconUpdate;
            main.RefreshEntriesList();
            main.UpdateUI(false, null, updateIcons, null, false, null, modified);

            if(Program.Config.Application.AutoSaveAfterEntryEdit && modified)
                main.SaveDatabase(db, null);

            // Тэги могли измениться: перечитываем дерево и список.
            RefreshIfChanged();
            if(modified) ShowEntries(filter);
        }
    }
}
