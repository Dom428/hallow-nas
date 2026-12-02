// Hallow NAS - the app's own dialogs (the family's, from Hallow Updates 1.3.1), instead of Windows' plain message boxes: a dimmed layer over the window with a
// themed card in the middle (a small borderless card window of its own when there's no window to sit on - tray mode). Verb buttons
// ("Install now" / "Not now"), red for anything that stops or removes something, the safe choice focused, Esc = the cancel
// choice, Enter = the focused button. Modal like a message box: Show returns only when a button is chosen.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace HallowNAS
{
    // Plain: the action is the accent button and focused. Careful: accent, but the cancel choice is focused. Danger: red, cancel focused.
    public enum AskTone { Plain, Careful, Danger }

    public class AskSpec
    {
        public string Title, Text, Go, Stay;   // Stay == null: a notice with one button
        public AskTone Tone;
        public string Icon;                    // optional: a Font Awesome name shown beside the title
        public bool Notice { get { return string.IsNullOrEmpty(Stay); } }
        public bool SafeFirst { get { return !Notice && Tone != AskTone.Plain; } }
    }

    public class AskView
    {
        public AskSpec Spec; public FrameworkElement Root, Card; public Button GoButton, StayButton, Focused;
        public readonly Dictionary<Button, Border> Rings = new Dictionary<Button, Border>();
        public bool Result;
    }

    public static class Ask
    {
        // tests and --snap: answer without showing anything (true = the action button). Never set in the real app.
        public static Func<AskSpec, bool> Answer;
        public static Action<Window, AskView> Opening;   // tests: the live dialog just before it shows (made see-through there)

        public static bool Confirm(Window owner, string title, string text, string go, string stay, AskTone tone)
        { return Show(owner, new AskSpec { Title = title, Text = text, Go = go, Stay = stay, Tone = tone }); }
        public static void Tell(Window owner, string title, string text) { Show(owner, new AskSpec { Title = title, Text = text, Go = "Close", Icon = "circle-info" }); }

        public static bool Show(Window owner, AskSpec s)
        {
            if (Answer != null) return Answer(s);
            var over = owner != null && owner.IsVisible && owner.WindowState != WindowState.Minimized && owner.Content is FrameworkElement;
            var v = Build(s, over);
            var w = new Window
            {
                Title = s.Title ?? "Hallow NAS", WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent,
                ResizeMode = ResizeMode.NoResize, ShowInTaskbar = !over, Content = v.Root, FontFamily = new FontFamily("Segoe UI"), FontSize = 12.5,
                Foreground = Ui.Res("Text"),
            };
            try { w.Icon = Program.AppIcon(); } catch { }
            if (over)
            {
                w.Owner = owner;
                var fe = (FrameworkElement)owner.Content;
                try
                {
                    var src = PresentationSource.FromVisual(owner);
                    var m = src != null && src.CompositionTarget != null ? src.CompositionTarget.TransformFromDevice : Matrix.Identity;
                    var tl = m.Transform(fe.PointToScreen(new Point(0, 0)));
                    w.Left = tl.X; w.Top = tl.Y; w.Width = Math.Max(200, fe.ActualWidth); w.Height = Math.Max(150, fe.ActualHeight);
                }
                catch { w.Owner = owner; w.WindowStartupLocation = WindowStartupLocation.CenterOwner; w.SizeToContent = SizeToContent.WidthAndHeight; }
            }
            else
            {
                if (owner != null && owner.IsVisible) w.Owner = owner;
                w.SizeToContent = SizeToContent.WidthAndHeight; w.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            }
            w.PreviewKeyDown += (o, e) =>
            {
                var r = KeyResult(v, e.Key, Keyboard.FocusedElement);
                if (r == null) return;
                e.Handled = true; v.Result = r.Value; w.Close();
            };
            v.GoButton.Click += (o, e) => { v.Result = true; w.Close(); };
            if (v.StayButton != null) v.StayButton.Click += (o, e) => { v.Result = false; w.Close(); };
            w.Loaded += (o, e) => { w.Activate(); v.Focused.Focus(); Keyboard.Focus(v.Focused); };
            if (Opening != null) Opening(w, v);
            w.ShowDialog();
            if (owner != null && owner.IsVisible) try { owner.Activate(); } catch { }
            return v.Result;
        }

        // Esc = the cancel choice (or closes a notice); Enter = the focused button (the safe one when nothing is focused)
        public static bool? KeyResult(AskView v, Key k, object focused)
        {
            if (k == Key.Escape) return false;
            if (k == Key.Enter || k == Key.Return)
            {
                var b = focused as Button;
                if (b == v.GoButton) return true;
                if (b != null && b == v.StayButton) return false;
                return v.Focused == v.GoButton;
            }
            return null;
        }

        // the card (and, over a window, the dimmed layer around it); also what --snap draws
        public static AskView Build(AskSpec s, bool over)
        {
            var v = new AskView { Spec = s };
            var body = new StackPanel();
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            if (!string.IsNullOrEmpty(s.Icon) || s.Tone == AskTone.Danger)
            {
                var ic = Icons.Make(s.Tone == AskTone.Danger ? "triangle-exclamation" : s.Icon, 16, s.Tone == AskTone.Danger ? Pal.B("#E05A64") : Accent.Brush);
                ic.VerticalAlignment = VerticalAlignment.Center; ic.Margin = new Thickness(0, 0, 10, 0); DockPanel.SetDock(ic, Dock.Left); head.Children.Add(ic);
            }
            head.Children.Add(new TextBlock { Text = s.Title ?? "Hallow NAS", FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = Ui.Res("Text"), TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
            body.Children.Add(head);
            body.Children.Add(new TextBlock { Text = s.Text ?? "", FontSize = 12.5, Foreground = Ui.Res("Muted"), TextWrapping = TextWrapping.Wrap, LineHeight = 18 });
            var row = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
            if (!s.Notice) { v.StayButton = Button(s.Stay, "Ghost"); row.Children.Add(Ring(v, v.StayButton)); }
            v.GoButton = Button(s.Go ?? "Close", s.Notice ? "Btn" : "Accent");
            if (s.Tone == AskTone.Danger && !s.Notice)
            {
                var red = Look.IsLight ? Look.LRed : "#C8414B";
                v.GoButton.Background = Pal.B(red); v.GoButton.BorderBrush = Pal.B(red); v.GoButton.Foreground = Brushes.White; v.GoButton.FontWeight = FontWeights.SemiBold;
            }
            row.Children.Add(Ring(v, v.GoButton));
            body.Children.Add(row);
            v.Focused = s.SafeFirst ? v.StayButton : v.GoButton;
            Mark(v, v.Focused);
            var card = new Border
            {
                Child = body, Background = Ui.Res("Panel"), CornerRadius = new CornerRadius(10), Padding = new Thickness(24, 20, 20, 18),
                MaxWidth = 460, MinWidth = 260, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Effect = new DropShadowEffect { BlurRadius = 28, ShadowDepth = 4, Opacity = Look.IsLight ? 0.18 : 0.45, Color = Colors.Black },
            };
            v.Card = card;
            if (over)
            {
                card.Margin = new Thickness(24);
                var dim = new Grid { Background = new SolidColorBrush(Color.FromArgb((byte)(Look.IsLight ? 0x66 : 0x99), 0, 0, 0)) };
                dim.Children.Add(card);
                v.Root = dim;
            }
            else
            {
                card.Margin = new Thickness(16);   // room for the shadow
                card.BorderBrush = Ui.Res("Line"); card.BorderThickness = new Thickness(1);
                v.Root = card;
            }
            foreach (var b in v.Rings.Keys.ToList())
            {
                var bb = b;
                bb.GotKeyboardFocus += (o, e) => Mark(v, bb);
            }
            return v;
        }
        static Button Button(string label, string style)
        {
            // the label as a TextBlock: Theme.xaml turns some plain words into icons
            return new Button { Content = new TextBlock { Text = label }, Style = Ui.St(style), Padding = new Thickness(14, 7, 14, 7), MinWidth = 84, FocusVisualStyle = null, IsDefault = false };
        }
        static Border Ring(AskView v, Button b)
        {
            var r = new Border { Child = b, BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(10), Padding = new Thickness(1), Margin = new Thickness(6, 4, 0, 0), BorderBrush = Brushes.Transparent };
            v.Rings[b] = r; return r;
        }
        // the focused button gets an accent ring (keyboard users see where Enter goes)
        static void Mark(AskView v, Button focused)
        {
            v.Focused = focused;
            foreach (var kv in v.Rings) kv.Value.BorderBrush = kv.Key == focused ? (Brush)Accent.Brush : Brushes.Transparent;
        }

        // --snap: the dialog drawn over whatever the window shows now
        public static AskView SnapOver(Window w, AskSpec s)
        {
            var c = w.Content as UIElement; w.Content = null;
            var g = new Grid(); if (c != null) g.Children.Add(c);
            var v = Build(s, true); g.Children.Add(v.Root);
            w.Content = g; return v;
        }
    }
}
