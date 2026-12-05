using System;
using System.Windows;
using System.Windows.Input;
using SofaKeys.Settings;
using SofaKeys.Ui;

namespace SofaKeys.Views
{
    /// <summary>
    /// Small see-through button shown while the keyboard is hidden.
    /// Click to bring the keyboard back; drag to move it anywhere. Never takes focus.
    /// </summary>
    public partial class BubbleWindow : Window
    {
        private const double DragThreshold = 6;
        private readonly AppSettings _settings;
        private readonly Action _requestSave;
        private readonly NoActivateHelper _helper;
        private Point _downScreen;
        private double _downLeft, _downTop;
        private bool _pressed, _dragging;

        internal event Action? Clicked;

        internal BubbleWindow(AppSettings settings, Action requestSave)
        {
            InitializeComponent();
            _settings = settings;
            _requestSave = requestSave;
            _helper = new NoActivateHelper(this, dragAndResize: false);
            Glyph.Data = Icons.Get("keyboard");

            Face.MouseEnter += (_, _) => Face.Opacity = 1.0;
            Face.MouseLeave += (_, _) => { if (!_pressed) Face.Opacity = 0.85; };
            Face.MouseLeftButtonDown += OnDown;
            Face.MouseMove += OnMove;
            Face.MouseLeftButtonUp += OnUp;
            Face.LostMouseCapture += (_, _) => { _pressed = false; _dragging = false; };

            PlaceInitially();
        }

        private void PlaceInitially()
        {
            Rect work = SystemParameters.WorkArea;
            double left = _settings.BubbleLeft ?? work.Right - Width - 40;
            double top = _settings.BubbleTop ?? work.Bottom - Height - 40;
            var virt = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
            if (!virt.Contains(new Point(left + Width / 2, top + Height / 2)))
            {
                left = work.Right - Width - 40;
                top = work.Bottom - Height - 40;
            }
            Left = left;
            Top = top;
        }

        private Point ScreenDip(MouseEventArgs e)
        {
            Point p = PointToScreen(e.GetPosition(this));
            var source = PresentationSource.FromVisual(this);
            return source?.CompositionTarget != null ? source.CompositionTarget.TransformFromDevice.Transform(p) : p;
        }

        private void OnDown(object sender, MouseButtonEventArgs e)
        {
            _pressed = true;
            _dragging = false;
            _downScreen = ScreenDip(e);
            _downLeft = Left;
            _downTop = Top;
            Face.CaptureMouse();
            e.Handled = true;
        }

        private void OnMove(object sender, MouseEventArgs e)
        {
            if (!_pressed) return;
            Point now = ScreenDip(e);
            double dx = now.X - _downScreen.X, dy = now.Y - _downScreen.Y;
            if (!_dragging && Math.Abs(dx) + Math.Abs(dy) > DragThreshold) _dragging = true;
            if (_dragging)
            {
                Left = _downLeft + dx;
                Top = _downTop + dy;
            }
        }

        private void OnUp(object sender, MouseButtonEventArgs e)
        {
            if (!_pressed) return;
            bool wasDrag = _dragging;
            _pressed = false;
            _dragging = false;
            Face.ReleaseMouseCapture();
            e.Handled = true;

            if (wasDrag)
            {
                _settings.BubbleLeft = Left;
                _settings.BubbleTop = Top;
                _requestSave();
            }
            else
            {
                Clicked?.Invoke();
            }
        }

        internal void ShowNoActivate()
        {
            if (!IsVisible) Show();
            _helper.BringToFrontNoActivate(keepTopmost: true);
        }

        internal void ResetPosition()
        {
            _settings.BubbleLeft = null;
            _settings.BubbleTop = null;
            PlaceInitially();
        }
    }
}
