// Copyright (c) 2026 Krzysztof Mazurkiewicz
// SPDX-License-Identifier: MIT

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace PdfUnplugged;

/// <summary>Small helpers for building the UI in code (no XAML), plus line icons drawn as paths.</summary>
static class Ui
{
    public static class Glyph
    {
        public const string Open = "M3 6.5 a1.5 1.5 0 0 1 1.5-1.5 h4.5 l2 2 h8.5 a1.5 1.5 0 0 1 1.5 1.5 v9 a1.5 1.5 0 0 1 -1.5 1.5 h-15 a1.5 1.5 0 0 1 -1.5-1.5 z";
        public const string Print = "M7 9 V3.5 h10 V9 M7 17 H4.5 a1.5 1.5 0 0 1 -1.5-1.5 V10.5 A1.5 1.5 0 0 1 4.5 9 h15 a1.5 1.5 0 0 1 1.5 1.5 v5 a1.5 1.5 0 0 1 -1.5 1.5 H17 M7 14 h10 v6.5 H7 z";
        public const string ZoomIn = "M10.5 4 a6.5 6.5 0 1 0 0.01 0 z M15.2 15.2 L20.5 20.5 M7.5 10.5 h6 M10.5 7.5 v6";
        public const string ZoomOut = "M10.5 4 a6.5 6.5 0 1 0 0.01 0 z M15.2 15.2 L20.5 20.5 M7.5 10.5 h6";
        public const string Sidebar = "M3.5 5 h17 v14 h-17 z M9 5 v14 M5 8.5 h2 M5 11.5 h2 M5 14.5 h2";
        public const string Find = "M10.5 4 a6.5 6.5 0 1 0 0.01 0 z M15.2 15.2 L20.5 20.5";
        public const string Up = "M6 15 L12 9 L18 15";
        public const string Down = "M6 9 L12 15 L18 9";
        public const string Left = "M15 6 L9 12 L15 18";
        public const string Right = "M9 6 L15 12 L9 18";
        public const string FitWidth = "M3.5 5 v14 M20.5 5 v14 M7 12 h10 M9.5 9.5 L7 12 L9.5 14.5 M14.5 9.5 L17 12 L14.5 14.5";
        public const string FitPage = "M6.5 3.5 h11 v17 h-11 z M9.5 8 h5 M9.5 11.5 h5 M9.5 15 h3";
        public const string Info = "M12 3.5 a8.5 8.5 0 1 0 0.01 0 z M12 11 v6 M12 7.6 v0.4";
        public const string Close = "M6.5 6.5 L17.5 17.5 M17.5 6.5 L6.5 17.5";
    }

    public static Control Icon(string data, double size = 18) => new Avalonia.Controls.Shapes.Path
    {
        Data = Geometry.Parse(data),
        Stroke = new SolidColorBrush(Color.FromRgb(0x30, 0x30, 0x30)),
        StrokeThickness = 1.6,
        StrokeLineCap = PenLineCap.Round,
        StrokeJoin = PenLineJoin.Round,
        Width = size, Height = size,
        Stretch = Stretch.None,
        RenderTransform = new ScaleTransform(size / 24.0, size / 24.0),
        RenderTransformOrigin = RelativePoint.TopLeft,
        ClipToBounds = false,
    };

    public static Button IconButton(string glyph, string tip, Action click)
    {
        var b = new Button
        {
            Content = new Border { Width = 18, Height = 18, Child = Icon(glyph) },
            Padding = new Thickness(7, 5),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Focusable = false,
        };
        // Flat look: no grey box when disabled, just faded.
        b.Resources["ButtonBackgroundDisabled"] = Brushes.Transparent;
        b.Resources["ButtonBorderBrushDisabled"] = Brushes.Transparent;
        b.PropertyChanged += (_, e) => { if (e.Property == InputElement.IsEffectivelyEnabledProperty) b.Opacity = b.IsEffectivelyEnabled ? 1 : 0.35; };
        ToolTip.SetTip(b, tip);
        b.Click += (_, _) => click();
        return b;
    }

    /// <summary>Ctrl on Windows/Linux, ⌘ on macOS.</summary>
    public static bool IsCommand(KeyModifiers m) =>
        OperatingSystem.IsMacOS() ? (m & KeyModifiers.Meta) != 0 : (m & KeyModifiers.Control) != 0;

    public static string CommandKey => OperatingSystem.IsMacOS() ? "⌘" : "Ctrl+";

    public static async Task Message(Window owner, string text, string? title = null)
    {
        var w = Dialog(title ?? App.ProductName, 420);
        var ok = new Button { Content = "OK", IsDefault = true, IsCancel = true, MinWidth = 80, HorizontalAlignment = HorizontalAlignment.Right };
        ok.Click += (_, _) => w.Close();
        w.Content = new StackPanel
        {
            Margin = new Thickness(20), Spacing = 16,
            Children = { new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }, ok },
        };
        await w.ShowDialog(owner);
    }

    public static async Task<string?> AskPassword(Window owner, string file, bool retry)
    {
        var w = Dialog(App.ProductName, 400);
        var box = new TextBox { PasswordChar = '•', PlaceholderText = "Password" };
        string? result = null;
        var ok = new Button { Content = "Open", IsDefault = true, MinWidth = 80 };
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 80 };
        ok.Click += (_, _) => { result = box.Text ?? ""; w.Close(); };
        cancel.Click += (_, _) => w.Close();
        w.Content = new StackPanel
        {
            Margin = new Thickness(20), Spacing = 12,
            Children =
            {
                new TextBlock { Text = (retry ? "Wrong password. " : "") + $"\"{file}\" is password protected.", TextWrapping = TextWrapping.Wrap },
                box,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { ok, cancel } },
            },
        };
        w.Opened += (_, _) => box.Focus();
        await w.ShowDialog(owner);
        return result;
    }

    public static Window Dialog(string title, double width) => new()
    {
        Title = title,
        Width = width,
        SizeToContent = SizeToContent.Height,
        CanResize = false,
        WindowStartupLocation = WindowStartupLocation.CenterOwner,
        ShowInTaskbar = false,
    };
}
