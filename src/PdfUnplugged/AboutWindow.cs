// Copyright (c) 2026 Krzysztof Mazurkiewicz
// SPDX-License-Identifier: MIT

using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace PdfUnplugged;

/// <summary>About box: header with icon, name, version and tagline; credits; licences; copyright footer.</summary>
static class AboutWindow
{
    static readonly IBrush Band = new SolidColorBrush(Color.FromRgb(0xF6, 0xF6, 0xF7));
    static readonly IBrush Rule = new SolidColorBrush(Color.FromRgb(0xE3, 0xE3, 0xE6));
    static readonly IBrush Muted = new SolidColorBrush(Color.FromRgb(0x6B, 0x6B, 0x72));
    static readonly IBrush Ink = new SolidColorBrush(Color.FromRgb(0x1F, 0x1F, 0x23));

    public static Task Show(Window owner)
    {
        var w = Ui.Dialog("About " + App.ProductName, 500);
        var version = typeof(App).Assembly.GetName().Version?.ToString(3) ?? "";

        // ---- header
        var header = new Border
        {
            Background = Band, BorderBrush = Rule, BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(28, 24),
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 18,
                Children =
                {
                    Icon(),
                    new StackPanel
                    {
                        VerticalAlignment = VerticalAlignment.Center, Spacing = 2,
                        Children =
                        {
                            new TextBlock { Text = App.ProductName, FontSize = 24, FontWeight = FontWeight.SemiBold, Foreground = Ink },
                            new TextBlock { Text = "Version " + version, FontSize = 13, Foreground = Muted },
                            new TextBlock { Text = App.Tagline, FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = Ink, Margin = new Thickness(0, 6, 0, 0) },
                        },
                    },
                },
            },
        };

        // ---- body
        var credits = Para();
        credits.Inlines!.Add(new Run("Written by "));
        credits.Inlines.Add(new Run("Claude") { FontWeight = FontWeight.SemiBold });
        credits.Inlines.Add(new Run(", an AI by Anthropic, with the humble help of "));
        credits.Inlines.Add(new Run(App.Author) { FontWeight = FontWeight.SemiBold });
        credits.Inlines.Add(new Run("."));

        var body = new StackPanel
        {
            Margin = new Thickness(28, 22, 28, 24), Spacing = 12,
            Children =
            {
                Para("A PDF reader that reads PDFs. It doesn't summarise, chat, suggest, sync, or phone home."),
                credits,
                Para("Yes, we see the irony: an AI built the reader that keeps AI away from your documents. " +
                     "It clocked out when the code was done, so none of it ships with the app."),
                new Border { Height = 1, Background = Rule, Margin = new Thickness(0, 6, 0, 2) },
                new TextBlock { Text = "BUILT WITH", FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = Muted, LetterSpacing = 0.8 },
                Components(("PDFium", "PDF rendering", "BSD-3-Clause"),
                           ("Avalonia", "User interface", "MIT"),
                           (".NET", "Runtime", "MIT")),
            },
        };

        // ---- footer
        var licence = new Button { Content = "Licence…", MinWidth = 90 };
        var ok = new Button { Content = "OK", IsDefault = true, IsCancel = true, MinWidth = 90 };
        ok.Classes.Add("accent");
        licence.Click += (_, _) => _ = ShowLicence(w);
        ok.Click += (_, _) => w.Close();
        var footerGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        footerGrid.Children.Add(new TextBlock
        {
            Text = Copyright(), FontSize = 12, Foreground = Muted, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap,
        });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { licence, ok } };
        Grid.SetColumn(buttons, 1);
        footerGrid.Children.Add(buttons);
        var footer = new Border
        {
            Background = Band, BorderBrush = Rule, BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(28, 14), Child = footerGrid,
        };

        var dock = new DockPanel();
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        dock.Children.Add(header);
        dock.Children.Add(footer);
        dock.Children.Add(body);
        w.Content = dock;
        return w.ShowDialog(owner);
    }

    static Control Icon()
    {
        try
        {
            return new Image
            {
                Source = new Bitmap(AssetLoader.Open(new Uri("avares://PdfUnplugged/Assets/app.png"))),
                Width = 72, Height = 72, VerticalAlignment = VerticalAlignment.Center,
            };
        }
        catch { return new Border { Width = 0 }; }
    }

    static TextBlock Para(string? text = null) => new()
    {
        Text = text, TextWrapping = TextWrapping.Wrap, Foreground = Ink, LineHeight = 20,
    };

    static Grid Components(params (string Name, string Role, string Licence)[] rows)
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("110,*,Auto"), RowSpacing = 4 };
        for (var i = 0; i < rows.Length; i++)
        {
            g.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            Cell(g, rows[i].Name, i, 0, Ink, FontWeight.SemiBold);
            Cell(g, rows[i].Role, i, 1, Muted, FontWeight.Normal);
            Cell(g, rows[i].Licence, i, 2, Muted, FontWeight.Normal);
        }
        return g;
    }

    static void Cell(Grid g, string text, int row, int col, IBrush fg, FontWeight weight)
    {
        var t = new TextBlock { Text = text, FontSize = 13, Foreground = fg, FontWeight = weight };
        Grid.SetRow(t, row);
        Grid.SetColumn(t, col);
        g.Children.Add(t);
    }

    static string Copyright()
    {
        var c = typeof(App).Assembly.GetCustomAttribute<AssemblyCopyrightAttribute>()?.Copyright;
        return string.IsNullOrEmpty(c) ? $"© 2026 {App.Author}" : c.Replace("Copyright (c)", "©");
    }

    /// <summary>The MIT licence text (embedded from the repository's LICENSE file) in a scrollable window.</summary>
    internal static Task ShowLicence(Window owner)
    {
        string text;
        using (var s = typeof(App).Assembly.GetManifestResourceStream("LICENSE"))
            text = s == null ? "MIT License" : Reflow(new StreamReader(s).ReadToEnd());
        text += "\n\nThird-party components and their licences are listed in THIRD-PARTY-NOTICES.txt next to the app.";

        var w = Ui.Dialog(App.ProductName + " licence", 560);
        var ok = new Button { Content = "Close", IsDefault = true, IsCancel = true, MinWidth = 90, HorizontalAlignment = HorizontalAlignment.Right };
        ok.Classes.Add("accent");
        ok.Click += (_, _) => w.Close();
        var box = new TextBox
        {
            Text = text, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, Height = 340,
            FontSize = 13, Padding = new Thickness(12, 10, 32, 10), // room for the scroll bar
        };
        ScrollViewer.SetVerticalScrollBarVisibility(box, Avalonia.Controls.Primitives.ScrollBarVisibility.Auto);
        w.Content = new StackPanel { Margin = new Thickness(20), Spacing = 14, Children = { box, ok } };
        return w.ShowDialog(owner);
    }

    /// <summary>LICENSE is wrapped at 80 columns for text editors; join each paragraph so the window wraps it instead.</summary>
    static string Reflow(string text) =>
        string.Join("\n\n", text.Replace("\r\n", "\n").Trim()
            .Split("\n\n", StringSplitOptions.RemoveEmptyEntries)
            .Select(p => string.Join(" ", p.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))));
}
