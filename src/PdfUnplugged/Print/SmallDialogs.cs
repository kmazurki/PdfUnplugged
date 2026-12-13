// Copyright (c) 2026 Krzysztof Mazurkiewicz
// SPDX-License-Identifier: MIT

using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using PdfUnplugged.Core.Printing;

namespace PdfUnplugged.Print;

static class Dlg
{
    public static StackPanel Buttons(Window w, Action ok, string okText = "OK")
    {
        var okB = new Button { Content = okText, IsDefault = true, MinWidth = 84, HorizontalContentAlignment = HorizontalAlignment.Center };
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 84, HorizontalContentAlignment = HorizontalAlignment.Center };
        okB.Click += (_, _) => { ok(); w.Close(true); };
        cancel.Click += (_, _) => w.Close(false);
        return new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0), Children = { okB, cancel } };
    }

    public static Control Row(string label, Control c, double labelWidth = 130) => new DockPanel
    {
        Margin = new Thickness(0, 3),
        Children = { Docked(new TextBlock { Text = label, Width = labelWidth, VerticalAlignment = VerticalAlignment.Center }, Dock.Left), c },
    };

    public static T Docked<T>(T c, Dock d) where T : Control { DockPanel.SetDock(c, d); return c; }

    public static NumericUpDown Number(double value, double min, double max, double step, string format = "0.##") => new()
    {
        Value = (decimal)value, Minimum = (decimal)min, Maximum = (decimal)max, Increment = (decimal)step,
        FormatString = format, Width = 120, HorizontalAlignment = HorizontalAlignment.Left,
    };
}

/// <summary>Advanced print settings (print as image).</summary>
sealed class AdvancedWindow : Window
{
    public AdvancedWindow(PrintOptions o)
    {
        Title = "Advanced Print Setup";
        Width = 380;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        var asImage = new CheckBox { Content = "Print as image", IsChecked = o.PrintAsImage };
        var dpi = new ComboBox { ItemsSource = new[] { 150, 300, 600 }, SelectedItem = o.Dpi is 150 or 600 ? o.Dpi : 300, Width = 120 };
        dpi.IsEnabled = o.PrintAsImage;
        asImage.IsCheckedChanged += (_, _) => dpi.IsEnabled = asImage.IsChecked == true;
        Content = new StackPanel
        {
            Margin = new Thickness(18), Spacing = 6,
            Children =
            {
                asImage,
                Dlg.Row("Resolution (dpi):", dpi),
                new TextBlock
                {
                    Text = "Printing as an image can help when a printer garbles fonts or complex graphics. It is slower and the job is larger.",
                    TextWrapping = TextWrapping.Wrap, Foreground = Brushes.DimGray, FontSize = 12,
                },
                Dlg.Buttons(this, () => { o.PrintAsImage = asImage.IsChecked == true; o.Dpi = dpi.SelectedItem as int? ?? 300; }),
            },
        };
    }
}

/// <summary>Paper size and margins for one printer.</summary>
sealed class PageSetupWindow : Window
{
    public PageSetupWindow(PrinterCaps caps, AppSettings.PageSetup setup)
    {
        Title = "Page Setup";
        Width = 400;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        var paper = new ComboBox
        {
            ItemsSource = caps.Papers.Select(p => $"{p.Display}  —  {Units.Size(p.Size)}").ToList(),
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        int idx = caps.Papers.ToList().FindIndex(p => p.Name == (setup.Paper ?? caps.DefaultPaper));
        paper.SelectedIndex = Math.Max(0, idx);
        double step = Units.Metric ? 1 : 0.05;
        NumericUpDown M(float pts) => Dlg.Number(Units.ToUser(pts), 0, Units.Metric ? 100 : 4, step, Units.Metric ? "0.#" : "0.00");
        var l = M(setup.Left); var t = M(setup.Top); var r = M(setup.Right); var b = M(setup.Bottom);
        string u = Units.Name;
        Content = new StackPanel
        {
            Margin = new Thickness(18), Spacing = 4,
            Children =
            {
                Dlg.Row("Paper size:", paper, 100),
                new TextBlock { Text = $"Margins ({u})", FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 10, 0, 2) },
                Dlg.Row("Left:", l, 100), Dlg.Row("Right:", r, 100), Dlg.Row("Top:", t, 100), Dlg.Row("Bottom:", b, 100),
                new TextBlock
                {
                    Text = "The printer's own unprintable edge is always respected, even if these margins are smaller.",
                    TextWrapping = TextWrapping.Wrap, Foreground = Brushes.DimGray, FontSize = 12, Margin = new Thickness(0, 6, 0, 0),
                },
                Dlg.Buttons(this, () =>
                {
                    if (paper.SelectedIndex >= 0) setup.Paper = caps.Papers[paper.SelectedIndex].Name;
                    setup.Left = Units.FromUser((float)(l.Value ?? 0));
                    setup.Top = Units.FromUser((float)(t.Value ?? 0));
                    setup.Right = Units.FromUser((float)(r.Value ?? 0));
                    setup.Bottom = Units.FromUser((float)(b.Value ?? 0));
                }),
            },
        };
    }
}

/// <summary>macOS/Linux "Properties": the printer driver's own options from CUPS, as dropdowns.</summary>
sealed class DriverOptionsWindow : Window
{
    public DriverOptionsWindow(string printer, IReadOnlyList<CupsOption> options, Dictionary<string, string> chosen)
    {
        Title = $"{printer} — Properties";
        Width = 460;
        MaxHeight = 640;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        var rows = new StackPanel { Spacing = 2 };
        var combos = new List<(CupsOption Opt, ComboBox Box)>();
        foreach (var o in options)
        {
            var box = new ComboBox { ItemsSource = o.Choices, HorizontalAlignment = HorizontalAlignment.Stretch };
            box.SelectedItem = chosen.TryGetValue(o.Key, out var v) && o.Choices.Contains(v) ? v : o.Default ?? o.Choices[0];
            combos.Add((o, box));
            rows.Children.Add(Dlg.Row(o.Label + ":", box, 170));
        }
        if (options.Count == 0)
            rows.Children.Add(new TextBlock { Text = "This printer's driver offers no extra options.", Foreground = Brushes.DimGray });

        Content = new DockPanel
        {
            Margin = new Thickness(18),
            Children =
            {
                Dlg.Docked(Dlg.Buttons(this, () =>
                {
                    foreach (var (o, box) in combos)
                    {
                        if (box.SelectedItem is not string s) continue;
                        if (s == o.Default) chosen.Remove(o.Key); else chosen[o.Key] = s;
                    }
                }), Dock.Bottom),
                new ScrollViewer { Content = rows, MaxHeight = 520 },
            },
        };
    }
}
