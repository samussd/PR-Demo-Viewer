using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace PRDemoViewer
{
    // Asks for the password a live round's server set. What is typed stays in memory only (MainWindow.Live.cs).
    sealed class PasswordWindow : Window
    {
        readonly PasswordBox box;

        public string Password => box.Password;

        public PasswordWindow(string server, bool wrong)
        {
            Title = "PR Demo Viewer";
            Width = 440;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            Background = Brush("Back");
            Foreground = Brush("Text");
            FontFamily = new FontFamily("Segoe UI");
            FontSize = 14;
            UseLayoutRounding = true;

            var all = new StackPanel { Margin = new Thickness(24, 22, 24, 20) };
            all.Children.Add(new TextBlock { Text = Texts.LivePasswordAsk, FontSize = 18, FontWeight = FontWeights.SemiBold,
                                             TextWrapping = TextWrapping.Wrap });
            all.Children.Add(new TextBlock { Text = server, Foreground = Brush("Soft"), Margin = new Thickness(0, 6, 0, 0),
                                             TextTrimming = TextTrimming.CharacterEllipsis });
            if (wrong)
                all.Children.Add(new TextBlock { Text = Texts.LivePasswordWrong, Foreground = Brush("Warn"), Margin = new Thickness(0, 12, 0, 0) });
            box = new PasswordBox
            {
                Margin = new Thickness(0, 14, 0, 0), Padding = new Thickness(8, 6, 8, 6), Background = Brush("Back"),
                Foreground = Brush("Text"), CaretBrush = Brush("Text"), BorderBrush = Brush("Line"), SelectionBrush = Brush("Accent"),
                MaxLength = 256,
            };
            AutomationPropertiesName(box, Texts.LivePasswordAsk);
            all.Children.Add(box);

            var ok = new Button { Content = Texts.Watch, Style = (Style)FindResource("Quiet"), BorderBrush = Brush("Accent"), IsDefault = true };
            ok.Click += (s, e) => { if (box.Password.Length > 0) DialogResult = true; };
            var cancel = new Button { Content = Texts.Cancel, Style = (Style)FindResource("Quiet"), Margin = new Thickness(8, 0, 0, 0), IsCancel = true };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                                           Margin = new Thickness(0, 20, 0, 0) };
            buttons.Children.Add(ok);
            buttons.Children.Add(cancel);
            all.Children.Add(buttons);
            Content = all;
            Loaded += (s, e) => box.Focus();
        }

        static void AutomationPropertiesName(DependencyObject element, string name) =>
            System.Windows.Automation.AutomationProperties.SetName(element, name);

        Brush Brush(string name) => (Brush)FindResource(name);
    }
}
