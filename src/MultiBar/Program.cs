using System.Runtime.CompilerServices;
using MultiBar.Core.Services;

namespace MultiBar;

public static class Program
{
    /// <summary>
    /// A plain start runs the supervisor, which starts the bar ("--bar") and keeps it alive.
    /// The bar itself and one-shot commands ("--exit", "--restore") run the app directly.
    /// </summary>
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Contains(Supervisor.BarArgument) || args.Contains("--exit") || args.Contains("--restore"))
        {
            return RunApp();
        }

        return Supervisor.Run(Environment.ProcessPath!, args);
    }

    // Kept out of Main so the supervisor process never loads WPF
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int RunApp()
    {
        var app = new App();
        app.InitializeComponent();
        return app.Run();
    }
}
