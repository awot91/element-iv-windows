using Avalonia;
using Avalonia.Headless;

[assembly: AvaloniaTestApplication(typeof(ElementIV.App.Tests.TestApp))]

namespace ElementIV.App.Tests;

/// <summary>
/// The real app, on a screen that exists only in memory: windows open, lay themselves out and are
/// drawn by the same renderer, but nothing is shown and no tray or amp is needed.
/// </summary>
public static class TestApp
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UseSkia()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
        .WithInterFont();
}
