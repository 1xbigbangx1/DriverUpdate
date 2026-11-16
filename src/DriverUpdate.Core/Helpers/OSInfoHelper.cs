using System;
using DriverUpdate.Core.Compat;

namespace DriverUpdate.Core.Helpers
{
    public static class OSInfoHelper
    {
#if NET35
        // Environment.Is64BitOperatingSystem foi introduzido no .NET 4.0.
        // No net35 a mesma informação vem do tamanho do ponteiro do processo
        // ou da variável que o WOW64 publica para processos 32-bit em SO 64-bit.
        public static string Architecture => Is64BitOperatingSystem ? "x64" : "x86";

        private static bool Is64BitOperatingSystem
        {
            get
            {
                return IntPtr.Size == 8 ||
                       !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("PROCESSOR_ARCHITEW6432"));
            }
        }
#else
        public static string Architecture => Environment.Is64BitOperatingSystem ? "x64" : "x86";
#endif

        /// <summary>
        /// Identifica o nome amigável do Windows atual (ex: Windows 7, Windows 10, Windows 11).
        /// </summary>
        public static string GetOSFriendlyName()
        {
            var v = Environment.OSVersion.Version;
            if (v.Major == 10 && v.Build >= 22000) return "Windows 11";
            if (v.Major == 10) return "Windows 10";
            if (v.Major == 6 && v.Minor == 3) return "Windows 8.1";
            if (v.Major == 6 && v.Minor == 2) return "Windows 8";
            if (v.Major == 6 && v.Minor == 1) return "Windows 7";
            return $"Windows {v.Major}.{v.Minor}";
        }

        public static string GetCatalogSearchTerm()
        {
            string osName = GetOSFriendlyName();
            return $"{osName} {Architecture}";
        }

        public static string GetDriverPackOSTarget()
        {
            var v = Environment.OSVersion.Version;
            string arch = Architecture;

            if (v.Major == 10 && v.Build >= 22000) return $"windows-11-{arch}";
            if (v.Major == 10) return $"windows-10-{arch}";
            if (v.Major == 6 && v.Minor == 1) return $"windows-7-{arch}";
            return $"windows-10-{arch}";
        }

        /// <summary>
        /// Verifica se a string de produtos suportados do Catálogo corresponde ao SO da máquina.
        /// </summary>
        public static bool IsCompatibleWithCurrentOS(string supportedProducts)
        {
            if (CompatText.IsNullOrWhiteSpace(supportedProducts)) return false;

            string friendly = GetOSFriendlyName();
            string arch = Architecture;

            if (!MatchesArchitecture(supportedProducts, arch)) return false;

            // Windows 11 aceita Windows 11 e Windows 10 and Later
            if (friendly == "Windows 11")
            {
                return supportedProducts.IndexOf("Windows 11", StringComparison.OrdinalIgnoreCase) >= 0 ||
                       supportedProducts.IndexOf("Windows 10 and Later", StringComparison.OrdinalIgnoreCase) >= 0;
            }

            // Windows 10 aceita Windows 10 e Windows 10 and Later, MAS rejeita se for exclusivo de Windows 11
            if (friendly == "Windows 10")
            {
                bool isWin11Exclusive = supportedProducts.IndexOf("Windows 11", StringComparison.OrdinalIgnoreCase) >= 0 &&
                                        supportedProducts.IndexOf("Windows 10", StringComparison.OrdinalIgnoreCase) < 0 &&
                                        supportedProducts.IndexOf("Windows 10 and Later", StringComparison.OrdinalIgnoreCase) < 0;

                if (isWin11Exclusive) return false;

                return supportedProducts.IndexOf("Windows 10", StringComparison.OrdinalIgnoreCase) >= 0 ||
                       supportedProducts.IndexOf("Windows 10 and Later", StringComparison.OrdinalIgnoreCase) >= 0;
            }

            // Windows 7 aceita apenas Windows 7
            if (friendly == "Windows 7")
            {
                return supportedProducts.IndexOf("Windows 7", StringComparison.OrdinalIgnoreCase) >= 0;
            }

            return supportedProducts.IndexOf(friendly, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool MatchesArchitecture(string text, string arch)
        {
            // Se o texto não menciona nenhuma arquitetura explicitamente, é considerado compatível
            bool mentionsAnyArch = text.IndexOf("x64", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                   text.IndexOf("64-Bit", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                   text.IndexOf("AMD64", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                   text.IndexOf("x86", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                   text.IndexOf("32-Bit", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                   text.IndexOf("ARM64", StringComparison.OrdinalIgnoreCase) >= 0;

            if (!mentionsAnyArch) return true;

            if (arch == "x64")
            {
                return text.IndexOf("x64", StringComparison.OrdinalIgnoreCase) >= 0 ||
                       text.IndexOf("64-Bit", StringComparison.OrdinalIgnoreCase) >= 0 ||
                       text.IndexOf("AMD64", StringComparison.OrdinalIgnoreCase) >= 0;
            }
            else
            {
                return text.IndexOf("x86", StringComparison.OrdinalIgnoreCase) >= 0 ||
                       text.IndexOf("32-Bit", StringComparison.OrdinalIgnoreCase) >= 0;
            }
        }
    }
}
