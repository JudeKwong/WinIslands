using Avalonia;

namespace WinIslands.Mac;

internal static class Program
{
    // Initialization code. Don't use any Avalonia, third-party APIs or any
    // SynchronizationContext-reliant code before AppMain is called.
    [STAThread]
    public static void Main(string[] args) => BuildAvaloniaApp()
        .StartWithClassicDesktopLifetime(args);

    // Avalonia configuration, don't remove; used by the designer.
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
#if NET7_0
            // The macOS 11 build references only the native macOS backend.
            .UseAvaloniaNative()
            .UseSkia()
#else
            .UsePlatformDetect()
#endif
            .LogToTrace();
}
