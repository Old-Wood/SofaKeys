using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using SofaKeys.Services;
using SofaKeys.Settings;

namespace SofaKeys.Views
{
    /// <summary>
    /// "Send feedback": one themed box (same look as the Reset box). Pick Problem, Feature idea or Feedback at the top;
    /// the title, subject and prompts follow. Opens the user's mail app with the message ready, or copies it.
    /// Nothing is sent by the app.
    /// </summary>
    internal sealed class FeedbackDialog : Window
    {
        private readonly AppSettings _settings;
        private FeedbackKind _kind;
        private readonly TextBlock _heading = new() { FontSize = 17, FontWeight = FontWeights.Bold };
        private readonly List<(Button Button, FeedbackKind Kind)> _kindButtons = new();
        private readonly CheckBox _details = new();
        private readonly TextBox _preview = new();
        private readonly Button _logLink;
        private readonly Button _copyButton = new();
        private readonly TextBlock _status = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0), Visibility = Visibility.Collapsed };
        private readonly DispatcherTimer _copiedTimer = new() { Interval = TimeSpan.FromSeconds(2) };

        private FeedbackDialog(Window? owner, AppSettings settings, FeedbackKind kind, bool details)
        {
            _settings = settings;
            _kind = kind;
            if (owner != null)
            {
                Owner = owner;
                Topmost = owner.Topmost;
                WindowStartupLocation = WindowStartupLocation.CenterOwner;
            }
            else
            {
                Topmost = true;
                WindowStartupLocation = WindowStartupLocation.CenterScreen;
            }
            Title = "Send feedback";
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            SizeToContent = SizeToContent.Height;
            Width = 460;
            ShowInTaskbar = false;
            BorderThickness = new Thickness(1);
            SetResourceReference(BackgroundProperty, "WindowBg");
            SetResourceReference(BorderBrushProperty, "SwitchOff");
            SetResourceReference(FontFamilyProperty, "UiFont");

            var root = new StackPanel { Margin = new Thickness(22, 18, 22, 18) };

            _heading.SetResourceReference(TextBlock.ForegroundProperty, "Fg");
            root.Children.Add(_heading);

            // Problem | Feature idea | Feedback
            var kinds = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(3), Margin = new Thickness(0, 12, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
            kinds.SetResourceReference(Border.BackgroundProperty, "InsetBg");
            var kindRow = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var (label, k) in new[] { ("Problem", FeedbackKind.Problem), ("Feature idea", FeedbackKind.Feature), ("Feedback", FeedbackKind.Feedback) })
            {
                var b = new Button { Content = label, Style = (Style)Application.Current.Resources["PlainButton"], Margin = new Thickness(0), Padding = new Thickness(12, 5, 12, 5), FontSize = 12.5 };
                b.Click += (_, _) => SetKind(k);
                AutomationName(b, label);
                kindRow.Children.Add(b);
                _kindButtons.Add((b, k));
            }
            kinds.Child = kindRow;
            root.Children.Add(kinds);

            var intro = new TextBlock { Text = $"This opens your email app with a message ready to send to {Feedback.Address}.", FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 8) };
            intro.SetResourceReference(TextBlock.ForegroundProperty, "FgMuted");
            root.Children.Add(intro);

            // Details: ticked by default (the user can untick), and always shown in the preview below.
            var detailsLabel = new TextBlock { Text = "Include app and device details (never anything you type)", FontSize = 13, TextWrapping = TextWrapping.Wrap };
            detailsLabel.SetResourceReference(TextBlock.ForegroundProperty, "Fg");
            _details.Style = (Style)Application.Current.Resources["CTickRow"];
            _details.Content = detailsLabel;
            _details.IsChecked = details;
            root.Children.Add(_details);

            var links = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(2, 2, 0, 0) };
            _logLink = Link("Open log folder", Feedback.OpenLogFolder);
            links.Children.Add(_logLink);
            root.Children.Add(links);

            _preview.IsReadOnly = true;
            _preview.TextWrapping = TextWrapping.Wrap;
            _preview.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            _preview.MaxHeight = 230;
            _preview.Margin = new Thickness(0, 8, 0, 0);
            _preview.Padding = new Thickness(8, 6, 8, 6);
            _preview.FontFamily = new FontFamily("Consolas");
            _preview.FontSize = 11.5;
            _preview.BorderThickness = new Thickness(0);
            _preview.Visibility = Visibility.Visible; // the whole email, always on show
            _preview.SetResourceReference(BackgroundProperty, "CardBg");
            _preview.SetResourceReference(ForegroundProperty, "Fg");
            root.Children.Add(_preview);

            var row = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
            var open = new Button { Content = "Open email", Style = (Style)Application.Current.Resources["PlainButton"], MinWidth = 96, IsDefault = true };
            open.SetResourceReference(BackgroundProperty, "Accent");
            open.SetResourceReference(ForegroundProperty, "OnAccent");
            open.Click += (_, _) => OpenEmail();
            _copyButton.Content = "Copy to clipboard";
            _copyButton.Style = (Style)Application.Current.Resources["PlainButton"];
            _copyButton.MinWidth = 96;
            _copyButton.Click += (_, _) => Copy();
            var cancel = new Button { Content = "Cancel", Style = (Style)Application.Current.Resources["PlainButton"], MinWidth = 84 };
            cancel.Click += (_, _) => Close();
            row.Children.Add(open);
            row.Children.Add(_copyButton);
            row.Children.Add(cancel);
            root.Children.Add(row);
            root.Children.Add(_status);

            Content = root;
            _copiedTimer.Tick += (_, _) => { _copiedTimer.Stop(); _copyButton.Content = "Copy to clipboard"; };
            _details.Checked += (_, _) => RefreshPreview();
            _details.Unchecked += (_, _) => RefreshPreview();
            MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };
            PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; Close(); } };
            SetKind(kind);
        }

        /// <summary>Show the feedback box (modal). Owner null = centred on screen, above everything (from the rating prompt).</summary>
        public static void Open(Window? owner, AppSettings settings, FeedbackKind kind = FeedbackKind.Feedback, bool details = true) =>
            new FeedbackDialog(owner, settings, kind, details).ShowDialog();

        private void SetKind(FeedbackKind kind)
        {
            _kind = kind;
            _heading.Text = Feedback.Title(kind);
            foreach (var (button, k) in _kindButtons)
            {
                bool on = k == kind;
                button.SetResourceReference(BackgroundProperty, on ? "Accent" : "InsetBg");
                button.SetResourceReference(ForegroundProperty, on ? "OnAccent" : "Fg");
            }
            _logLink.Visibility = kind == FeedbackKind.Problem ? Visibility.Visible : Visibility.Collapsed;
            _status.Visibility = Visibility.Collapsed;
            RefreshPreview();
        }

        private List<string>? DetailLines() => _details.IsChecked == true ? Feedback.Details(_settings) : null;

        /// <summary>The whole email as it will be sent or copied: To, subject, prompts, and the details if ticked.</summary>
        private void RefreshPreview()
        {
            if (_preview == null || _preview.Visibility != Visibility.Visible) return;
            _preview.Text = Feedback.CopyText(_kind, DetailLines());
        }

        private void OpenEmail()
        {
            bool ok = Feedback.OpenEmail(_kind, DetailLines());
            // The app can't tell whether a mail app really opened, so always offer the fallback.
            _status.Text = "Nothing opened? Use Copy to clipboard instead.";
            _status.SetResourceReference(TextBlock.ForegroundProperty, ok ? "FgMuted" : "Danger");
            _status.Visibility = Visibility.Visible;
        }

        private void Copy()
        {
            try
            {
                Clipboard.SetText(Feedback.CopyText(_kind, DetailLines()));
                _copyButton.Content = "Copied";
                _copiedTimer.Stop();
                _copiedTimer.Start();
            }
            catch (Exception ex)
            {
                Log.Error("Feedback copy", ex);
            }
        }

        private static Button Link(string text, Action onClick)
        {
            var b = new Button { Cursor = Cursors.Hand, HorizontalAlignment = HorizontalAlignment.Left };
            var factory = new FrameworkElementFactory(typeof(TextBlock), "T");
            factory.SetValue(TextBlock.TextProperty, text);
            factory.SetValue(TextBlock.FontSizeProperty, 12.5);
            factory.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
            factory.SetValue(TextBlock.BackgroundProperty, Brushes.Transparent);
            factory.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
            var template = new ControlTemplate(typeof(Button)) { VisualTree = factory };
            var hover = new Trigger { Property = IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(TextBlock.TextDecorationsProperty, TextDecorations.Underline, "T"));
            template.Triggers.Add(hover);
            b.Template = template;
            AutomationName(b, text);
            b.Click += (_, _) => onClick();
            return b;
        }

        private static void AutomationName(DependencyObject d, string name) => System.Windows.Automation.AutomationProperties.SetName(d, name);
    }
}
