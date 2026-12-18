using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Orbit;

internal sealed partial class OrbitForm
{
    private Panel? welcome;

    private void OpenTracker()
    {
        if (welcome is null) return;
        AcceptButton = null;
        welcome.Dispose();
        welcome = null;
        view.Visible = true;
        Initialize();
    }

    // Native first launch. No game scan or embedded view is needed to start authorization.
    private void ShowWelcome(Func<string> connect, Func<string,bool> openLogin)
    {
        view.Visible = false;
        bool highContrast = SystemInformation.HighContrast;
        var bg = highContrast ? SystemColors.Window : Color.FromArgb(9, 9, 16);
        var ink = highContrast ? SystemColors.WindowText : Color.FromArgb(248, 246, 255);
        var muted = highContrast ? ink : Color.FromArgb(216, 211, 231);
        var accent = highContrast ? SystemColors.HotTrack : Color.FromArgb(249, 152, 237);
        var stage = new Panel { Dock = DockStyle.Fill, BackColor = bg, AutoScroll = true };
        welcome = stage;
        Controls.Add(stage);
        stage.BringToFront();
        int Px(int n) => (int)Math.Round(n * DeviceDpi / 96d);
        var card = new Panel { Size = new Size(Px(540), Px(455)), BackColor = bg };
        stage.Controls.Add(card);
        if (!highContrast)
        {
            card.Paint += (_, e) =>
            {
                var bounds = Rectangle.Inflate(card.ClientRectangle, -1, -1);
                if (bounds.Width < 1 || bounds.Height < 1) return;
                using var panel = new GraphicsPath();
                panel.AddRoundedRectangle(bounds, new Size(Px(18), Px(18)));
                using var fill = new LinearGradientBrush(bounds, Color.FromArgb(45, 25, 58), Color.FromArgb(20, 18, 31), 65f);
                using var border = new Pen(Color.FromArgb(86, 63, 107));
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                e.Graphics.FillPath(fill, panel);
                e.Graphics.DrawPath(border, panel);
            };
        }
        void LayoutCard()
        {
            card.Location = new Point(Math.Max(0, (stage.ClientSize.Width - card.Width) / 2),
                Math.Max(0, (stage.ClientSize.Height - card.Height) / 2));
        }
        stage.Resize += (_, _) => LayoutCard();
        LayoutCard();
        Label Caption(string text, int top, int height, float pt, Color color, bool bold = false)
        {
            var label = new Label { Text = text, TextAlign = ContentAlignment.MiddleCenter,
                Font = new Font("Segoe UI", pt, bold ? FontStyle.Bold : FontStyle.Regular),
                BackColor = Color.Transparent, ForeColor = color,
                Bounds = new Rectangle(Px(12), Px(top + 16), card.Width - Px(24), Px(height)) };
            card.Controls.Add(label);
            return label;
        }
        Button ActionButton(string name, int top, bool primary)
        {
            var button = new Button { Text = name, AccessibleName = name, TextAlign = ContentAlignment.MiddleCenter,
                Bounds = new Rectangle(Px(91), Px(top + 16), Px(358), Px(50)), Cursor = Cursors.Hand,
                FlatStyle = highContrast ? FlatStyle.System : FlatStyle.Flat,
                Font = new Font("Segoe UI", 11, FontStyle.Bold),
                BackColor = primary ? accent : Color.FromArgb(36, 32, 51),
                ForeColor = primary ? Color.FromArgb(37, 9, 41) : ink };
            button.FlatAppearance.BorderSize = primary ? 0 : 1;
            button.FlatAppearance.BorderColor = Color.FromArgb(143, 124, 173);
            button.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(255, 199, 244) : Color.FromArgb(52, 41, 72);
            button.FlatAppearance.MouseDownBackColor = primary ? Color.FromArgb(227, 143, 255) : Color.FromArgb(61, 32, 80);
            card.Controls.Add(button);
            return button;
        }
        using var stream = typeof(OrbitForm).Assembly.GetManifestResourceStream("Orbit.Web.orbit.ico");
        if(stream is not null)
        {
            using var logo = new Icon(stream, 128, 128);
            var mark = new PictureBox { Image = logo.ToBitmap(), SizeMode = PictureBoxSizeMode.Zoom,
                BackColor = Color.Transparent, Bounds = new Rectangle(Px(234), Px(18), Px(72), Px(72)) };
            mark.Disposed += (_, _) => mark.Image?.Dispose();
            card.Controls.Add(mark);
        }
        var title = Caption("Welcome to Orbit", 80, 57, 26, ink, true);
        var body = Caption("Review your osu!stable and lazer replays.\nBuild practice maps from the patterns you miss.", 140, 61, 12, muted);
        var connectButton = ActionButton("Connect osu!", 224, true);
        var secondary = ActionButton("Use local replays", 285, false);
        var note = Caption("Approve access on osu.ppy.sh. Your login is saved on this PC.", 348, 46, 10.5f, muted);
        string? pendingUrl = null;
        var copy = new LinkLabel { Text = "Copy sign-in link", LinkColor = accent, ActiveLinkColor = ink, Visible = false,
            BackColor = Color.Transparent, TextAlign = ContentAlignment.MiddleCenter,
            Bounds = new Rectangle(Px(12), Px(410), card.Width - Px(24), Px(27)),
            Font = new Font("Segoe UI", 10) };
        card.Controls.Add(copy);
        copy.LinkClicked += (_, _) =>
        {
            if(pendingUrl == null) return;
            try { Clipboard.SetText(pendingUrl); note.Text = "Link copied. Open it in a browser on this PC. Keep the link private."; }
            catch { note.Text = "Clipboard unavailable. Try opening osu! again."; }
        };
        secondary.Click += (_, _) => OpenTracker();
        connectButton.Click += (_, _) =>
        {
            try
            {
                pendingUrl = connect();
                bool opened = openLogin(pendingUrl);
                title.Text = "Connect your account";
                body.Text = "Approve Orbit on osu.ppy.sh. Leave this window open.\nYour scores will appear here automatically.";
                note.Text = opened ? "If your browser didn’t open, copy the link below." : "Windows couldn’t open a browser. Copy the link below.";
                copy.Visible = true;
                connectButton.Text = "Open osu! again";
                connectButton.AccessibleName = connectButton.Text;
                AcceptButton = null;
            }
            catch { note.Text = "Couldn’t start sign-in. Try again or use local replays."; }
        };
        AcceptButton = connectButton;
        connectButton.Select();
    }
}
