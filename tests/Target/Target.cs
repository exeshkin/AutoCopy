using System;
using System.Drawing;
using System.Windows.Forms;

namespace AutocopyTarget
{
    /// <summary>
    /// A fixed test window for the Autocopy smoke test: two fields with predictable (monospaced) text,
    /// borderless so that simulated click coordinates can be computed from the window rectangle,
    /// always on top so that simulated clicks always land in it.
    /// Both field contents are mirrored into the window title, which is the easiest thing for the
    /// test script to read.
    /// </summary>
    internal sealed class TargetForm : Form
    {
        public const string TextA = "0123456789 ABCDEFGHIJ KLMNOPQRST UVWXYZ";

        private readonly TextBox _fieldA, _fieldB;

        public TargetForm()
        {
            Text = "Autocopy Test Target";
            ClientSize = new Size(660, 220);
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            Location = new Point(80, 80);
            TopMost = true;

            Label labelA = new Label();
            labelA.Text = "Поле A (копирование):";
            labelA.Left = 12;
            labelA.Top = 6;
            labelA.AutoSize = true;

            _fieldA = new TextBox();
            _fieldA.Name = "FieldA";
            _fieldA.Left = 12;
            _fieldA.Top = 25;
            _fieldA.Width = 630;
            _fieldA.Font = new Font("Consolas", 10f);
            _fieldA.Text = TextA;

            Label labelB = new Label();
            labelB.Text = "Поле B (вставка):";
            labelB.Left = 12;
            labelB.Top = 52;
            labelB.AutoSize = true;

            _fieldB = new TextBox();
            _fieldB.Name = "FieldB";
            _fieldB.Left = 12;
            _fieldB.Top = 70;
            _fieldB.Width = 630;
            _fieldB.Height = 130;
            _fieldB.Multiline = true;
            _fieldB.Font = new Font("Consolas", 10f);

            Controls.AddRange(new Control[] { labelA, _fieldA, labelB, _fieldB });

            _fieldA.TextChanged += delegate { UpdateTitle(); };
            _fieldB.TextChanged += delegate { UpdateTitle(); };
            UpdateTitle();
        }

        private void UpdateTitle()
        {
            Text = "Autocopy Test Target |B=[" + _fieldB.Text + "]|A=[" + _fieldA.Text + "]";
        }
    }

    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            Application.EnableVisualStyles();
            Application.Run(new TargetForm());
        }
    }
}
