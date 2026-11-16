using System;
using System.IO;
using System.Windows;

namespace DriverUpdate.App
{
    public partial class App : Application
    {
        private static readonly string LogFile = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "app.log");

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            AppDomain.CurrentDomain.UnhandledException += (s, args) =>
            {
                Log("UnhandledException: " + args.ExceptionObject);
            };

            DispatcherUnhandledException += (s, args) =>
            {
                Log("DispatcherUnhandledException: " + args.Exception);
                args.Handled = true;
            };

            Log("App OnStartup executado.");

            // Conecta o callback de logging do instalador para gravar tudo no app.log
            DriverUpdate.Core.Services.DriverInstallerService.LogCallback = Log;

            bool isAdmin = IsRunningAsAdministrator();
            Log($"Permissões de Administrador: {(isAdmin ? "SIM (Elevado)" : "NÃO (Usuário Comum)")}");
        }

        public static bool IsRunningAsAdministrator()
        {
            try
            {
                using (var identity = System.Security.Principal.WindowsIdentity.GetCurrent())
                {
                    var principal = new System.Security.Principal.WindowsPrincipal(identity);
                    return principal.IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
                }
            }
            catch
            {
                return false;
            }
        }

        public static void Log(string message)
        {
            try
            {
                File.AppendAllText(LogFile, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}\r\n");
            }
            catch { }
        }
    }
}
