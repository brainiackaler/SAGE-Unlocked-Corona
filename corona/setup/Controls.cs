using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace CoronaPack
{
    internal static class Palette
    {
        internal static readonly Color Ink = Color.FromArgb(23, 44, 60);
        internal static readonly Color Muted = Color.FromArgb(75, 96, 109);
        internal static readonly Color Accent = Color.FromArgb(0, 112, 99);
        internal static readonly Color Pale = Color.FromArgb(229, 246, 242);
        internal static readonly Color Edge = Color.FromArgb(213, 224, 225);
        internal static readonly Color Error = Color.FromArgb(162, 54, 39);
    }

    // Leave the native drop-down, keyboard navigation and item selection intact.
    internal sealed class ChoiceBox : ComboBox
    {
        internal ChoiceBox()
        {
            DropDownStyle = ComboBoxStyle.DropDownList;
            SetStyle(ControlStyles.ResizeRedraw |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
            Cursor = Cursors.Hand;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            // Let Windows size the native list and selection field for the form's font.
            SetStyle(ControlStyles.UserPaint,false);
            base.OnHandleCreated(e);
            SetStyle(ControlStyles.UserPaint,true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Enabled ? Color.White : Color.FromArgb(242,246,247));
            int inset = Math.Max(3,Height/3);
            using (var pen = new Pen(Focused ? Palette.Accent : Color.FromArgb(178,198,202),Math.Max(1,Height/24f)))
                g.DrawRectangle(pen,0,0,Width-1,Height-1);
            TextRenderer.DrawText(g,Text,Font,new Rectangle(inset,0,Width-inset*4,Height),
                Enabled ? Palette.Ink : Palette.Muted,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var pen = new Pen(Enabled ? Palette.Accent : Palette.Muted,Math.Max(1.5f,Height/17f)))
            {
                float x = Width-inset*1.6f, y = Height/2f, dx = Height*.15f;
                g.DrawLines(pen,new[] { new PointF(x-dx,y-.45f*dx), new PointF(x,y+.45f*dx), new PointF(x+dx,y-.45f*dx) });
            }
        }

        protected override void OnSelectedIndexChanged(EventArgs e) { base.OnSelectedIndexChanged(e); Invalidate(); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }
    }

    // A real check box keeps the standard keyboard and accessibility behaviour.
    internal sealed class Toggle : CheckBox
    {
        internal Toggle(string name)
        {
            AccessibleName = name;
            AutoSize = false;
            Cursor = Cursors.Hand;
            DoubleBuffered = true;
            SetStyle(ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var state = g.Save();
            g.ScaleTransform(Width / 56f, Height / 36f);
            Color track = !Enabled ? Palette.Edge : Checked ? Palette.Accent : Color.FromArgb(114, 131, 144);
            using (var p = new Pen(track, 24) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                g.DrawLine(p, 17, 18, 39, 18);
            g.FillEllipse(Brushes.White, Checked ? 30 : 8, 9, 18, 18);
            if (Checked && Enabled)
            {
                using (var p = new Pen(Palette.Accent, 1.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    g.DrawLines(p, new[] { new Point(35,18), new Point(38,21), new Point(43,15) });
            }
            g.Restore(state);
            if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, ClientRectangle);
        }

        protected override void OnCheckedChanged(EventArgs e) { base.OnCheckedChanged(e); Invalidate(); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
    }

    internal sealed class SettingIcon : Control
    {
        readonly int kind;
        internal SettingIcon(int kind) { this.kind = kind; TabStop = false; DoubleBuffered = true; }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.ScaleTransform(Width / 40f, Height / 40f);
            using (var fill = new SolidBrush(Palette.Pale)) g.FillEllipse(fill, 1, 1, 38, 38);
            using (var p = new Pen(Palette.Accent, 1.9f) {
                StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                switch (kind)
                {
                    case 0:
                        g.DrawArc(p, 10, 12, 20, 20, 158, 224);
                        g.DrawLine(p, 20, 23, 25, 17);
                        g.DrawLine(p, 16, 26, 24, 26);
                        break;
                    case 1:
                        g.DrawEllipse(p, 11, 11, 14, 14);
                        g.DrawLine(p, 23, 23, 29, 29);
                        g.DrawLine(p, 15, 18, 21, 18);
                        g.DrawLine(p, 18, 15, 18, 21);
                        break;
                    case 2:
                        g.DrawLine(p, 12, 28, 28, 12);
                        g.DrawLines(p, new[] { new Point(20,12), new Point(28,12), new Point(28,20) });
                        g.DrawLines(p, new[] { new Point(12,20), new Point(12,28), new Point(20,28) });
                        break;
                    default:
                        g.DrawPolygon(p, new[] {
                            new Point(17,11), new Point(23,11), new Point(23,17), new Point(29,17),
                            new Point(29,23), new Point(23,23), new Point(23,29), new Point(17,29),
                            new Point(17,23), new Point(11,23), new Point(11,17), new Point(17,17) });
                        break;
                }
            }
        }
    }
}
