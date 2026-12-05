using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace SofaKeys.Views
{
    /// <summary>Small themed question box with up to three buttons. Returns the chosen button's result, or null.</summary>
    internal sealed class ChoiceDialog : Window
    {
        private string? _result;

        private ChoiceDialog(Window? owner, string title, string message, (string Label, string Result, bool Primary)[] buttons,
                             (string Label, string Result)? link = null)
        {
            if (owner != null)
            {
                Owner = owner;
                Topmost = owner.Topmost;
                WindowStartupLocation = WindowStartupLocation.CenterOwner;
            }
            else
            {
                // No owner (e.g. the launch rating prompt): centre on screen, above the keyboard.
                Topmost = true;
                WindowStartupLocation = WindowStartupLocation.CenterScreen;
            }
            Title = title;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            SizeToContent = SizeToContent.WidthAndHeight;
            ShowInTaskbar = false;
            BorderThickness = new Thickness(1);
            SetResourceReference(BackgroundProperty, "WindowBg");
            SetResourceReference(BorderBrushProperty, "SwitchOff");
            SetResourceReference(FontFamilyProperty, "UiFont");

            var root = new StackPanel { Margin = new Thickness(22, 18, 22, 18), MaxWidth = 440 };

            var heading = new TextBlock { Text = title, FontSize = 17, FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.Wrap };
            heading.SetResourceReference(TextBlock.ForegroundProperty, "Fg");
            root.Children.Add(heading);

            var body = new TextBlock { Text = message, FontSize = 13.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 18) };
            body.SetResourceReference(TextBlock.ForegroundProperty, "FgMuted");
            root.Children.Add(body);

            var row = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right }; // wraps if there are many buttons
            foreach (var (label, result, primary) in buttons)
            {
                var b = new Button { Content = label, Style = (Style)Application.Current.Resources["PlainButton"], MinWidth = 84 };
                if (primary)
                {
                    b.SetResourceReference(BackgroundProperty, "Accent");
                    b.SetResourceReference(ForegroundProperty, "OnAccent");
                    b.IsDefault = true;
                }
                b.Click += (_, _) => { _result = result; DialogResult = true; };
                row.Children.Add(b);
            }
            root.Children.Add(row);

            // Optional small text link under the buttons (for example "Don't ask again").
            if (link.HasValue)
            {
                var (linkLabel, linkResult) = link.Value;
                var text = new TextBlock { Text = linkLabel, FontSize = 12, Cursor = Cursors.Hand, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 2, 0) };
                text.SetResourceReference(TextBlock.ForegroundProperty, "FgMuted");
                text.MouseEnter += (_, _) => text.TextDecorations = TextDecorations.Underline;
                text.MouseLeave += (_, _) => text.TextDecorations = null;
                text.MouseLeftButtonDown += (_, e) => { e.Handled = true; _result = linkResult; DialogResult = true; }; // handled first, so the box doesn't start a drag
                System.Windows.Automation.AutomationProperties.SetName(text, linkLabel);
                root.Children.Add(text);
            }
            Content = root;

            MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };
            PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; DialogResult = false; } };
        }

        public static string? Ask(Window? owner, string title, string message, params (string Label, string Result, bool Primary)[] buttons)
        {
            var d = new ChoiceDialog(owner, title, message, buttons);
            return d.ShowDialog() == true ? d._result : null;
        }

        /// <summary>As <see cref="Ask"/>, with a small text link under the buttons that returns its own result.</summary>
        public static string? AskWithLink(Window? owner, string title, string message, (string Label, string Result) link,
                                          params (string Label, string Result, bool Primary)[] buttons)
        {
            var d = new ChoiceDialog(owner, title, message, buttons, link);
            return d.ShowDialog() == true ? d._result : null;
        }
    }
}
