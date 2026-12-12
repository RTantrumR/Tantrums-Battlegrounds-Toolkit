using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace HsbgCardLookup.Ui
{
    /// <summary>
    /// The settings window's own look, as pieces: its background, its drawn title bar and the frame
    /// around it all. The settings window and the toolkit's small notices are both built from these,
    /// so a later change to how settings are drawn (a skin, a font) reaches both from here.
    /// </summary>
    internal static class SettingsChrome
    {
        public static readonly Color WindowBg = Color.FromRgb(0x12, 0x16, 0x1E);
        public static readonly Color TitleBg = Color.FromRgb(0x0A, 0x0D, 0x13);
        public const double TitleH = 34;

        /// <summary>The bar across the top: an optional icon, the name, and a close button on the right.
        /// <paramref name="drag"/> runs on a press on the bar itself (null: the bar does not drag).</summary>
        public static Border TitleBar(string title, Action close, Action drag, UIElement icon = null, double height = TitleH)
        {
            var name = UiFont.Head(new TextBlock
            {
                Text = title, Foreground = UiKit.TextSecondary, FontSize = 13, VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(icon == null ? 14 : 8, 0, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis
            });
            var glyph = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M0 0 L10 10 M10 0 L0 10"), Stroke = UiKit.TextSecondary, StrokeThickness = 1.3,
                Width = 10, Height = 10, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            };
            var closeButton = new Border { Width = 46, Background = Brushes.Transparent, Child = glyph };
            closeButton.MouseEnter += (s, e) => { closeButton.Background = UiKit.Br(Color.FromRgb(0xC4, 0x2B, 0x1C)); glyph.Stroke = Brushes.White; };
            closeButton.MouseLeave += (s, e) => { closeButton.Background = Brushes.Transparent; glyph.Stroke = UiKit.TextSecondary; };
            closeButton.MouseLeftButtonDown += (s, e) => e.Handled = true;        // not the start of a drag
            closeButton.MouseLeftButtonUp += (s, e) => { e.Handled = true; close(); };
            var row = new DockPanel { LastChildFill = true };
            DockPanel.SetDock(closeButton, Dock.Right);
            row.Children.Add(closeButton);
            if (icon is FrameworkElement fe)
            {
                fe.Margin = new Thickness(12, 0, 0, 0); fe.VerticalAlignment = VerticalAlignment.Center;
                DockPanel.SetDock(fe, Dock.Left);
                row.Children.Add(fe);
            }
            row.Children.Add(name);
            var bar = new Border
            {
                Height = height, Child = row, Background = UiKit.Br(TitleBg),
                BorderBrush = UiKit.StrokeBrush, BorderThickness = new Thickness(0, 0, 0, 1)
            };
            if (drag != null) bar.MouseLeftButtonDown += (s, e) => drag();
            return bar;
        }

        /// <summary>The window's whole content inside its frame.</summary>
        public static Border Frame(UIElement content) =>
            new Border { Child = content, Background = UiKit.Br(WindowBg), BorderBrush = UiKit.StrokeBrush, BorderThickness = new Thickness(1) };
    }
}
