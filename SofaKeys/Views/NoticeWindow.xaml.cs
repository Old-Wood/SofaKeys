using System;
using System.Windows;
using System.Windows.Threading;
using SofaKeys.Ui;

namespace SofaKeys.Views
{
    /// <summary>Short non-activating message shown above the keyboard, e.g. when an admin window blocks typing.</summary>
    public partial class NoticeWindow : Window
    {
        private readonly NoActivateHelper _helper;
        private readonly DispatcherTimer _autoHide = new() { Interval = TimeSpan.FromSeconds(10) };

        public NoticeWindow()
        {
            InitializeComponent();
            _helper = new NoActivateHelper(this, dragAndResize: false);
            ShieldIcon.Data = Icons.Get("shield");
            OkButton.Click += (_, _) => Hide();
            _autoHide.Tick += (_, _) => { _autoHide.Stop(); Hide(); };
        }

        /// <summary>Show centred just above <paramref name="anchor"/> (the keyboard), or at the bottom of the screen.</summary>
        internal void ShowAbove(Rect? anchor)
        {
            Rect work = SystemParameters.WorkArea;
            if (!IsVisible)
            {
                Show();
                UpdateLayout();
            }
            double h = ActualHeight > 0 ? ActualHeight : 140;
            if (anchor is Rect a && !a.IsEmpty)
            {
                Left = a.Left + (a.Width - Width) / 2;
                Top = Math.Max(work.Top, a.Top - h - 4);
            }
            else
            {
                Left = work.Left + (work.Width - Width) / 2;
                Top = work.Bottom - h - 24;
            }
            _helper.BringToFrontNoActivate(keepTopmost: true);
            _autoHide.Stop();
            _autoHide.Start();
        }
    }
}
