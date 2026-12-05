using System;
using Velopack;

namespace SofaKeys
{
    /// <summary>
    /// Entry point. Velopack must run first: during install, update and uninstall it starts the exe
    /// with special arguments, handles them and exits before any window opens.
    /// In the Store (MSIX) build and in Visual Studio it does nothing and the app starts as usual.
    /// </summary>
    public static class Program
    {
        [STAThread]
        public static void Main(string[] args)
        {
            VelopackApp.Build().Run();

            var app = new App();
            app.InitializeComponent();
            app.Run();
        }
    }
}
