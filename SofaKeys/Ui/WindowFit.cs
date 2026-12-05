using System;
using System.Windows;

namespace SofaKeys.Ui
{
    internal static class WindowFit
    {
        /// <summary>
        /// Shrinks a window to fit the screen. A 1080p TV at 200% scaling is only 540 units tall,
        /// so the design sizes would otherwise run off the bottom.
        /// </summary>
        public static void FitToWorkArea(Window w, double margin = 40)
        {
            Rect work = SystemParameters.WorkArea;
            double maxW = Math.Max(320, work.Width - margin);
            double maxH = Math.Max(300, work.Height - margin);
            w.MinWidth = Math.Min(w.MinWidth, maxW);
            w.MinHeight = Math.Min(w.MinHeight, maxH);
            w.Width = Math.Min(w.Width, maxW);
            w.Height = Math.Min(w.Height, maxH);
        }
    }
}
