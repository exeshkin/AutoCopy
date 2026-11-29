using System;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

namespace Autocopy
{
    /// <summary>Single-instance About window: repeated calls activate the existing one instead of opening a copy.</summary>
    internal sealed class AboutForm : Form
    {
        public AboutForm(string product, string version, string body, string email)
        {
            Text = S.MenuAbout + " — " + product;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterScreen;
            TopMost = true;
            Font = new Font("Segoe UI", 9.5f);
            ClientSize = new Size(500, 296);
            KeyPreview = true;
            KeyDown += delegate(object s, KeyEventArgs e) { if (e.KeyCode == Keys.Escape) Close(); };

            PictureBox icon = new PictureBox();
            icon.Image = Icons.Draw(IconKind.Normal, 40);
            icon.Location = new Point(16, 16);
            icon.Size = new Size(40, 40);
            Controls.Add(icon);

            Label name = new Label();
            name.Text = product;
            name.Font = new Font("Segoe UI", 14f, FontStyle.Bold);
            name.Location = new Point(72, 14);
            name.AutoSize = true;
            Controls.Add(name);

            Label ver = new Label();
            ver.Text = version;
            ver.ForeColor = Color.DimGray;
            ver.Location = new Point(74, 44);
            ver.AutoSize = true;
            Controls.Add(ver);

            Label text = new Label();
            text.Text = body;
            text.Location = new Point(16, 76);
            text.Size = new Size(468, 168);
            Controls.Add(text);

            LinkLabel mail = new LinkLabel();
            mail.Text = S.MenuContact + " " + email;
            mail.Location = new Point(16, 258);
            mail.AutoSize = true;
            mail.LinkArea = new LinkArea(S.MenuContact.Length + 1, email.Length);
            mail.LinkClicked += delegate
            {
                try { Process.Start("mailto:" + email); }
                catch (Exception ex) { Log.Error("mailto", ex); }
            };
            Controls.Add(mail);
        }
    }
}
