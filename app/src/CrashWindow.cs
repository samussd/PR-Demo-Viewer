using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace PRDemoViewer
{
    // Shown when a demo, or this program, closed with an error: where its report is and what to do with it.
    sealed class CrashWindow : Window
    {
        public CrashWindow(string title, string report, string discord)
        {
            Title = "PR Demo Viewer";
            Width = 560;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ShowInTaskbar = false;
            Background = Brush("Back");
            Foreground = Brush("Text");
            FontFamily = new FontFamily("Segoe UI");
            FontSize = 14;
            UseLayoutRounding = true;

            var heading = new TextBlock { Text = title, FontSize = 18, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
            var text = new StackPanel();
            text.Children.Add(heading);
            text.Children.Add(Line(Texts.CrashSend(discord), 12));
            TextBlock file = Line(System.IO.Path.GetFileName(report), 10);
            file.Foreground = Brush("Accent");
            file.FontWeight = FontWeights.SemiBold;
            text.Children.Add(file);
            text.Children.Add(Line(Texts.CrashContents, 12));
            TextBlock later = Line(Texts.CrashLater, 12);
            later.Foreground = Brush("Soft");
            later.FontSize = 12;
            text.Children.Add(later);

            var open = new Button { Content = Texts.OpenFolder, Style = (Style)FindResource("Quiet"), BorderBrush = Brush("Accent"), IsDefault = true };
            open.Click += (s, e) => DialogResult = true;
            var close = new Button { Content = Texts.KeysClose, Style = (Style)FindResource("Quiet"), Margin = new Thickness(8, 0, 0, 0), IsCancel = true };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                                           Margin = new Thickness(0, 20, 0, 0) };
            buttons.Children.Add(open);
            buttons.Children.Add(close);

            var mark = new TextBlock { Style = (Style)FindResource("Symbol"), Text = ((char)0xE7BA).ToString(), FontSize = 24, Foreground = Brush("Warn"),
                                       VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 16, 0) };
            var body = new DockPanel();
            DockPanel.SetDock(mark, Dock.Left);
            body.Children.Add(mark);
            body.Children.Add(text);
            var all = new StackPanel { Margin = new Thickness(24, 22, 24, 20) };
            all.Children.Add(body);
            all.Children.Add(buttons);
            Content = all;
        }

        static TextBlock Line(string text, double above) =>
            new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, above, 0, 0) };

        Brush Brush(string name) => (Brush)FindResource(name);
    }
}
