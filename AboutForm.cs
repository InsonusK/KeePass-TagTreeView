using System;
using System.Diagnostics;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;

using KeePass.UI;

namespace KeePassTagTree
{
    internal sealed class AboutForm : Form
    {
        private const string RepositoryUrl = "https://github.com/InsonusK/KeePass-TagTreeView";

        private AboutForm()
        {
            Text = "О плагине";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterScreen;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;

            FlowLayoutPanel layout = new FlowLayoutPanel();
            layout.FlowDirection = FlowDirection.TopDown;
            layout.WrapContents = false;
            layout.AutoSize = true;
            layout.Padding = new Padding(16);

            Label title = NewLabel("KeePass TagTreeView");
            title.Font = new Font(Font, FontStyle.Bold);
            layout.Controls.Add(title);
            layout.Controls.Add(NewLabel("Версия: " + Version()));
            layout.Controls.Add(NewLabel("Дерево тэгов и ключей с фильтром по тэгам."));
            layout.Controls.Add(NewLabel("Лицензия: GNU AGPL v3"));

            LinkLabel link = new LinkLabel();
            link.Text = RepositoryUrl;
            link.AutoSize = true;
            link.Margin = new Padding(3, 6, 3, 10);
            link.LinkClicked += delegate { OpenRepository(); };
            layout.Controls.Add(link);

            Button close = new Button();
            close.Text = "Закрыть";
            close.DialogResult = DialogResult.OK;
            layout.Controls.Add(close);
            AcceptButton = close;
            CancelButton = close;

            Controls.Add(layout);
        }

        public static void Open()
        {
            UIUtil.ShowDialogAndDestroy(new AboutForm());
        }

        private static Label NewLabel(string text)
        {
            Label label = new Label();
            label.Text = text;
            label.AutoSize = true;
            label.Margin = new Padding(3);
            return label;
        }

        // Тэг релиза дописывает CI. В локальной сборке его нет.
        private static string Version()
        {
            object[] found = Assembly.GetExecutingAssembly().GetCustomAttributes(
                typeof(AssemblyInformationalVersionAttribute), false);
            if(found.Length == 0) return "локальная сборка";

            return ((AssemblyInformationalVersionAttribute)found[0]).InformationalVersion;
        }

        private static void OpenRepository()
        {
            try { Process.Start(RepositoryUrl); }
            catch(Exception ex) { MessageBox.Show(ex.Message, "Не удалось открыть ссылку"); }
        }
    }
}
