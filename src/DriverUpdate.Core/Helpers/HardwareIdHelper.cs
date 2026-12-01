using System;
using System.Text.RegularExpressions;
using DriverUpdate.Core.Compat;

namespace DriverUpdate.Core.Helpers
{
    public static class HardwareIdHelper
    {
        private static readonly Regex PciRegex = new Regex(@"(PCI\\VEN_[0-9A-Fa-f]{4}&DEV_[0-9A-Fa-f]{4})", RegexOptions.IgnoreCase);
        private static readonly Regex PciSubsysRegex = new Regex(@"(PCI\\VEN_[0-9A-Fa-f]{4}&DEV_[0-9A-Fa-f]{4}&SUBSYS_[0-9A-Fa-f]{8})", RegexOptions.IgnoreCase);
        private static readonly Regex UsbRegex = new Regex(@"(USB\\VID_[0-9A-Fa-f]{4}&PID_[0-9A-Fa-f]{4})", RegexOptions.IgnoreCase);
        private static readonly Regex HdaudioRegex = new Regex(@"(HDAUDIO\\FUNC_[0-9A-Fa-f]+&VEN_[0-9A-Fa-f]{4}&DEV_[0-9A-Fa-f]{4})", RegexOptions.IgnoreCase);
        private static readonly Regex HdaudioSubsysRegex = new Regex(@"(HDAUDIO\\FUNC_[0-9A-Fa-f]+&VEN_[0-9A-Fa-f]{4}&DEV_[0-9A-Fa-f]{4}&SUBSYS_[0-9A-Fa-f]{8})", RegexOptions.IgnoreCase);

        /// <summary>
        /// Preserva o SUBSYS OEM para busca exata (evita baixar driver da HP para placa ASUS), removendo apenas a revisão (&REV_).
        /// </summary>
        public static string ShortenToSubsys(string hardwareId)
        {
            if (CompatText.IsNullOrWhiteSpace(hardwareId)) return string.Empty;

            var matchPci = PciSubsysRegex.Match(hardwareId);
            if (matchPci.Success) return matchPci.Value;

            var matchHdaudio = HdaudioSubsysRegex.Match(hardwareId);
            if (matchHdaudio.Success) return matchHdaudio.Value;

            return ShortenToVenDev(hardwareId);
        }

        /// <summary>
        /// Encurta o Hardware ID para a assinatura principal (VEN+DEV / VID+PID) para busca abrangente no Catálogo.
        /// Ex: PCI\VEN_10EC&DEV_8168&SUBSYS_86771043&REV_15 -> PCI\VEN_10EC&DEV_8168
        /// </summary>
        public static string ShortenToVenDev(string hardwareId)
        {
            if (CompatText.IsNullOrWhiteSpace(hardwareId)) return string.Empty;

            var matchPci = PciRegex.Match(hardwareId);
            if (matchPci.Success) return matchPci.Value;

            var matchUsb = UsbRegex.Match(hardwareId);
            if (matchUsb.Success) return matchUsb.Value;

            var matchHdaudio = HdaudioRegex.Match(hardwareId);
            if (matchHdaudio.Success) return matchHdaudio.Value;

            return hardwareId.Trim();
        }

        /// <summary>
        /// Gera a URL do DriverPack para o Hardware ID e sistema operacional informados.
        /// </summary>
        public static string BuildDriverPackUrl(string hardwareId, string osTarget = "windows-10-x64")
        {
            if (CompatText.IsNullOrWhiteSpace(hardwareId)) return string.Empty;
            string encoded = Uri.EscapeDataString(hardwareId.Trim());
            return $"https://driverpack.io/en/hwids/{encoded}?os={osTarget}";
        }
    }
}
