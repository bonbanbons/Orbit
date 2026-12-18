using System.Drawing;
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
        var bg = Color.FromArgb(14, 15, 18);
        var ink = Color.FromArgb(246, 246, 250);
        var muted = Color.FromArgb(185, 187, 201);
        var lime = Color.FromArgb(203, 248, 128);
        var stage = new Panel { Dock = DockStyle.Fill, BackColor = bg, AutoScroll = true };
        welcome = stage;
        Controls.Add(stage);
        stage.BringToFront();
        int Px(int n) => (int)Math.Round(n * DeviceDpi / 96d);
        var card = new Panel { Size = new Size(Px(540), Px(423)), BackColor = bg };
        stage.Controls.Add(card);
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
                ForeColor = color, Bounds = new Rectangle(0, Px(top), card.Width, Px(height)) };
            card.Controls.Add(label);
            return label;
        }
        Button ActionButton(string name, int top, bool primary)
        {
            var button = new Button { Text = name, AccessibleName = name, TextAlign = ContentAlignment.MiddleCenter,
                Bounds = new Rectangle(Px(91), Px(top), Px(358), Px(50)), Cursor = Cursors.Hand,
                FlatStyle = FlatStyle.Flat, Font = new Font("Segoe UI", 11, FontStyle.Bold),
                BackColor = primary ? lime : Color.FromArgb(31, 32, 40),
                ForeColor = primary ? Color.FromArgb(22, 31, 11) : ink };
            button.FlatAppearance.BorderSize = 0;
            card.Controls.Add(button);
            return button;
        }
        using var stream = typeof(OrbitForm).Assembly.GetManifestResourceStream("Orbit.Web.orbit.ico");
        if(stream is not null)
        {
            using var logo = new Icon(stream, 128, 128);
            var mark = new PictureBox { Image = logo.ToBitmap(), SizeMode = PictureBoxSizeMode.Zoom,
                Bounds = new Rectangle(Px(234), Px(2), Px(72), Px(72)) };
            mark.Disposed += (_, _) => mark.Image?.Dispose();
            card.Controls.Add(mark);
        }
        var title = Caption("Welcome to Orbit", 80, 57, 26, ink, true);
        var body = Caption("Track osu!stable and lazer scores, review your replays\nand build practice maps from your play history.", 140, 61, 11, muted);
        var connectButton = ActionButton("Connect osu!", 224, true);
        var secondary = ActionButton("Use local replays", 285, false);
        var note = Caption("Approve access on osu.ppy.sh. Your login is saved on this PC.", 351, 46, 9.5f, muted);
        string? pendingUrl = null;
        var copy = new LinkLabel { Text = "Copy sign-in link", LinkColor = lime, ActiveLinkColor = ink, Visible = false,
            TextAlign = ContentAlignment.MiddleCenter, Bounds = new Rectangle(0, Px(394), card.Width, Px(27)),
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
