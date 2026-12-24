using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text;
using System.Windows.Forms;

using KeePass;
using KeePass.Forms;
using KeePass.Plugins;
using KeePass.UI;

using KeePassLib;

namespace KeePassTagTree
{
    internal sealed class TagTreePanel : UserControl
    {
        // Данные узла-тэга: фильтр, который действует внутри него.
        private sealed class TagNodeData
        {
            public List<string> Filter; // null у узла NO TAG
            public string Path;         // путь тэга этого узла
            public bool Loaded;
        }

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

        // Delete в дереве тэгов не должен удалять выделенное в главном окне.
        private sealed class TagTreeView : TreeView
        {
            protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
            {
                if((keyData & Keys.KeyCode) == Keys.Delete) return false;
                return base.ProcessCmdKey(ref msg, keyData);
            }
        }

        private readonly IPluginHost m_host;
        private readonly FilterBox m_filterBox = new FilterBox();
        private readonly TagTreeView m_tree = new TagTreeView();
        private readonly Timer m_delay = new Timer();
        private readonly Font m_underline;

        private PwDatabase m_db;
        private List<PwEntry> m_entries = new List<PwEntry>();
        private string m_signature = string.Empty;
        private bool m_listShown; // в списке записей сейчас наш фильтр

        public TagTreePanel(IPluginHost host)
        {
            m_host = host;

            Label label = new Label();
            label.Text = "Фильтр (через запятую):";
            label.Dock = DockStyle.Top;
            label.AutoSize = true;
            label.Padding = new Padding(0, 4, 0, 4);

            m_filterBox.Dock = DockStyle.Top;

            m_tree.Dock = DockStyle.Fill;
            m_tree.HideSelection = false;
            m_underline = new Font(m_tree.Font, FontStyle.Underline);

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
                m_underline.Dispose();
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
                Fill(m_tree.Nodes, CurrentFilter(), null);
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

        private static string Key(TagNodeData data)
        {
            // Перевод строки не может быть тэгом, с путями тэгов не пересечётся.
            return (data.Filter != null) ?
                string.Join(",", data.Filter.ToArray()) + "\n" + data.Path : "\n";
        }

        private static void SaveExpanded(TreeNodeCollection nodes, HashSet<string> expanded)
        {
            foreach(TreeNode node in nodes)
            {
                TagNodeData data = node.Tag as TagNodeData;
                if(data == null || !node.IsExpanded) continue;

                expanded.Add(Key(data));
                SaveExpanded(node.Nodes, expanded);
            }
        }

        private static void RestoreExpanded(TreeNodeCollection nodes, HashSet<string> expanded)
        {
            foreach(TreeNode node in nodes)
            {
                TagNodeData data = node.Tag as TagNodeData;
                if(data == null || !expanded.Contains(Key(data))) continue;

                node.Expand(); // BeforeExpand заполнит дочерние узлы
                RestoreExpanded(node.Nodes, expanded);
            }
        }

        private void Fill(TreeNodeCollection nodes, List<string> filter, string path)
        {
            TagView view = TagIndex.Build(m_entries, filter, path);

            AddTagNodes(nodes, "/ ", view.SubTags, filter);
            AddTagNodes(nodes, "# ", view.Tags, filter);

            // Только в корне без фильтра: записи без тэгов уходят в свою папку.
            bool root = (path == null && filter.Count == 0);
            if(root)
            {
                int untagged = TagIndex.Untagged(m_entries).Count;
                if(untagged > 0)
                {
                    TreeNode node = new TreeNode("NO TAG (" + untagged + ")");
                    node.Tag = new TagNodeData(); // Filter == null
                    node.Nodes.Add(new TreeNode());
                    nodes.Add(node);
                }
            }

            foreach(PwEntry pe in view.Entries)
            {
                if(root && !TagIndex.HasTags(pe)) continue;

                TreeNode node = EntryNode(pe);
                if(TagIndex.IsExactMatch(pe, filter)) node.NodeFont = m_underline;
                nodes.Add(node);
            }
        }

        private static void AddTagNodes(TreeNodeCollection nodes, string prefix,
            SortedDictionary<string, TagChild> children, List<string> filter)
        {
            foreach(KeyValuePair<string, TagChild> pair in children)
            {
                TagNodeData data = new TagNodeData();
                data.Path = pair.Value.Path;
                data.Filter = new List<string>(filter);
                if(!data.Filter.Contains(data.Path)) data.Filter.Add(data.Path);

                TreeNode node = new TreeNode(prefix + pair.Key + " (" + pair.Value.Count + ")");
                node.Tag = data;
                node.Nodes.Add(new TreeNode()); // заглушка, чтобы появился "+"
                nodes.Add(node);
            }
        }

        private static TreeNode EntryNode(PwEntry pe)
        {
            string user = pe.Strings.ReadSafe(PwDefs.UserNameField);
            string text = TagIndex.Title(pe);
            if(user.Length > 0) text += "  —  " + user;

            TreeNode node = new TreeNode(text);
            node.Tag = pe;
            return node;
        }

        // Содержимое тэга строится только при первом раскрытии.
        private void OnBeforeExpand(object sender, TreeViewCancelEventArgs e)
        {
            TagNodeData data = e.Node.Tag as TagNodeData;
            if(data == null || data.Loaded) return;

            e.Node.Nodes.Clear();
            if(data.Filter != null) Fill(e.Node.Nodes, data.Filter, data.Path);
            else
            {
                foreach(PwEntry pe in TagIndex.Untagged(m_entries))
                    e.Node.Nodes.Add(EntryNode(pe));
            }
            data.Loaded = true;
        }

        private void OnNodeClick(object sender, TreeNodeMouseClickEventArgs e)
        {
            if(e.Button != MouseButtons.Left) return;

            // Щелчок по "+" только раскрывает узел.
            TreeViewHitTestInfo hit = m_tree.HitTest(e.Location);
            if(hit.Location == TreeViewHitTestLocations.PlusMinus) return;

            ActivateLater(e.Node);
        }

        private void OnTreeKeyDown(object sender, KeyEventArgs e)
        {
            if(e.KeyCode != Keys.Enter || m_tree.SelectedNode == null) return;

            e.SuppressKeyPress = true;
            ActivateLater(m_tree.SelectedNode);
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
        private void ActivateLater(TreeNode node)
        {
            TagNodeData data = node.Tag as TagNodeData;
            PwEntry pe = node.Tag as PwEntry;
            if(data == null && pe == null) return;

            // Фильтр уровня, на котором лежит узел.
            TagNodeData parent = (node.Parent != null) ? (node.Parent.Tag as TagNodeData) : null;
            List<string> filter = (data != null) ? data.Filter :
                ((parent != null) ? parent.Filter : CurrentFilter());

            BeginInvoke((MethodInvoker)delegate
            {
                if(m_db == null || !m_db.IsOpen) return;

                ShowEntries(filter);
                if(pe != null) EditEntry(pe, filter);
            });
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
            if(m_db.RootGroup.FindEntry(pe.Uuid, true) != pe) { RefreshIfChanged(); return; }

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
