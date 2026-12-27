using System;
using System.Drawing;
using System.Windows.Forms;

using KeePass.Forms;

namespace KeePassTagTree
{
    /// <summary>Дерево, строки которого состоят из отдельно нажимаемых частей.</summary>
    internal sealed class TagTreeView : TreeView
    {
        private const int WmLeftButtonDoubleClick = 0x0203;

        private const TextFormatFlags Flags = TextFormatFlags.NoPadding |
            TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine |
            TextFormatFlags.VerticalCenter;

        private Font m_underline;
        private Font m_symbols;

        private const int IconGap = 4;

        // KeePass пересоздаёт ClientIcons при изменении своих значков,
        // поэтому хранится окно, а не сам список.
        private readonly MainForm m_main;

        public TagTreeView(MainForm main)
        {
            m_main = main;
            DrawMode = TreeViewDrawMode.OwnerDrawText;
            HideSelection = false;
            // Вместо штатных "+" рисуется свой треугольник.
            ShowPlusMinus = false;
            ShowLines = false;
            ShowRootLines = false;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            CreateFonts();
            ItemHeight = Math.Max(ItemHeight,
                TextRenderer.MeasureText("\uD83D\uDD11", m_symbols).Height + 2);
            ItemHeight = Math.Max(ItemHeight, m_main.ClientIcons.ImageSize.Height + 2);
        }

        protected override void Dispose(bool disposing)
        {
            if(disposing && m_underline != null)
            {
                m_underline.Dispose();
                m_symbols.Dispose();
            }
            base.Dispose(disposing);
        }

        public PartAction ActionAt(TreeNode node, int x)
        {
            NodeData data = node.Tag as NodeData;
            if(data == null) return PartAction.None;

            CreateFonts();
            int left = node.Bounds.Left;
            foreach(Part part in data.Parts)
            {
                int width = WidthOf(node, data, part);
                if(x >= left && x < left + width) return part.Action;
                left += width;
            }
            return PartAction.None;
        }

        protected override void OnDrawNode(DrawTreeNodeEventArgs e)
        {
            NodeData data = e.Node.Tag as NodeData;
            if(data == null) { e.DrawDefault = true; return; }
            if(e.Bounds.Height == 0 || !e.Node.IsVisible) return;

            CreateFonts();
            bool selected = ((e.State & TreeNodeStates.Selected) != 0);
            Color back = selected ? SystemColors.Highlight : BackColor;
            Color fore = selected ? SystemColors.HighlightText : ForeColor;

            Rectangle row = new Rectangle(e.Bounds.Left, e.Bounds.Top,
                Math.Max(0, ClientSize.Width - e.Bounds.Left), e.Bounds.Height);
            using(Brush brush = new SolidBrush(BackColor))
                e.Graphics.FillRectangle(brush, row);
            using(Brush brush = new SolidBrush(back))
                e.Graphics.FillRectangle(brush, e.Bounds);

            int left = e.Bounds.Left;
            foreach(Part part in data.Parts)
            {
                int width = WidthOf(e.Node, data, part);
                if(part.Icon >= 0)
                {
                    DrawIcon(e.Graphics, part.Icon, left, e.Bounds);
                    left += width;
                    continue;
                }

                string text = TextOf(e.Node, data, part);
                Font font = FontOf(data, part);
                Rectangle bounds = new Rectangle(left, e.Bounds.Top, width, e.Bounds.Height);

                // Часть за пределами выделения остаётся на обычном фоне.
                bool inside = (bounds.Right <= e.Bounds.Right);
                TextRenderer.DrawText(e.Graphics, text, font, bounds,
                    inside ? fore : ForeColor, Flags);
                left += width;
            }
        }

        protected override void WndProc(ref Message m)
        {
            // Двойной щелчок не должен сворачивать узел сам по себе.
            if(m.Msg == WmLeftButtonDoubleClick) { m.Result = IntPtr.Zero; return; }
            base.WndProc(ref m);
        }

        // Delete в дереве тэгов не должен удалять выделенное в главном окне.
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if((keyData & Keys.KeyCode) == Keys.Delete) return false;
            return base.ProcessCmdKey(ref msg, keyData);
        }

        private int WidthOf(TreeNode node, NodeData data, Part part)
        {
            if(part.Icon >= 0) return m_main.ClientIcons.ImageSize.Width + IconGap;

            return TextRenderer.MeasureText(TextOf(node, data, part),
                FontOf(data, part), Size.Empty, Flags).Width;
        }

        private void DrawIcon(Graphics graphics, int index, int left, Rectangle row)
        {
            ImageList icons = m_main.ClientIcons;
            if(index >= icons.Images.Count) return;

            Size size = icons.ImageSize;
            icons.Draw(graphics, left, row.Top + (row.Height - size.Height) / 2,
                size.Width, size.Height, index);
        }

        private void CreateFonts()
        {
            if(m_underline != null) return;

            m_underline = new Font(Font, FontStyle.Underline);
            m_symbols = new Font("Segoe UI Symbol", Font.SizeInPoints);
        }

        private Font FontOf(NodeData data, Part part)
        {
            if(part.Action == PartAction.CopyPassword ||
                part.Action == PartAction.Toggle) return m_symbols;
            if(part.Action == PartAction.Main && data.Underline) return m_underline;
            return Font;
        }

        private static string TextOf(TreeNode node, NodeData data, Part part)
        {
            if(part.Action != PartAction.Toggle) return part.Text;

            bool open = node.IsExpanded;
            // Значок показывает уровень: тэг, запись или папка полей внутри записи.
            if(data.Kind == NodeKind.Entry) return open ? "\u25BD " : "\u25B7 "; // ▽ ▷
            if(data.Kind == NodeKind.Folder) return open ? "\u2228 " : "> ";      // ∨ >
            return open ? "\u25BC " : "\u25B6 ";                                  // ▼ ▶
        }
    }
}
