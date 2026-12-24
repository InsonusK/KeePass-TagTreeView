using System;
using System.Windows.Forms;

using KeePass.Forms;
using KeePass.Plugins;

// Компилятор PLGX старый: держимся синтаксиса C# 5.
namespace KeePassTagTree
{
    public sealed class KeePassTagTreeExt : Plugin
    {
        private IPluginHost m_host;
        private TreeView m_groups;
        private Control m_parent;
        private TabControl m_tabs;
        private TabPage m_tagsPage;
        private TagTreePanel m_panel;

        public override bool Initialize(IPluginHost host)
        {
            if(host == null) return false;
            m_host = host;

            AttachToSidePanel();
            if(m_panel == null)
            {
                MessageBox.Show("Не найдено дерево групп: эта версия KeePass не поддерживается.",
                    "Дерево тэгов");
                return false;
            }

            m_host.MainWindow.FileClosed += OnFileClosed;
            m_host.MainWindow.UIStateUpdated += OnUIStateUpdated;
            m_panel.RefreshIfChanged();
            return true;
        }

        public override void Terminate()
        {
            m_host.MainWindow.FileClosed -= OnFileClosed;
            m_host.MainWindow.UIStateUpdated -= OnUIStateUpdated;
            DetachFromSidePanel();
        }

        public override ToolStripMenuItem GetMenuItem(PluginMenuType t)
        {
            if(t != PluginMenuType.Main) return null;

            ToolStripMenuItem show = new ToolStripMenuItem("Показать");
            show.Click += delegate
            {
                m_tabs.SelectedTab = m_tagsPage;
                m_panel.FocusFilter();
            };

            ToolStripMenuItem about = new ToolStripMenuItem("О плагине...");
            about.Click += delegate { AboutForm.Open(); };

            ToolStripMenuItem item = new ToolStripMenuItem("Дерево тэгов");
            item.DropDownItems.Add(show);
            item.DropDownItems.Add(about);
            return item;
        }

        // Официального API для боковой панели нет: дерево групп переносится
        // внутрь своих вкладок. Имя m_tvGroups взято из исходников KeePass.
        private void AttachToSidePanel()
        {
            Control[] found = m_host.MainWindow.Controls.Find("m_tvGroups", true);
            if(found.Length != 1) return;

            m_groups = found[0] as TreeView;
            if(m_groups == null || m_groups.Parent == null) return;
            m_parent = m_groups.Parent;

            m_panel = new TagTreePanel(m_host);
            m_panel.Dock = DockStyle.Fill;

            TabPage groupsPage = new TabPage("Группы");
            m_tagsPage = new TabPage("Тэги");
            m_tagsPage.Controls.Add(m_panel);

            m_tabs = new TabControl();
            m_tabs.Dock = DockStyle.Fill;
            m_tabs.TabPages.Add(groupsPage);
            m_tabs.TabPages.Add(m_tagsPage);

            m_parent.SuspendLayout();
            groupsPage.Controls.Add(m_groups);
            m_parent.Controls.Add(m_tabs);
            m_parent.ResumeLayout();

            m_tabs.SelectedIndexChanged += delegate
            {
                if(m_tabs.SelectedTab != m_tagsPage) m_panel.RestoreGroupList();
            };
        }

        private void DetachFromSidePanel()
        {
            if(m_tabs == null || m_tabs.IsDisposed) return;

            m_parent.SuspendLayout();
            m_parent.Controls.Add(m_groups);
            m_parent.Controls.Remove(m_tabs);
            m_parent.ResumeLayout();

            m_tabs.Dispose();
            m_tabs = null;
        }

        // И при блокировке базы: названия записей не должны оставаться на экране.
        private void OnFileClosed(object sender, FileClosedEventArgs e)
        {
            m_panel.Clear();
        }

        private void OnUIStateUpdated(object sender, EventArgs e)
        {
            m_panel.RefreshIfChanged();
        }
    }
}
