// Copyright (c) 2026 Krzysztof Mazurkiewicz
// SPDX-License-Identifier: MIT

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace PdfUnplugged;

sealed class App : Application
{
    public const string ProductName = "PDF Unplugged";
    public const string Tagline = "No AI. No cloud. No bloat. Just pages.";
    public const string Author = "Krzysztof Mazurkiewicz";
    public static string? StartupFile;
    public static AppSettings Settings { get; } = AppSettings.Load();

    public override void Initialize()
    {
        Styles.Add(new FluentTheme());
        // Fluent left-aligns button text; dialogs look wrong with a wide OK button.
        Styles.Add(new Style(x => x.Is<Button>())
        {
            Setters = { new Setter(Button.HorizontalContentAlignmentProperty, Avalonia.Layout.HorizontalAlignment.Center) },
        });
        // Selected text sits on the accent colour (e.g. red); black on it is unreadable, like Windows use white.
        Styles.Add(new Style(x => x.Is<TextBox>())
        {
            Setters = { new Setter(TextBox.SelectionForegroundBrushProperty, Avalonia.Media.Brushes.White) },
        });
        RequestedThemeVariant = ThemeVariant.Light;
        Name = ProductName;
    }

    public override void OnFrameworkInitializationCompleted()
    {
        // Last line of defence: report unexpected errors instead of closing the window under the user.
        Avalonia.Threading.Dispatcher.UIThread.UnhandledException += (_, e) =>
        {
            e.Handled = true;
            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime { MainWindow: { } w })
                _ = Ui.Message(w, "Something went wrong:\n\n" + e.Exception.Message);
        };
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var main = new MainWindow(StartupFile);
            desktop.MainWindow = main;
            // macOS delivers "Open With…" / double-clicked files as activation events, not arguments.
            if (TryGetFeature(typeof(IActivatableLifetime)) is IActivatableLifetime act)
                act.Activated += (_, e) =>
                {
                    if (e is FileActivatedEventArgs f)
                        foreach (var item in f.Files)
                            if (item.TryGetLocalPath() is { } p) { main.OpenFile(p); break; }
                };
        }
        base.OnFrameworkInitializationCompleted();
    }
}
