// Copyright (c) 2026 Krzysztof Mazurkiewicz
// SPDX-License-Identifier: MIT

using Avalonia;

namespace PdfUnplugged;

static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        App.StartupFile = args.FirstOrDefault(a => !a.StartsWith('-') && File.Exists(a));
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect();
}
