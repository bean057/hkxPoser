using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace hkxPoser
{
    /// Frame timeline: current frame, Mark In and the edit range (Mark In .. current frame).
    /// Click or drag to change the frame. Never takes keyboard focus (keys go to the main window).
    public class TimelineControl : Control
    {
        int frameCount = 1;
        int value;
        int markIn = -1;

        public event EventHandler ValueChanged;

        public TimelineControl()
        {
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint
                | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            TabStop = false;
            Height = 38;
            BackColor = Color.FromArgb(236, 236, 236);
            Font = new Font("Segoe UI", 7.5f);
        }

        public int FrameCount
        {
            get { return frameCount; }
            set
            {
                frameCount = Math.Max(1, value);
                if (this.value > frameCount - 1)
                    Value = frameCount - 1;
                Invalidate();
            }
        }

        public int Value
        {
            get { return value; }
            set
            {
                int v = Math.Max(0, Math.Min(frameCount - 1, value));
                if (v == this.value)
                    return;
                this.value = v;
                Invalidate();
                ValueChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        /// -1 = not set
        public int MarkIn
        {
            get { return markIn; }
            set { markIn = value; Invalidate(); }
        }

        const int Pad = 10;
        const int TrackTop = 12;
        const int TrackHeight = 8;

        float X(int frame)
        {
            float w = Math.Max(1, Width - 2 * Pad);
            return Pad + (frameCount <= 1 ? 0 : w * frame / (frameCount - 1));
        }

        int FrameAt(int x)
        {
            float w = Math.Max(1, Width - 2 * Pad);
            return (int)Math.Round((x - Pad) / w * (frameCount - 1));
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left)
            {
                Capture = true;
                Value = FrameAt(e.X);
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (e.Button == MouseButtons.Left && Capture)
                Value = FrameAt(e.X);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            Capture = false;
        }

        static int TickStep(float pixelsPerFrame, float minPixels)
        {
            foreach (int s in new[] { 1, 2, 5, 10, 20, 50, 100, 200, 500, 1000, 2000, 5000 })
                if (s * pixelsPerFrame >= minPixels)
                    return s;
            return 10000;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(BackColor);

            float left = X(0), right = X(frameCount - 1);
            var track = new RectangleF(left, TrackTop, Math.Max(1, right - left), TrackHeight);

            using (var b = new SolidBrush(Color.White))
                g.FillRectangle(b, track);

            // edit range: Mark In .. current frame
            if (markIn >= 0 && markIn < frameCount)
            {
                bool valid = markIn <= value;
                float a = X(Math.Min(markIn, value)), c = X(Math.Max(markIn, value));
                using (var b = new SolidBrush(valid ? Color.FromArgb(150, 110, 170, 240) : Color.FromArgb(150, 240, 120, 110)))
                    g.FillRectangle(b, a, TrackTop, Math.Max(2, c - a), TrackHeight);
            }

            using (var p = new Pen(Color.Gray))
                g.DrawRectangle(p, track.X, track.Y, track.Width, track.Height);

            // ticks and labels
            float ppf = frameCount <= 1 ? Width : (right - left) / (frameCount - 1);
            int major = TickStep(ppf, 45);
            int minor = TickStep(ppf, 6);
            using (var p = new Pen(Color.DarkGray))
            using (var tb = new SolidBrush(Color.DimGray))
            {
                for (int f = 0; f < frameCount; f += minor)
                {
                    bool isMajor = f % major == 0;
                    float x = X(f);
                    g.DrawLine(p, x, TrackTop + TrackHeight, x, TrackTop + TrackHeight + (isMajor ? 5 : 2));
                    if (isMajor)
                    {
                        string s = f.ToString();
                        SizeF sz = g.MeasureString(s, Font);
                        float tx = Math.Max(0, Math.Min(Width - sz.Width, x - sz.Width / 2));
                        g.DrawString(s, Font, tb, tx, TrackTop + TrackHeight + 5);
                    }
                }
            }

            // Mark In: green flag above the track
            if (markIn >= 0 && markIn < frameCount)
            {
                float x = X(markIn);
                using (var b = new SolidBrush(Color.FromArgb(40, 150, 60)))
                {
                    g.FillPolygon(b, new[] { new PointF(x - 5, 1), new PointF(x + 5, 1), new PointF(x, TrackTop - 1) });
                    using (var p = new Pen(b, 2))
                        g.DrawLine(p, x, TrackTop - 1, x, TrackTop + TrackHeight);
                }
            }

            // current frame
            {
                float x = X(value);
                using (var p = new Pen(Color.FromArgb(200, 30, 30), 2))
                    g.DrawLine(p, x, 2, x, TrackTop + TrackHeight + 4);
                using (var b = new SolidBrush(Color.FromArgb(200, 30, 30)))
                    g.FillEllipse(b, x - 4, TrackTop, 8, TrackHeight);
            }
        }
    }
}
