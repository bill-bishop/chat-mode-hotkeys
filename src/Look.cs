using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Media;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ChatModeHotkeys
{
    public static class Look
    {
        public static readonly Color Back = Color.FromArgb(24, 24, 27), Panel = Color.FromArgb(38, 38, 44),
            Line = Color.FromArgb(70, 70, 80), Text = Color.FromArgb(239, 239, 241), Dim = Color.FromArgb(173, 173, 184),
            Open = Color.FromArgb(52, 199, 123), Sub = Color.FromArgb(169, 112, 255),
            Emote = Color.FromArgb(255, 176, 32), Both = Color.FromArgb(255, 105, 180), Error = Color.FromArgb(255, 100, 100);

        public static Color For(ChatController chat)
        {
            if (!chat.Ready) return Dim;
            if (chat.Current.SubOnly && chat.Current.EmoteOnly) return Both;
            return chat.Current.SubOnly ? Sub : chat.Current.EmoteOnly ? Emote : Open;
        }

        public static Icon MakeIcon(Color color)
        {
            const int size = 32;
            var png = new MemoryStream();
            using (var bitmap = new Bitmap(size, size))
            using (var g = Graphics.FromImage(bitmap))
            using (var brush = new SolidBrush(color))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var bubble = Round(new RectangleF(2, 3, 28, 21), 6)) g.FillPath(brush, bubble);
                g.FillPolygon(brush, new[] { new PointF(8, 23), new PointF(17, 23), new PointF(8, 31) });
                bitmap.Save(png, System.Drawing.Imaging.ImageFormat.Png);
            }
            // Wrapped as a one-image .ico, so there's no icon handle to free.
            var ico = new MemoryStream();
            ico.Write(new byte[] { 0, 0, 1, 0, 1, 0, size, size, 0, 0, 1, 0, 32, 0 }, 0, 14);
            ico.Write(BitConverter.GetBytes((int)png.Length), 0, 4);
            ico.Write(BitConverter.GetBytes(22), 0, 4);
            png.WriteTo(ico);
            ico.Position = 0;
            return new Icon(ico);
        }

        public static GraphicsPath Round(RectangleF r, float radius)
        {
            float d = radius * 2;
            var path = new GraphicsPath();
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        /// <summary>Keeps a window out of OBS and other screen capture (Windows 10 2004 and later).</summary>
        public static bool HideFromCapture(Form form, bool hide)
        {
            return SetWindowDisplayAffinity(form.Handle, hide ? 0x11 : 0);
        }

        [DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(IntPtr hwnd, int affinity);
    }

    /// <summary>Short tones: rising for on, falling for off, low for a problem.</summary>
    public static class Sounds
    {
        public static void Play(Tone tone)
        {
            int[] notes = tone == Tone.On ? new[] { 523, 784 } : tone == Tone.Off ? new[] { 784, 523 } : new[] { 220, 220 };
            const int rate = 22050, each = rate / 10;
            var stream = new MemoryStream();
            var w = new BinaryWriter(stream);
            int bytes = notes.Length * each * 2;
            w.Write("RIFF".ToCharArray()); w.Write(36 + bytes);
            w.Write("WAVEfmt ".ToCharArray()); w.Write(16);
            w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
            w.Write("data".ToCharArray()); w.Write(bytes);
            foreach (int note in notes)
                for (int i = 0; i < each; i++)
                    w.Write((short)(5000 * Math.Sin(2 * Math.PI * note * i / rate) * Math.Sin(Math.PI * i / each)));
            stream.Position = 0;
            new SoundPlayer(stream).Play();
        }
    }

    /// <summary>The small on-screen label. Clicks pass through it and it never takes focus from a game.</summary>
    public class Badge : Form
    {
        string text = "";
        Color color = Look.Dim;
        readonly Font font = new Font("Segoe UI Semibold", 11f);

        public Badge()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            BackColor = Look.Back;
            DoubleBuffered = true;
            Opacity = 0.9;
        }

        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams
        {
            get
            {
                var p = base.CreateParams;
                p.ExStyle |= 0x8 | 0x20 | 0x80 | 0x80000 | 0x08000000; // topmost, click-through, no Alt+Tab, layered, no focus
                return p;
            }
        }

        public void Display(string newText, Color newColor, int corner)
        {
            text = newText;
            color = newColor;
            int h = font.Height + 14;
            Size = new Size(TextRenderer.MeasureText(text, font).Width + h + 8, h);
            var old = Region;
            using (var path = Look.Round(new RectangleF(0, 0, Width, Height), h / 2f - 1)) Region = new Region(path);
            if (old != null) old.Dispose();
            var area = Screen.PrimaryScreen.WorkingArea;
            Location = new Point(corner % 2 == 0 ? area.Left + 16 : area.Right - Width - 16,
                corner < 2 ? area.Top + 16 : area.Bottom - Height - 16);
            Invalidate();
            if (!Visible) Show();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            int dot = Height / 3;
            using (var brush = new SolidBrush(color)) e.Graphics.FillEllipse(brush, dot, dot, dot, dot);
            TextRenderer.DrawText(e.Graphics, text, font, new Rectangle(dot * 2 + 4, 0, Width, Height), Look.Text,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
        }
    }
}
