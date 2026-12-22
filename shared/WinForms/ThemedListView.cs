using System.Drawing;
using System.Windows.Forms;

namespace WUH.Shared
{
    /// <summary>A details-view ListView whose header and rows follow the design-system theme.</summary>
    public sealed class ThemedListView : ListView
    {
        private readonly Theme _theme;

        public ThemedListView(Theme theme)
        {
            _theme = theme;
            View = View.Details;
            FullRowSelect = true;
            HideSelection = false;
            MultiSelect = false;
            BorderStyle = BorderStyle.FixedSingle;
            HeaderStyle = ColumnHeaderStyle.Nonclickable;
            BackColor = theme.InputBackground;
            ForeColor = theme.Text;
            OwnerDraw = true;
            DoubleBuffered = true;
        }

        protected override void OnDrawColumnHeader(DrawListViewColumnHeaderEventArgs e)
        {
            using (var bg = new SolidBrush(_theme.Surface))
                e.Graphics.FillRectangle(bg, e.Bounds);
            using (var line = new Pen(_theme.Border))
                e.Graphics.DrawLine(line, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
            var font = new Font(Font, FontStyle.Bold);
            TextRenderer.DrawText(e.Graphics, e.Header.Text, font, Rectangle.Inflate(e.Bounds, -6, 0), _theme.Text,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        protected override void OnDrawItem(DrawListViewItemEventArgs e) { }

        /// <summary>The last column always fills the remaining width, so no unthemed header area shows.</summary>
        public void FillLastColumn()
        {
            if (Columns.Count > 0 && IsHandleCreated) Columns[Columns.Count - 1].Width = -2;
        }

        protected override void OnHandleCreated(System.EventArgs e)
        {
            base.OnHandleCreated(e);
            FillLastColumn();
        }

        protected override void OnClientSizeChanged(System.EventArgs e)
        {
            base.OnClientSizeChanged(e);
            FillLastColumn();
        }

        protected override void OnDrawSubItem(DrawListViewSubItemEventArgs e)
        {
            var selected = e.Item.Selected;
            using (var bg = new SolidBrush(selected ? _theme.Primary : _theme.InputBackground))
                e.Graphics.FillRectangle(bg, e.Bounds);
            var color = selected ? _theme.OnPrimary : (e.ColumnIndex == 0 ? _theme.Text : _theme.MutedText);
            TextRenderer.DrawText(e.Graphics, e.SubItem.Text, Font, Rectangle.Inflate(e.Bounds, -6, 0), color,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
    }
}
